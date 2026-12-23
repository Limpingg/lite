using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LiteSynapse;

// The app's state: which profiles are active, what the keyboard hook does, and what the devices should show.
//
// Threads:
//  - tray thread: Check() on every foreground change (fast: one process query and a rule lookup);
//  - UI threads: the setters below;
//  - device worker: every HID transfer (profile apply/restore, lighting, brightness, onboard writes). Only the
//    latest pending request of each kind runs, and no other thread ever waits for it.
// State is guarded by stateLock, which is never held during device I/O. Changed is raised outside the lock.
internal sealed class Service
{
	private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const int NagaPid = 0x008D;

	private const int KeyboardPid = 0x0235;

	private readonly InputEngine engine = new InputEngine();

	private readonly DeviceWorker worker = new DeviceWorker();

	private volatile RazerDevice mouse = RazerDevice.Find(NagaPid, "Naga");

	// The next live-profile write goes to the mouse whatever the slot records say (true at start and whenever the
	// mouse reconnects; false once a write went through). Device worker only.
	private bool firstMouseWrite = true;

	// The profile of the last linked game, kept ready in the mouse's spare live slot.
	// Remembered in settings.json (SaveLastGame).
	private volatile string lastGameProfile;

	// A game's profile that never got onto the mouse, to tell the user about once no game is in front.
	private volatile string failedWrite;

	// Failed live-profile writes tried again for this generation (a profile change starts over). Under stateLock.
	private int mouseRetries;

	private int mouseRetryGen;

	private volatile RazerDevice keyboard = RazerDevice.Find(KeyboardPid, "BlackWidow Lite");

	private ProfileStore store;

	private List<GameRule> games;

	private AppSettings settings;

	private readonly object stateLock = new object();

	// Used on the device worker only.
	private readonly LiveProfile liveProfile = new LiveProfile();

	private readonly InputQuiet quiet = new InputQuiet(Native.AnythingHeld, Native.InputIdleMs, Thread.Sleep);

	private bool Hurry()
	{
		// A click in the window waits behind this write. "mouse" is not asked for: it is also posted with a delay, so
		// it would end the pauses while nobody waits.
		return gameInFront || Volatile.Read(ref shutdown) != 0 || worker.IsPending("mousePerformance") || worker.IsPending("mouseLighting");
	}

	// Device worker, right before the mouse changes slots.
	private void WaitForHeldButtons()
	{
		int waited = quiet.WaitReleased(Volatile.Read(ref shutdown) != 0 ? 300 : InputQuiet.MaxHeldMs);
		if (waited > 0)
		{
			Cfg.Log($"slot switch waited {waited} ms for a held button");
		}
	}

	private static readonly string selfExe = Path.GetFileName(Environment.ProcessPath ?? "LiteSynapse.exe");

	private static readonly bool selfElevated = SafeIsElevated();

	// ---- Foreground (written on the tray thread) ----

	// The last foreground program that is not LiteSynapse, and its game rule (null = not a linked game).
	private string fgExe;

	// The window the last Check looked at, so a repeated event for it costs two calls and nothing else.
	private nint fgWindow;

	private string fgPath;

	private uint fgPid;

	private GameRule fgRule;

	private uint elevatedLoggedPid;

	// The program really in front (LiteSynapse included) is a linked game: no flash writes now.
	private volatile bool gameInFront;

	// A pre-write skipped or stopped because a game came to the front, tried again when it leaves.
	private volatile string skippedPrewrite;

	// The profile whose pre-write failed last, and how often it was tried again (device worker only).
	private string prewriteFailed;

	private int prewriteRetries;

	private string currentKey = "\0";

	// ---- Target state (stateLock) ----
	//
	// While LiteSynapse runs (and live profiles are on) the mouse always runs ActiveMouse from a live slot: the
	// desktop profile, a game's profile or one picked by hand. Only exiting puts it back on the user's own slot.

	// The last mouse request was for a game's profile, to know when going back to the desktop profile should wait.
	private bool mouseShownGame;

	// The program in front would not say what it is: the keyboard hook is off, as in an anti-cheat game.
	private bool unknownInFront;

	// LiteSynapse's own window is in front: the keyboard hook leaves keys alone, so typing, key capture and macro
	// recording see the real keys.
	private bool selfInFront;

	// The live write failed: the keyboard hook remaps the mouse buttons in software instead.
	private volatile bool liveFailed;

	private int generation;

	private EngineInputs engineInputs;

	private bool engineSet;

	private bool antiCheatBlocked;

	private bool sleeping;

	private bool locked;

	private int shutdown;

	// ---- Device worker only ----

	private string lastMouseName;

	private string lastKbName;

	private string lastKbEffect;

	private int kbForce;

	public bool Auto = true;

	public string ActiveMouse = "";

	public string ActiveKeyboard = "";

	// A linked game is in front. Macros and software remaps are on then, and everywhere (except in
	// LiteSynapse's own window) while a profile picked by hand is active.
	public bool InGame;

	public string LiveStatus = "";

	// The active profile could not be written to the mouse; LiveStatus says why.
	public bool LiveFailed => liveFailed;

	public bool LiveWrite = true;

	public bool DryRun;

	public string TrayText { get; private set; } = "LiteSynapse";

	public ProfileStore Store => store;

	public List<GameRule> Games => games;

	// The linked-game rule for a program, read under the same lock the list is edited under. For callers on
	// other threads - the window's own foreground hook - which must not walk the list while linking a game
	// adds to it.
	public GameRule FindGame(string exe, string path)
	{
		lock (stateLock)
		{
			return GameRule.Find(games, exe, path);
		}
	}

	public RazerDevice Mouse => mouse;

	public RazerDevice Kb => keyboard;

	public InputEngine Engine => engine;

	public Dictionary<string, BaseKey> Base => engine.Base;

	public string DefaultMouse
	{
		get
		{
			if (store.Mouse.Any((MouseProfile p) => p.Name == settings.DefaultMouse))
			{
				return settings.DefaultMouse;
			}
			return store.Mouse.FirstOrDefault()?.Name ?? "";
		}
	}

	public string DefaultKeyboard
	{
		get
		{
			if (!KeyboardExists(settings.DefaultKeyboard))
			{
				return "";
			}
			return settings.DefaultKeyboard;
		}
	}

	// Keyboard profile for games whose rule has none ("" = none).
	public string GameKeyboardDefault
	{
		get
		{
			if (!KeyboardExists(settings.GameKeyboardDefault))
			{
				return "";
			}
			return settings.GameKeyboardDefault;
		}
	}

	// The last program in front that is not LiteSynapse or part of the Windows shell (for "link running game").
	public string LastGameExe { get; private set; }

	// The linked game in front runs as administrator and LiteSynapse does not: Windows (UIPI) blocks the input
	// LiteSynapse sends to it, so macros and remaps cannot work there.
	public bool ElevatedGame { get; private set; }

	public RazerLeftovers Razer { get; private set; } = new RazerLeftovers();

	// Windows power saving that would make the mouse answer late (checked with the Razer leftovers).
	public DeviceTuningState Tuning { get; private set; } = new DeviceTuningState();

	// What starts with Windows and what uses the network (only when the user runs the scan).
	public ScanResult Scan { get; private set; } = new ScanResult();

	// The keyboard hook is on (a game or a profile picked by hand): nothing may pause the process now.
	public bool EngineBusy => engineSet && !engineInputs.IsOff;

	// Slot number -> profile name last written there.
	public Dictionary<string, string> OnboardNames => liveProfile.Names();

	// Slots LiteSynapse uses for live profiles.
	public int[] LiveSlots => LiveWrite ? OnboardSlots.LiveSlots.ToArray() : Array.Empty<int>();

	private static string SettingsFile => Path.Combine(Cfg.Dir, "settings.json");

	public event Action Changed;

	public Service()
	{
		liveProfile.BeforeSwitch = WaitForHeldButtons;
		liveProfile.PaceWrite = (Func<bool> abort) => quiet.Paced(abort, Hurry);
		// Off the UI thread: it may register or re-point the sign-in task through Task Scheduler.
		Task.Run(SyncStartup);
		settings = Cfg.Load<AppSettings>(SettingsFile);
		LiveWrite = settings.LiveWrite;
		Reload();
		Auto = settings.Auto;
		ActiveMouse = DefaultMouse;
		ActiveKeyboard = DefaultKeyboard;
		lastGameProfile = settings.LastGameProfile;
		Cfg.Log("LiteSynapse " + AppInfo.Version + " started" + (selfElevated ? ", running as administrator" : ""));
	}

	private static bool SafeIsElevated()
	{
		try
		{
			return Native.IsCurrentProcessElevated();
		}
		catch
		{
			return false;
		}
	}

	// The sign-in switch was changed from the tray: an open Settings page shows it.
	public void StartupChanged()
	{
		Notify();
	}

	private void Notify()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception ex)
		{
			Cfg.Log("changed: " + ex.Message);
		}
	}

	private MouseProfile FindMouse(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		return store.Mouse.FirstOrDefault((MouseProfile p) => p.Name == name);
	}

	private KbProfile FindKeyboard(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		return store.Keyboard.FirstOrDefault((KbProfile p) => p.Name == name);
	}

	private bool KeyboardExists(string name)
	{
		return FindKeyboard(name) != null;
	}

	private void SaveSettings()
	{
		try
		{
			Cfg.Save(SettingsFile, settings);
		}
		catch (Exception ex)
		{
			Cfg.Log("settings: " + ex.Message);
		}
	}

	// ---- Data ---------------------------------------------------------------------------------------------

	public void Reload()
	{
		// settings.json too: RELOAD CONFIG after editing it by hand must pick the edit up, not let the next
		// toggle save the old copy over it.
		AppSettings st = Cfg.Load<AppSettings>(SettingsFile);
		ProfileStore s = Cfg.Load<ProfileStore>(Cfg.Profiles);
		Cfg.Recover(Cfg.Games);
		bool gamesExist = File.Exists(Cfg.Games);
		List<GameRule> g = Cfg.Load<List<GameRule>>(Cfg.Games);
		// Defaults only for a games.json that is not there at all. An empty list is the user having removed
		// every link (it must stay empty), and an unreadable file is kept aside by Cfg.Load rather than
		// replaced with defaults here.
		if (!gamesExist)
		{
			g = DefaultGames.Make(s);
			try
			{
				Cfg.Save(Cfg.Games, g);
			}
			catch (Exception ex)
			{
				Cfg.Log("games: " + ex.Message);
			}
		}
		try
		{
			if (DataMigrations.Apply(s, g))
			{
				string backup = Cfg.BackupFiles(Cfg.Profiles, Cfg.Games);
				if (backup != null)
				{
					Cfg.Save(Cfg.Profiles, s);
					Cfg.Save(Cfg.Games, g);
					Cfg.Log("profiles and games updated; the previous files are in " + backup);
				}
				else
				{
					Cfg.Log("data update not saved because the backup failed; it is used for this session only");
				}
			}
		}
		catch (Exception ex)
		{
			Cfg.Log("data migration: " + ex.Message);
		}
		foreach (GameRule rule in g)
		{
			if (!string.IsNullOrEmpty(rule.KeyboardProfile) && !s.Keyboard.Any((KbProfile p) => p.Name == rule.KeyboardProfile))
			{
				rule.KeyboardProfile = "";
			}
		}
		// The first test version offered reactive and starlight, which the BlackWidow Lite does not have: show static instead.
		bool effectsFixed = false;
		foreach (KbProfile kb in s.Keyboard)
		{
			string effect = KbLighting.Normalize(kb?.Effect);
			if (kb != null && kb.Effect != effect)
			{
				Cfg.Log($"keyboard profile \"{kb.Name}\": effect \"{kb.Effect}\" -> \"{effect}\"");
				kb.Effect = effect;
				effectsFixed = true;
			}
		}
		if (effectsFixed)
		{
			Cfg.Save(Cfg.Profiles, s);
		}
		Dictionary<string, BaseKey> calibration = Cfg.Load<Dictionary<string, BaseKey>>(Cfg.Calib);
		lock (stateLock)
		{
			settings = st;
			LiveWrite = st.LiveWrite;
			store = s;
			games = g;
			engine.Base = calibration;
			engineSet = false;
			// The old rule object belongs to the list that was just replaced.
			fgRule = (fgRule != null && fgExe != null) ? GameRule.Find(g, fgExe, fgPath) : null;
			if (!string.IsNullOrEmpty(ActiveMouse) && FindMouse(ActiveMouse) == null)
			{
				ActiveMouse = st.DefaultMouse ?? "";
			}
			if (!string.IsNullOrEmpty(ActiveKeyboard) && FindKeyboard(ActiveKeyboard) == null)
			{
				ActiveKeyboard = st.DefaultKeyboard ?? "";
			}
		}
	}

	// The next Check() applies the foreground program's profiles again even if they look unchanged.
	public void ForceRecheck()
	{
		// Also forgets which window Check last looked at: the rules or profiles changed, so the program in front
		// has to be matched again even though it is still the same window.
		fgWindow = IntPtr.Zero;
		lock (stateLock)
		{
			currentKey = "\0";
			engineSet = false;
		}
	}

	// Saves games.json. changedProfile: the mouse profile of the rule that changed, which is then written to an
	// idle live slot ahead of time (while no game is in front) so the game starts with only a slot switch.
	public void SaveGames(string changedProfile = null)
	{
		lock (stateLock)
		{
			Cfg.Save(Cfg.Games, games);
		}
		SchedulePrewrite(changedProfile);
	}

	// Saves profiles.json. changedMouseProfile: the mouse profile that was edited; it is put on the mouse again if
	// it is active, or pre-written to an idle live slot if a game uses it.
	public void SaveProfiles(string changedMouseProfile = null)
	{
		lock (stateLock)
		{
			Cfg.Save(Cfg.Profiles, store);
		}
		if (string.IsNullOrEmpty(changedMouseProfile))
		{
			return;
		}
		bool active;
		lock (stateLock)
		{
			active = changedMouseProfile == ActiveMouse;
			if (active)
			{
				UpdateEngineLocked(force: true);
			}
		}
		if (active)
		{
			// A short delay folds several quick edits into one write.
			RequestMouse(1000);
		}
		else
		{
			SchedulePrewrite(changedMouseProfile);
		}
	}

	// Sends the active profile's DPI and polling rate to the mouse now, so a change is felt right away; the slot
	// write that SaveProfiles asks for keeps them on the mouse.
	public void ApplyMousePerformance()
	{
		if (DryRun || mouse == null)
		{
			return;
		}
		worker.Post("mousePerformance", () =>
		{
			RazerDevice m = mouse;
			MouseProfile mp;
			lock (stateLock)
			{
				mp = FindMouse(ActiveMouse)?.Clone();
			}
			if (m == null || mp == null)
			{
				return;
			}
			// DPI is stored per slot: while the mouse is still on one of the user's own slots, the live slot write
			// that follows brings it instead.
			if (!LiveWrite)
			{
				// The mouse's own profile button may have moved it to another slot since: the DPI goes to that one.
				m.GetActiveSlot();
			}
			bool toSlot = !LiveWrite || OnboardSlots.IsLiveSlot(m.ActiveStorage());
			int sentTo = 0;
			bool dpiOk = toSlot && m.SetDpi(mp.Dpi, out sentTo);
			if (OnboardSlots.IsLiveSlot(sentTo))
			{
				// That slot now holds a DPI its recorded profile does not: never switch to it as a match again.
				// The slot write SaveProfiles asked for writes the profile as it is now.
				liveProfile.ForgetSlot(sentTo);
			}
			bool pollOk = m.SetPolling(mp.PollingRate);
			Cfg.Log(toSlot ? $"mouse now: dpi {mp.Dpi}:{dpiOk} poll {mp.PollingRate}:{pollOk}" : $"mouse now: poll {mp.PollingRate}:{pollOk}; dpi {mp.Dpi} comes with the live slot");
		});
	}

	public void SetCalibration(Dictionary<string, BaseKey> learned)
	{
		lock (stateLock)
		{
			engine.Base = learned;
			currentKey = "\0";
			UpdateEngineLocked(force: true);
		}
		// Last: the calibration works until LiteSynapse exits even when the file cannot be written.
		Cfg.Save(Cfg.Calib, learned);
	}

	public void SetDefaults(string mouseName, string keyboardName)
	{
		lock (stateLock)
		{
			if (mouseName != null)
			{
				settings.DefaultMouse = mouseName;
			}
			if (keyboardName != null)
			{
				settings.DefaultKeyboard = keyboardName;
			}
			SaveSettings();
		}
		Notify();
	}

	public bool MacrosEverywhere => settings.MacrosEverywhere;

	// "Run macros anywhere": arm the keyboard profile's arrow-key macros on the desktop and in other apps, not
	// just in a linked game. Everything stays off while an anti-cheat game is the foreground.
	public void SetMacrosEverywhere(bool on)
	{
		lock (stateLock)
		{
			settings.MacrosEverywhere = on;
			SaveSettings();
			UpdateEngineLocked(force: false);
		}
		Cfg.Log("run macros anywhere " + (on ? "on: arrow-key macros work outside games too" : "off"));
		Notify();
	}

	public void SetGameKeyboardDefault(string name)
	{
		lock (stateLock)
		{
			settings.GameKeyboardDefault = name ?? "";
			SaveSettings();
		}
		Evaluate(force: false);
		Notify();
	}

	// Links a program to this rule's game and takes it out of the other rules, so it switches to that profile from now
	// on. Anti-cheat protection it had there comes along. Returns the profile it was moved from, or null.
	public string LinkExe(GameRule rule, string exe)
	{
		if (rule == null || string.IsNullOrWhiteSpace(exe))
		{
			return null;
		}
		string from;
		lock (stateLock)
		{
			from = MoveExeLocked(rule, exe);
		}
		ForceRecheck();
		return from;
	}

	// Caller holds stateLock.
	private string MoveExeLocked(GameRule rule, string exe)
	{
		string from = GameRule.MoveExe(games, rule, exe);
		if (fgExe != null)
		{
			fgRule = GameRule.Find(games, fgExe, fgPath);
		}
		Cfg.Log($"link: {exe} -> \"{rule.Profile}\"" + ((from != null) ? $" (was \"{from}\")" : ""));
		return from;
	}

	// True when this mouse profile belongs to an anti-cheat game: no hook, macros or software remaps in it.
	public bool ProfileProtected(string mouseProfile)
	{
		lock (stateLock)
		{
			return AntiCheat.ProtectsProfile(mouseProfile, games);
		}
	}

	// Renames a mouse profile everywhere it is named, and saves. Throws OpError when the name cannot be used.
	public void RenameMouse(string old, string name)
	{
		bool keepReady;
		lock (stateLock)
		{
			bool isDefault = DefaultMouse == old;
			name = ProfileOps.RenameMouse(store, games, old, name);
			if (name == old)
			{
				return;
			}
			// The name is part of what a slot holds: a profile the mouse has ready is written again now, on the desktop,
			// instead of when its game starts. The others were not on the mouse anyway.
			keepReady = old == ActiveMouse || old == lastGameProfile;
			if (old == ActiveMouse)
			{
				ActiveMouse = name;
				SetTrayText();
			}
			if (isDefault)
			{
				settings.DefaultMouse = name;
			}
			if (old == lastGameProfile)
			{
				lastGameProfile = name;
				settings.LastGameProfile = name;
			}
			if (old == skippedPrewrite)
			{
				skippedPrewrite = name;
			}
			if (old == failedWrite)
			{
				failedWrite = name;
			}
			SaveSettings();
		}
		// The rules first: should the second save fail, the program still finds its (protected) rule.
		SaveGames();
		SaveProfiles(keepReady ? name : null);
		Notify();
	}

	private void SetTrayText()
	{
		string t = "LiteSynapse - " + ActiveMouse;
		TrayText = (t.Length > 120) ? t.Substring(0, 120) : t;
	}

	// ---- Devices --------------------------------------------------------------------------------------------

	// After a Razer device arrived or left: find the devices again on the worker and re-apply the state.
	// Only the devices in 'changed' start over: a keyboard replugged in a match must not reset the mouse.
	public void EnsureDevices(RazerDevices changed)
	{
		// Added up, because a newer post replaces one that is still waiting.
		Interlocked.Or(ref devicesToReset, (int)changed);
		worker.Post("devices", () => SyncDevices((RazerDevices)Interlocked.Exchange(ref devicesToReset, 0)));
	}

	private int devicesToReset;

	// Settings' RESYNC MOUSE: puts the mouse back the way LiteSynapse set it after Razer Synapse ran. Synapse remaps
	// the buttons three ways - live through Razer's filter driver while it runs, in what it leaves in that driver,
	// and in its own profiles written into the mouse's memory (with the mouse in driver mode) - so the tilt can come
	// out swapped even after the slot is written again. In order: Synapse is closed and its autostart turned off,
	// the Naga and the BlackWidow are restarted (the filter driver starts afresh), the mouse goes back to normal
	// mode, every slot record is dropped and the active profile, lighting and DPI are written again.
	public Task<string> ResyncMouseAsync()
	{
		return RunOnDevices("resync", () =>
		{
			string done = RazerLeftovers.CloseSynapse();
			// Windows can refuse to restart a device a program has open, and this is one. They reopen by themselves.
			mouse?.Reset();
			keyboard?.Reset();
			int restarted = DeviceTuning.RestartRazerDevices(out string problem);
			if (restarted > 0)
			{
				done += "Restarted the Razer devices. ";
				// They come back as new devices: give Windows a moment before looking for them again.
				Thread.Sleep(2500);
			}
			liveProfile.ForgetAll();
			SyncDevices(RazerDevices.Both);
			RazerDevice m = mouse;
			bool mode = m != null && m.SetDeviceMode(0);
			keyboard?.SetDeviceMode(0);
			Cfg.Log("resync: slot records dropped" + ((m != null) ? ", mouse in normal mode: " + mode : ", no mouse found") +
				"; writing \"" + ActiveMouse + "\" again");
			if (m == null)
			{
				return done + "The Naga was not found. Plug it in and press RESYNC MOUSE again.";
			}
			string msg = done + "Writing \"" + ActiveMouse + "\" into the mouse again; the log below says when it is done.";
			if (restarted <= 0)
			{
				msg += " Windows could not restart the mouse (" + (problem ?? "unknown") + "): if the buttons are still " +
					"swapped, unplug it, plug it back in and press RESYNC MOUSE again.";
			}
			return msg;
		});
	}

	// Runs work on the device worker (e.g. reads for the UI). Only the latest pending request of a kind runs;
	// a replaced one completes with default.
	public Task<T> RunOnDevices<T>(string kind, Func<T> work)
	{
		TaskCompletionSource<T> tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		worker.Post(kind, () =>
		{
			try
			{
				tcs.TrySetResult(work());
			}
			catch (Exception ex)
			{
				tcs.TrySetException(ex);
			}
		}).ContinueWith((Task<bool> t) =>
		{
			tcs.TrySetResult(default(T));
		}, TaskScheduler.Default);
		return tcs.Task;
	}

	// Writes a profile into an onboard slot on the device worker; progress is called on the worker.
	// Result: null = ok, otherwise why not.
	public Task<string> WriteOnboardSlot(int slot, string profileName, Action<string> progress = null)
	{
		if (slot < 1 || slot > OnboardSlots.SlotCount)
		{
			return Task.FromResult("Slot must be 1-5");
		}
		MouseProfile p;
		lock (stateLock)
		{
			p = FindMouse(profileName)?.Clone();
		}
		if (p == null)
		{
			return Task.FromResult("no profile \"" + profileName + "\"");
		}
		if (DryRun)
		{
			return Task.FromResult("dry run");
		}
		TaskCompletionSource<string> tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		worker.Post("onboard", () =>
		{
			RazerDevice m = mouse;
			string err;
			try
			{
				err = (m == null) ? "Naga not found" : liveProfile.WriteSlot(m, slot, p, progress);
				if (m != null && slot == m.ActiveStorage())
				{
					// The slot the mouse is running now has this profile's DPI and lighting: what was last sent is
					// no longer what the mouse shows, so the next sync sends the active profile's values again.
					m.InvalidateCache();
					liveProfile.ForgetShownLighting();
				}
			}
			catch (Exception ex)
			{
				err = ex.Message;
			}
			Cfg.Log($"onboard slot {slot} <- {p.Name}: {err ?? "ok"}");
			tcs.TrySetResult(err);
		}).ContinueWith((Task<bool> t) =>
		{
			tcs.TrySetResult("cancelled: another write was requested");
		}, TaskScheduler.Default);
		return tcs.Task;
	}

	// Applies the profile's lighting now if it is the active mouse profile (otherwise it is applied when the
	// profile becomes active). null = ok; only a bad setting is reported here, device errors go to the log.
	public string ApplyMouseLighting(MouseProfile p)
	{
		if (p?.Lighting == null)
		{
			return null;
		}
		string invalid = MouseLighting.Validate(p.Lighting);
		if (invalid != null)
		{
			return invalid;
		}
		if (mouse == null || DryRun)
		{
			return null;
		}
		bool active;
		lock (stateLock)
		{
			active = p.Name == ActiveMouse;
		}
		if (!active)
		{
			SchedulePrewrite(p.Name);
			return null;
		}
		worker.Post("mouseLighting", () =>
		{
			RazerDevice m = mouse;
			MouseLightingSettings s;
			lock (stateLock)
			{
				s = FindMouse(ActiveMouse)?.Lighting;
			}
			if (m != null && s != null)
			{
				liveProfile.ApplyLighting(m, s, LiveWrite, force: true);
			}
		});
		if (LiveWrite)
		{
			// The live slot stores the lighting too: write it again once the user stops changing it.
			// Not when a game came to the front meanwhile: the mouse already shows the light, and thirty commands would
			// go to it during play. The write then happens after the game.
			worker.Post("lightingSlot", WriteLightingSlot, 1500);
		}
		return null;
	}

	// A colour change waits for a game to leave the foreground.
	private volatile bool skippedLighting;

	private void WriteLightingSlot()
	{
		if (gameInFront)
		{
			skippedLighting = true;
			return;
		}
		skippedLighting = false;
		if (!worker.IsPending("mouse"))
		{
			RequestMouse(0);
		}
	}

	// Applies the keyboard profile's effect and brightness now if it is the active one. False when the keyboard
	// is not connected or the effect is unknown.
	public bool ApplyKbLighting(KbProfile p)
	{
		if (p == null)
		{
			return false;
		}
		if (keyboard == null || DryRun)
		{
			return false;
		}
		bool active;
		lock (stateLock)
		{
			active = p.Name == ActiveKeyboard;
		}
		if (active)
		{
			RequestKeyboard(forceLighting: true);
		}
		return true;
	}

	// ---- Razer leftovers --------------------------------------------------------------------------------------

	public void RefreshRazer()
	{
		RefreshRazer(deep: true);
	}

	// deep: also look for the Razer services, the upgrade task and the RunOnce values (a few hundred registry
	// reads and possibly schtasks.exe). A shallow check keeps what an earlier deep one found.
	public void RefreshRazer(bool deep)
	{
		RazerLeftovers r = RazerLeftovers.Check(deep);
		RazerLeftovers old = Razer;
		if (!deep && old != null && old.Deep)
		{
			r.Deep = true;
			r.Services = old.Services;
			r.UpgradeTask = old.UpgradeTask;
			r.RunOnce = old.RunOnce;
			r.Tasks = old.Tasks;
			r.FirewallRules = old.FirewallRules;
		}
		string before = old?.ToString();
		Razer = r;
		if (r.ToString() != before)
		{
			Cfg.Log("razer software: " + r);
			if (r.SynapseRunning)
			{
				Cfg.Log("Razer Synapse is running: it can change the lighting and switch the mouse's slots behind LiteSynapse");
				// It writes its own profiles into the slots: none of LiteSynapse's records can be trusted now, so
				// they are written again: right away on the desktop, so that a game start does not have to.
				worker.Post("forget-slots", () =>
				{
					liveProfile.ForgetAll();
					Cfg.Log("Razer Synapse was seen: the mouse's slots will be written again");
					// Not when a sync is waiting already: posting again would run a delayed desktop restore early.
					if (!gameInFront && !worker.IsPending("mouse"))
					{
						RequestMouse(0);
					}
				});
			}
			if (r.DeadDevices.Count > 0)
			{
				// Windows could not start a Razer device (a Razer driver install went wrong): say so where the user
				// will see it, since the device itself gives no sign beyond lighting up at boot and going dark.
				string what = string.Join("; ", r.DeadDevices.Select((DeadDevice d) => d.Label));
				Cfg.Log("razer devices not working: " + what + " - Performance > RAZER > FIX DEAD RAZER DEVICES");
				TrayHost.RequestBalloon("Razer device not working", what + ". Open LiteSynapse > Performance > RAZER > FIX DEAD RAZER DEVICES.");
			}
		}
		Notify();
	}

	// Runs an elevated clean-up step (UAC prompt) and checks again. Blocks until the step finished.
	public PerfResult RazerCleanup(string action)
	{
		if (DryRun)
		{
			return new PerfResult("Not in a test run.", Problem: true);
		}
		PerfResult msg = RazerLeftovers.Cleanup(action, Razer);
		if (action == "fixInput" && msg.Text == RazerLeftovers.FixStarted)
		{
			// The recovery script needs the devices free (it closes LiteSynapse itself otherwise): leave cleanly in a
			// few seconds, once the window has shown the message. Shutdown puts the mouse back on its own slot.
			Cfg.Log("razer fix: LiteSynapse exits so the recovery script can set the devices up again");
			Task.Delay(4000).ContinueWith((Task _) =>
			{
				if (!TrayHost.RequestExit())
				{
					Environment.Exit(0);
				}
			});
			return msg;
		}
		RefreshRazer();
		ScanStale = true;
		return msg;
	}

	// Looks at the start-up programs, the optional services and the network (a second or so). On demand only.
	// Like the other slow Performance jobs below it runs on the caller's thread, which the page has set to below normal
	// priority: handing it to the thread pool could run it at normal priority next to a game that is starting.
	public void RunScan()
	{
		Scan = SystemScanner.Check();
		ScanStale = false;
		Notify();
	}

	// A change made from one Performance page that another page's data describes (the Razer clean-up removes
	// start-up entries): that page reads again next time it is shown.
	public volatile bool ScanStale;

	// The Performance tab's job in flight (an apply can outlive the window, which closes for a game), so a
	// reopened tab waits for it and shows its result instead of offering a second one alongside.
	public Task<PerfResult> PerfJob;

	public int PerfJobPage;

	// Asks Windows how the devices' power management is set. This starts PowerShell for a WMI query, so it
	// happens only when the Device page is open or a change was just made - never at start-up.
	public void RefreshTuning()
	{
		try
		{
			Tuning = DeviceTuning.Check();
		}
		catch (Exception ex)
		{
			Cfg.Log("device tuning check: " + ex.Message);
		}
	}

	private void StartRazerCheck()
	{
		Thread t = new Thread(() =>
		{
			// Let the startup profile apply first; this is a few registry reads, not urgent. The heavy part (every
			// Windows service, the scheduled task) waits until the window asks, so starting a game right after
			// sign-in never competes with it.
			Thread.Sleep(5000);
			InputEngine.WarmUpCollections();
			try
			{
				RefreshRazer(deep: false);
			}
			catch (Exception ex)
			{
				Cfg.Log("razer check: " + ex.Message);
			}
		})
		{
			IsBackground = true,
			Name = "LiteSynapse razer check",
			Priority = ThreadPriority.BelowNormal
		};
		t.Start();
	}

	// ---- Foreground and profiles ------------------------------------------------------------------------------

	public void Start()
	{
		Check();
		if (currentKey == "\0")
		{
			// The program in front could not be read (or it is LiteSynapse): start on the desktop profiles.
			Evaluate(force: true);
		}
		StartRazerCheck();
	}

	// Called on every foreground change (tray thread). Must stay fast and must never throw.
	public void Check()
	{
		try
		{
			// Windows sends EVENT_SYSTEM_FOREGROUND again for the same window (a game that re-activates itself, an
			// overlay closing, a click on the window that is already in front). Two cheap calls tell us that, and
			// then nothing else runs: no process handle, no path, no rule matching.
			Native.ForegroundWindow(out nint hwnd, out uint fg);
			if (hwnd != IntPtr.Zero && hwnd == fgWindow && fg == fgPid)
			{
				return;
			}
			string path = Native.ForegroundExePath(out uint pid);
			if (path == null)
			{
				if (hwnd != IntPtr.Zero && fg != 0)
				{
					// A program whose name Windows will not give (a protected game, or one that just closed). It
					// could be an anti-cheat game, so the hook comes off until something known is in front.
					fgWindow = IntPtr.Zero;
					lock (stateLock)
					{
						if (!unknownInFront)
						{
							unknownInFront = true;
							UpdateEngineLocked(force: false);
						}
					}
				}
				return;
			}
			fgWindow = hwnd;
			string exe = Path.GetFileName(path);
			if (string.Equals(exe, selfExe, StringComparison.OrdinalIgnoreCase))
			{
				// LiteSynapse's own window: keep the game's state, but no game is in front now and the keyboard
				// hook leaves keys alone.
				gameInFront = false;
				// fgPid still belongs to the program before this window, so the cheap check above must not match
				// on it next time.
				fgWindow = IntPtr.Zero;
				lock (stateLock)
				{
					unknownInFront = false;
					if (!selfInFront)
					{
						selfInFront = true;
						UpdateEngineLocked(force: false);
					}
				}
				return;
			}
			GameRule rule;
			lock (stateLock)
			{
				rule = GameRule.Find(games, exe, path);
			}
			gameInFront = rule != null;
			if (!gameInFront && skippedLighting)
			{
				// The same wait as after any game: a quick alt-tab must not start it.
				worker.Post("lightingSlot", WriteLightingSlot, ServicePlan.RestoreDelayMs);
			}
			if (!gameInFront && skippedPrewrite != null)
			{
				string again = skippedPrewrite;
				skippedPrewrite = null;
				SchedulePrewrite(again);
			}
			bool elevatedChanged = false;
			if (pid != fgPid || (rule != null) != (fgRule != null))
			{
				bool elevated = rule != null && !selfElevated && Native.IsProcessElevated(pid) == true;
				if (elevated != ElevatedGame)
				{
					ElevatedGame = elevated;
					elevatedChanged = true;
					if (elevated && pid != elevatedLoggedPid)
					{
						elevatedLoggedPid = pid;
						Cfg.Log($"\"{exe}\" runs as administrator and LiteSynapse does not: Windows blocks macros and remaps there. Run LiteSynapse as administrator to use them in this game.");
					}
				}
			}
			lock (stateLock)
			{
				fgExe = exe;
				fgPath = path;
				fgPid = pid;
				fgRule = rule;
				// Evaluate below gives the keyboard hook its keys back.
				selfInFront = false;
				unknownInFront = false;
				if (!ServicePlan.IsShellOrSelf(exe, selfExe))
				{
					LastGameExe = exe;
				}
			}
			bool notified = Evaluate(force: false);
			if (elevatedChanged && !notified)
			{
				Notify();
			}
			if (failedWrite != null && rule == null && !AntiCheat.IsProtectedExe(exe))
			{
				worker.Post("write-notice", TellFailedWrite, ServicePlan.RestoreDelayMs);
			}
		}
		catch (Exception ex)
		{
			Cfg.Log("foreground: " + ex.Message);
		}
	}

	// Device worker, a moment after a game left the foreground: says that its profile is not on the mouse.
	private void TellFailedWrite()
	{
		string profile = failedWrite;
		if (profile == null || GameInFrontNow())
		{
			return;
		}
		failedWrite = null;
		TrayHost.RequestBalloon("Mouse profile not written", "The Naga did not take the \"" + profile +
			"\" profile. Open LiteSynapse, Settings, RESYNC MOUSE.");
	}

	// Looks at what is in front right now, which Check may not have processed yet. A program Windows will not name
	// counts as a game: it could be a protected one.
	private bool GameInFrontNow()
	{
		if (gameInFront)
		{
			return true;
		}
		string front = Native.ForegroundExePath(out uint pid);
		if (front == null)
		{
			return pid != 0;
		}
		string exe = Path.GetFileName(front);
		return pid != (uint)Environment.ProcessId && (AntiCheat.IsProtectedExe(exe) || FindGame(exe, front) != null);
	}

	// Applies the last foreground program's rule. In automatic mode the profiles follow it; when the user picked
	// a profile by hand the profiles stay and only "in game" follows it. Returns true if Changed was raised.
	private bool Evaluate(bool force)
	{
		bool changed = false;
		lock (stateLock)
		{
			GameRule rule = fgRule;
			bool wasInGame = InGame;
			InGame = rule != null;
			if (Auto)
			{
				string kb = (rule == null) ? DefaultKeyboard : ServicePlan.GameKeyboard(rule, settings.GameKeyboardDefault, KeyboardExists);
				string key = (rule == null) ? "" : (rule.Profile + "|" + kb);
				if (force || key != currentKey)
				{
					// Recorded once applied: an apply that throws is tried again next time, instead of the key
					// matching and the game running the desktop profile for the whole session.
					ApplyLocked(rule?.Profile ?? DefaultMouse, kb, rule != null, debounce: true);
					currentKey = key;
					changed = true;
				}
			}
			if (!changed)
			{
				changed = InGame != wasInGame;
				UpdateEngineLocked(force && !Auto);
			}
		}
		if (changed)
		{
			Notify();
		}
		return changed;
	}

	public void SelectMouse(string name)
	{
		Auto = false;
		ApplyNames(name, ActiveKeyboard, inGame: true);
	}

	public void SelectKeyboard(string name)
	{
		Auto = false;
		ApplyNames(ActiveMouse, (name == "(none)") ? "" : name, inGame: true);
	}

	// The Settings switch: remembered across restarts (a pick by hand is not).
	public void SetAutoSaved(bool on)
	{
		lock (stateLock)
		{
			settings.Auto = on;
		}
		SaveSettings();
		SetAuto(on);
	}

	// Runs a change to the profile and game lists under the lock the tray thread and the device worker read
	// them under, so an edit in the window cannot break a game check running at the same moment.
	public void Edit(Action change)
	{
		lock (stateLock)
		{
			change();
		}
	}

	public void SetAuto(bool on)
	{
		Auto = on;
		if (on)
		{
			ForceRecheck();
			Evaluate(force: true);
		}
		else
		{
			Notify();
		}
	}

	// Makes these profiles active; the mouse runs mouseName from a live slot right away. In automatic mode inGame
	// says whether a linked game is in front; with a profile picked by hand that follows the foreground program.
	public void ApplyNames(string mouseName, string kbName, bool inGame)
	{
		lock (stateLock)
		{
			InGame = Auto ? inGame : (fgRule != null);
			ApplyLocked(mouseName, kbName, InGame, debounce: false);
		}
		Notify();
	}

	// Applies the current profiles to the devices and the keyboard hook again.
	public void Reapply()
	{
		if (Auto)
		{
			Evaluate(force: true);
			return;
		}
		lock (stateLock)
		{
			ApplyLocked(ActiveMouse, ActiveKeyboard, mouseShownGame, debounce: false);
		}
		Notify();
	}

	public void SetLiveWrite(bool on)
	{
		lock (stateLock)
		{
			LiveWrite = on;
			settings.LiveWrite = on;
			SaveSettings();
			ApplyLocked(ActiveMouse, ActiveKeyboard, mouseShownGame, debounce: false);
		}
		Notify();
	}

	// Caller holds stateLock. Sets the target, updates the keyboard hook right away and asks the worker to bring
	// the devices there. game: mouseName is a game's profile. debounce: going from a game's profile back to the
	// desktop profile waits ServicePlan.RestoreDelayMs (cancelled if a game comes back first), so a quick alt-tab
	// does not switch slots twice.
	private void ApplyLocked(string mouseName, string kbName, bool game, bool debounce)
	{
		ActiveMouse = mouseName ?? "";
		ActiveKeyboard = kbName ?? "";
		if (liveFailed)
		{
			// The message belongs to the profile before this one.
			liveFailed = false;
			LiveStatus = "";
		}
		generation++;
		if (game && ActiveMouse.Length > 0)
		{
			lastGameProfile = ActiveMouse;
		}
		SetTrayText();
		Cfg.Log("profile -> " + ActiveMouse + " / " + (FindKeyboard(kbName)?.Name ?? "(none)"));
		if (DryRun)
		{
			return;
		}
		UpdateEngineLocked(force: true);
		int delay = ServicePlan.MouseDelay(mouseShownGame, game, debounce);
		// A linked game just left the foreground (the same debounced restore the mouse uses). CS2 closed or was
		// alt-tabbed away; if it comes back within the delay the "reclaim" job below is cancelled.
		bool leftLinkedGame = debounce && mouseShownGame && !game;
		mouseShownGame = game;
		RequestMouse(delay);
		// The keyboard's lighting waits as long as the mouse: a moment out of a game (an overlay, a quick
		// alt-tab) must not rewrite it twice. The input engine above has already switched.
		RequestKeyboard(forceLighting: false, delay);
		// Post-game memory reclaim: scheduled on the same debounce as the mouse restore, cancelled if a linked
		// game comes back, and re-checked at run time so a full compacting GC can only ever land on the desktop.
		if (game)
		{
			worker.Cancel("reclaim");
		}
		else if (leftLinkedGame)
		{
			worker.Post("reclaim", ReclaimAfterGame, ServicePlan.RestoreDelayMs);
		}
	}

	// Runs on the device-worker thread, RestoreDelayMs after a linked game left the foreground, only if none has
	// come back. The compacting gen-2 GC in Native.ReclaimMemory briefly suspends every managed thread (the
	// keyboard hook included), which is fine on the desktop but must never land mid-match - hence the debounce,
	// the Cancel on re-entry above, and this live re-check. It never touches the device, so it does not fight the
	// mouse restore on the wire.
	private void ReclaimAfterGame()
	{
		if (CanReclaim())
		{
			Native.ReclaimMemory();
			Cfg.Log("post-game memory reclaim");
		}
	}

	// False while a blocking, compacting collection could be felt: a game is in front, or the keyboard hook is armed
	// (e.g. "Run macros anywhere" on the desktop) - it suspends every managed thread, the hook's included, which would
	// hitch keystrokes. The memory is only given back later: after the next game, or when the window closes again.
	public bool CanReclaim()
	{
		return !InGame && !EngineBusy && !GameInFrontNow();
	}

	// Caller holds stateLock. Gives the keyboard hook what the current state needs; unchanged inputs are not
	// sent again unless force (a new profile apply refreshes the hook, as it always did).
	private void UpdateEngineLocked(bool force)
	{
		if (DryRun)
		{
			return;
		}
		MouseProfile mp = FindMouse(ActiveMouse);
		KbProfile kp = FindKeyboard(ActiveKeyboard);
		bool onboard = LiveWrite && mouse != null && mp != null && !liveFailed;
		bool game = InGame && !selfInFront;
		// While LiteSynapse's own window is in front, fgExe is still the program before it; the engine is off then.
		string exe = selfInFront ? null : fgExe;
		EngineInputs e = ServicePlan.Engine(mp, kp, game, onboard, fgRule?.Profile, sleeping || locked || unknownInFront, pickedByHand: !Auto && !selfInFront, foregroundExe: exe, macrosEverywhere: settings.MacrosEverywhere && !selfInFront, ruleHasAntiCheat: fgRule?.HasAntiCheat == true);
		if (!force && engineSet && e == engineInputs)
		{
			return;
		}
		bool blocked = !sleeping && !locked && ServicePlan.BlockedByAntiCheat(game, fgRule?.Profile, exe, fgRule?.HasAntiCheat == true);
		if (blocked && !antiCheatBlocked)
		{
			string what = AntiCheat.IsProtectedExe(exe) ? exe : (fgRule?.Profile ?? ActiveMouse);
			Cfg.Log("\"" + what + "\" has anti-cheat: keyboard hook, macros and software remaps are off while it is in front");
		}
		antiCheatBlocked = blocked;
		// Recorded as applied only once it is: a profile the engine cannot take (a broken entry in
		// profiles.json) is logged and tried again, instead of being skipped as "already applied" forever.
		try
		{
			engine.SetProfile(e.Mouse, e.Keyboard, store.Macros, e.InGame, e.LinkedGame, e.MacroMouse);
			engineInputs = e;
			engineSet = true;
		}
		catch (Exception ex)
		{
			engineSet = false;
			Cfg.Log("input engine: profile not applied: " + ex.Message);
		}
	}

	// ---- Device worker jobs ----------------------------------------------------------------------------------

	private void RequestMouse(int delayMs)
	{
		if (!DryRun)
		{
			worker.Post("mouse", SyncMouse, delayMs);
		}
	}

	private void RequestKeyboard(bool forceLighting, int delayMs = 0)
	{
		if (DryRun)
		{
			return;
		}
		if (forceLighting)
		{
			Interlocked.Exchange(ref kbForce, 1);
		}
		worker.Post("kb", SyncKeyboard, delayMs);
	}

	private void SchedulePrewrite(string profile)
	{
		if (DryRun || !LiveWrite || string.IsNullOrEmpty(profile))
		{
			return;
		}
		lock (stateLock)
		{
			if (!ServicePlan.IsLinked(games, profile))
			{
				return;
			}
		}
		worker.Post("prewrite", () => Prewrite(profile), 2000);
	}

	// Brings the mouse to the active profile: it runs it from a live slot (with live profiles off: DPI and polling
	// are sent to the slot the user picked on the mouse).
	private void SyncMouse()
	{
		MouseProfile mp;
		bool useSlots;
		int gen;
		lock (stateLock)
		{
			// A private snapshot taken under the lock: the worker writes this to the mouse (a long USB operation)
			// off-lock, so it must not enumerate Buttons/lighting while the UI edits the live profile. The UI's
			// own edits take the lock too (via app.Edit), so the clone is a consistent point-in-time copy.
			mp = FindMouse(ActiveMouse)?.Clone();
			useSlots = LiveWrite;
			gen = generation;
		}
		RazerDevice m = mouse;
		if (m == null || mp == null)
		{
			if (m == null && LiveStatus.Length > 0)
			{
				LiveStatus = "";
				Notify();
			}
			return;
		}
		bool switched = false;
		bool failed = false;
		bool current = true;
		string status = "";
		if (useSlots)
		{
			// The first write after a start, and after the mouse comes back, never trusts the slot records: Razer
			// Synapse (a reinstall writes its stock layout) or a driver reset may have changed the mouse's memory
			// while LiteSynapse was not watching, and a trusted record then left the mouse on the wrong layout.
			//
			// But a forced write is the whole profile (~30 control transfers to the mouse): never start one while a
			// game is in front, where it would share the mouse's USB endpoint with the game's 1000 Hz polling for a
			// moment. While a game is in front, do the normal plan (a cheap slot switch when the records still match,
			// which they do across an ordinary reconnect - onboard memory survives unplugging); the forced
			// re-validation waits for the game to leave the foreground, since firstMouseWrite stays set until it runs.
			bool forceNow = firstMouseWrite && !gameInFront;
			if (forceNow && lastGameProfile == null)
			{
				// Read before the write, which may go to the slot that names it.
				Dictionary<string, string> names = liveProfile.Names();
				lock (stateLock)
				{
					lastGameProfile ??= ServicePlan.LastLiveGame(names, games, mp.Name);
				}
			}
			// The game came back while this wrote: its own request is waiting, and its profile is still active.
			string err = liveProfile.Apply(m, mp, force: forceNow, abort: () => gameInFront && gen != Volatile.Read(ref generation));
			if (liveProfile.Aborted)
			{
				Cfg.Log("live: " + err);
				return;
			}
			failed = err != null;
			switched = liveProfile.Switched;
			if (failed)
			{
				Cfg.Log("live profile failed: " + err);
				status = "Could not write to the mouse: " + err;
			}
			else
			{
				if (forceNow)
				{
					firstMouseWrite = false;
					liveProfile.ForgetOtherLiveSlots();
				}
				if (!gameInFront)
				{
					// This write may have taken the slot the last game's profile was waiting in, or an earlier
					// pre-write was lost: put it back now, on the desktop, so the next game start is still only a slot
					// switch. Costs one read when the slot already holds it.
					string next = lastGameProfile;
					if (next != null && next != mp.Name)
					{
						SchedulePrewrite(next);
					}
				}
				status = liveProfile.Status;
				Cfg.Log("live: " + status);
				WriteWorked(mp.Name);
			}
			bool retry = false;
			lock (stateLock)
			{
				if (!failed || gen != mouseRetryGen)
				{
					mouseRetries = 0;
					mouseRetryGen = gen;
				}
				current = gen == generation;
				if (failed && current && mouseRetries < 3)
				{
					mouseRetries++;
					retry = true;
				}
				else if (failed && current && mouseShownGame)
				{
					failedWrite = mp.Name;
				}
				if (current && failed != liveFailed)
				{
					// Fall back to software remaps while the mouse cannot run the profile itself (and back).
					liveFailed = failed;
					UpdateEngineLocked(force: true);
				}
			}
			if (retry)
			{
				// One missed USB answer (just after a wake or a replug) must not leave the wrong profile on the mouse
				// until the next profile change.
				Cfg.Log("live profile: trying again in 2 s");
				RequestMouse(2000);
			}
		}
		else
		{
			// Live profiles are off: leave a live slot the mouse may still be on (also after a restart or a
			// reconnect, when LiveSlot is not known). Costs one read when the mouse is already on its own slot.
			string err = liveProfile.Restore(m);
			switched = liveProfile.Switched;
			if (err != null)
			{
				Cfg.Log("leaving the live slot failed: " + err);
			}
			else if (switched)
			{
				Cfg.Log("live profiles off: " + liveProfile.Status);
			}
			if (mp.Name != lastMouseName)
			{
				// The user may have changed DPI with the mouse's buttons: send the new profile's values.
				m.InvalidateCache();
			}
			bool dpiOk = m.SetDpi(mp.Dpi, out int sentTo);
			if (OnboardSlots.IsLiveSlot(sentTo))
			{
				// That slot now holds a DPI its recorded profile does not.
				liveProfile.ForgetSlot(sentTo);
			}
			bool pollOk = m.SetPolling(mp.PollingRate);
			Cfg.Log($"mouse dpi {mp.Dpi}:{dpiOk} poll {mp.PollingRate}:{pollOk}");
		}
		lastMouseName = mp.Name;
		// After a failed write the mouse may be on a slot that holds another profile: that slot keeps its own lighting.
		if (mp.Lighting != null && !failed)
		{
			liveProfile.ApplyLighting(m, mp.Lighting, LiveWrite, force: false, switched: switched, gameInFront: gameInFront);
		}
		// A failure of a profile that is no longer the active one is not worth showing.
		if (status != LiveStatus && (!failed || current))
		{
			LiveStatus = status;
			Notify();
		}
		if (!gameInFront)
		{
			SaveLastGame();
		}
	}

	private void WriteWorked(string profile)
	{
		if (failedWrite == profile)
		{
			failedWrite = null;
		}
	}

	// Not while a game is in front: saving flushes to the disk.
	private void SaveLastGame()
	{
		lock (stateLock)
		{
			if (lastGameProfile != null && settings.LastGameProfile != lastGameProfile)
			{
				settings.LastGameProfile = lastGameProfile;
				SaveSettings();
			}
		}
	}

	private void SyncKeyboard()
	{
		bool force = Interlocked.Exchange(ref kbForce, 0) != 0;
		KbProfile kp;
		lock (stateLock)
		{
			kp = FindKeyboard(ActiveKeyboard);
		}
		RazerDevice k = keyboard;
		if (k == null || kp == null)
		{
			return;
		}
		bool changed = kp.Name != lastKbName;
		if (changed)
		{
			// The brightness keys on the keyboard may have changed it: send the new profile's brightness. The
			// effect is only sent when it differs - two profiles with the same backlight switched on every
			// alt-tab used to send it again each time.
			k.InvalidateCache();
			lastKbName = kp.Name;
		}
		string name = KbLighting.Normalize(kp.Effect);
		string effect = name + "|" + kp.EffectSpeed;
		if (force || effect != lastKbEffect)
		{
			bool ok = KbLighting.Apply(k, name, kp.EffectSpeed, kp.Brightness);
			lastKbEffect = ok ? effect : null;
			Cfg.Log($"kb brightness {kp.Brightness}:{ok} effect {name}");
		}
		else
		{
			bool ok2 = k.SetBrightness(kp.Brightness);
			if (changed || !ok2)
			{
				Cfg.Log($"kb brightness {kp.Brightness}:{ok2}");
			}
		}
	}

	// The active keyboard profile's brightness, through the device worker like every other device write.
	public void ApplyKbBrightness()
	{
		if (keyboard != null && !DryRun)
		{
			RequestKeyboard(forceLighting: false);
		}
	}

	private void Prewrite(string profile)
	{
		MouseProfile mp;
		bool skip;
		lock (stateLock)
		{
			// Private snapshot under the lock (see SyncMouse): this pre-write enumerates the profile off-lock.
			mp = FindMouse(profile)?.Clone();
			skip = !LiveWrite || ActiveMouse == profile;
		}
		RazerDevice m = mouse;
		if (mp == null || skip || m == null)
		{
			return;
		}
		if (gameInFront)
		{
			// Never write the mouse's memory while a game is in front: tried again when the game leaves.
			Cfg.Log("pre-write of \"" + profile + "\" skipped: a game is in front");
			skippedPrewrite = profile;
			return;
		}
		if (worker.IsPending("mouse"))
		{
			// The mouse is about to move to another slot; only after that is it known which slot is free.
			SchedulePrewrite(profile);
			return;
		}
		// And stop between commands if one comes to the front while it writes, rather than finishing thirty
		// flash writes under it.
		string err = liveProfile.Prewrite(m, mp, () => gameInFront);
		if (err != null)
		{
			Cfg.Log("pre-write failed: " + err);
			if (profile != prewriteFailed)
			{
				prewriteFailed = profile;
				prewriteRetries = 0;
			}
			if (gameInFront)
			{
				skippedPrewrite = profile;
			}
			else if (prewriteRetries < 3)
			{
				prewriteRetries++;
				SchedulePrewrite(profile);
			}
		}
		else
		{
			prewriteFailed = null;
			WriteWorked(profile);
			Notify();
		}
	}

	// Finds the devices again. reset: the devices to start over with, handles and cached values included, even if they
	// are still there (they may have been re-plugged or have lost their settings). Re-applies the state of each device
	// that changed, and leaves the other alone.
	private void SyncDevices(RazerDevices reset)
	{
		RazerDevices changed = RazerDevices.None;
		RazerDevice m = mouse;
		if (m != null && m.Alive())
		{
			if ((reset & RazerDevices.Mouse) != 0)
			{
				m.Reset();
				changed |= RazerDevices.Mouse;
			}
		}
		else
		{
			RazerDevice found = RazerDevice.Find(NagaPid, "Naga");
			if (found != null || m != null)
			{
				mouse = found;
				m?.Dispose();
				changed |= RazerDevices.Mouse;
				// A mouse that comes back may have been on another PC's Synapse in between: its first write is forced.
				firstMouseWrite = true;
				Cfg.Log((found != null) ? "Naga connected" : "Naga disconnected");
			}
		}
		RazerDevice k = keyboard;
		if (k != null && k.Alive())
		{
			if ((reset & RazerDevices.Keyboard) != 0)
			{
				k.Reset();
				changed |= RazerDevices.Keyboard;
			}
		}
		else
		{
			RazerDevice found2 = RazerDevice.Find(KeyboardPid, "BlackWidow Lite");
			if (found2 != null || k != null)
			{
				keyboard = found2;
				k?.Dispose();
				changed |= RazerDevices.Keyboard;
				Cfg.Log((found2 != null) ? "BlackWidow Lite connected" : "BlackWidow Lite disconnected");
			}
		}
		if (changed == RazerDevices.None)
		{
			return;
		}
		if ((changed & RazerDevices.Mouse) != 0)
		{
			liveProfile.Forget();
			lastMouseName = null;
			lock (stateLock)
			{
				// The software fallback depends on whether the mouse is there.
				UpdateEngineLocked(force: false);
			}
			RequestMouse(0);
		}
		if ((changed & RazerDevices.Keyboard) != 0)
		{
			lastKbName = null;
			lastKbEffect = null;
			RequestKeyboard(forceLighting: true);
		}
		Notify();
	}

	// ---- Power and session -----------------------------------------------------------------------------------

	public void OnSuspend()
	{
		lock (stateLock)
		{
			sleeping = true;
			UpdateEngineLocked(force: false);
		}
		worker.Cancel("prewrite");
		Cfg.Log("suspend: keyboard hook off");
	}

	public void OnResume()
	{
		lock (stateLock)
		{
			sleeping = false;
			UpdateEngineLocked(force: true);
		}
		// The devices were powered down and get new handles, nothing cached and the state applied again - once,
		// from TrayHost's settle timer after USB has come back. Posting it here as well ran it twice, the first
		// time often before the devices were back, which logged them as disconnected and flipped the input
		// engine to software remaps and back.
		Cfg.Log("resume");
		Notify();
	}

	public void OnSessionLock()
	{
		lock (stateLock)
		{
			locked = true;
			UpdateEngineLocked(force: false);
		}
		Cfg.Log("session locked: keyboard hook off");
	}

	public void OnSessionUnlock()
	{
		lock (stateLock)
		{
			locked = false;
			UpdateEngineLocked(force: true);
		}
		RequestMouse(0);
		RequestKeyboard(forceLighting: false);
		Cfg.Log("session unlocked");
		Notify();
	}

	// Puts the mouse back on the user's own slot (now, no delay), stops the worker and the keyboard hook.
	// Safe to call twice (session end and normal exit).
	public void Shutdown()
	{
		if (Interlocked.Exchange(ref shutdown, 1) != 0)
		{
			return;
		}
		try
		{
			worker.Cancel("prewrite");
			if (LiveWrite && !DryRun && mouse != null)
			{
				worker.Post("mouse", () =>
				{
					RazerDevice m = mouse;
					if (m != null)
					{
						string err = liveProfile.Restore(m);
						Cfg.Log("exit: " + (err ?? ((liveProfile.Status.Length > 0) ? liveProfile.Status : "mouse on its own slot")));
					}
				});
			}
		}
		catch
		{
		}
		worker.Dispose();
		if (!DryRun)
		{
			SaveLastGame();
		}
		engine.Dispose();
		mouse?.Dispose();
		keyboard?.Dispose();
		Cfg.FlushLog(500);
	}

	// ---- Start with Windows ----------------------------------------------------------------------------------

	// The sign-in task's state as last read or set: -1 not read yet, 0 off, 1 on. Read once, off the UI thread
	// (SyncStartup), so the Settings page and the tray menu never wait on Task Scheduler.
	private static int startupState = -1;

	// One Task Scheduler conversation at a time: SyncStartup runs on the thread pool while the Settings switch or
	// the tray menu may be setting the task.
	private static readonly object startupLock = new object();

	// Brings "Start with Windows" over to the sign-in task (StartupTask): the installer's choice when it left one,
	// an older LiteSynapse's Run value (which cannot start a program that asks for administrator rights), and a
	// task registered for an older file or another path. What it carries over is only cleared once the task is set.
	private static void SyncStartup()
	{
		try
		{
			lock (startupLock)
			{
				string me = Environment.ProcessPath;
				bool? want = null;
				bool fromRequest = false;
				bool fromRun = false;
				using (RegistryKey req = Registry.CurrentUser.OpenSubKey(StartupTask.RequestKey))
				{
					if (req?.GetValue(StartupTask.RequestValue) is string r)
					{
						want = r == "1";
						fromRequest = true;
						Cfg.Log("start with Windows: the installer asked for " + (want.Value ? "on" : "off"));
					}
				}
				using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey))
				{
					if (run?.GetValue("LiteSynapse") is string old && old.IndexOf("LiteSynapse", StringComparison.OrdinalIgnoreCase) >= 0)
					{
						// On unless Task Manager had turned it off.
						want ??= StartupApproved.State("LiteSynapse") == "enabled";
						fromRun = true;
					}
				}
				if (want.HasValue)
				{
					if (SetStartupLocked(want.Value) != null)
					{
						// Kept, to be tried again next start.
						return;
					}
					if (fromRequest)
					{
						using RegistryKey req = Registry.CurrentUser.OpenSubKey(StartupTask.RequestKey, writable: true);
						req?.DeleteValue(StartupTask.RequestValue, throwOnMissingValue: false);
					}
					if (fromRun)
					{
						using RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
						run?.DeleteValue("LiteSynapse", throwOnMissingValue: false);
						// Task Manager's entry for a Run value that is gone: removed with it.
						StartupApproved.Enable("LiteSynapse");
						Cfg.Log("start with Windows: moved from the Run key to the sign-in task");
					}
					return;
				}
				// The sign-in task refuses to start LiteSynapse while a DLL sits next to it (it could only be planted).
				try
				{
					string[] dlls = Directory.GetFiles(Path.GetDirectoryName(me) ?? ".", "*.dll");
					if (dlls.Length > 0)
					{
						Cfg.Log("start with Windows: the sign-in task will not start LiteSynapse while these files sit next to it: " +
							string.Join(", ", dlls.Select(Path.GetFileName)) + ". Reinstall LiteSynapse, or delete them.");
					}
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
				}
				bool? state = StartupTask.State(me, out bool stale);
				if (stale)
				{
					// Moved or updated since the task was registered: it follows this copy, with this file's hash.
					if (SetStartupLocked(true) == null)
					{
						Cfg.Log("start with Windows: sign-in task registered again for " + me);
					}
					return;
				}
				// Self-heal: LiteSynapse's own setting (the mirror) says "on", but the task is not on now - it was
				// disabled, deleted or changed by something outside LiteSynapse (a script, Task Scheduler). Register
				// it again, so turning it off always goes through LiteSynapse rather than a stray change silently
				// stopping it. state == null means Task Scheduler could not be read; leave it then, not loop.
				if (state == false && MirrorIsOn())
				{
					if (SetStartupLocked(true) == null)
					{
						Cfg.Log("start with Windows: the sign-in task was off or changed outside LiteSynapse; registered it again");
					}
					return;
				}
				if (state.HasValue)
				{
					Volatile.Write(ref startupState, state.Value ? 1 : 0);
					Mirror(state.Value);
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
			Cfg.Log("start with Windows: " + ex.Message);
		}
	}

	public static bool IsStartup()
	{
		int s = Volatile.Read(ref startupState);
		if (s >= 0)
		{
			return s == 1;
		}
		lock (startupLock)
		{
			s = Volatile.Read(ref startupState);
			if (s < 0)
			{
				bool? state = StartupTask.State(Environment.ProcessPath, out _);
				s = (state == true) ? 1 : 0;
				if (state.HasValue)
				{
					Volatile.Write(ref startupState, s);
				}
			}
		}
		return s == 1;
	}

	// Registers or removes the sign-in task. Returns null when it worked, else why not (also logged).
	public static string SetStartup(bool on)
	{
		lock (startupLock)
		{
			return SetStartupLocked(on);
		}
	}

	private static string SetStartupLocked(bool on)
	{
		string error = StartupTask.Set(on, Environment.ProcessPath);
		if (error == null)
		{
			Volatile.Write(ref startupState, on ? 1 : 0);
			Mirror(on);
			Cfg.Log("start with Windows: " + (on ? "on (sign-in task, as administrator)" : "off"));
		}
		return error;
	}

	// LiteSynapse's own record of the "Start with Windows" setting (written by Mirror). True when it says on.
	private static bool MirrorIsOn()
	{
		try
		{
			using RegistryKey k = Registry.CurrentUser.OpenSubKey(StartupTask.RequestKey);
			return (k?.GetValue(StartupTask.MirrorValue) as string) == "1";
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
			return false;
		}
	}

	// For the installer's "Start with Windows" checkbox, which cannot read an administrator's task itself.
	private static void Mirror(bool on)
	{
		try
		{
			using RegistryKey k = Registry.CurrentUser.CreateSubKey(StartupTask.RequestKey);
			k.SetValue(StartupTask.MirrorValue, on ? "1" : "0");
			// And the task's name, for the uninstaller's fallback when LiteSynapse itself cannot run.
			k.SetValue(StartupTask.TaskNameValue, StartupTask.Name);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
		}
	}
}
