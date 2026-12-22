using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32;

namespace LiteSynapse;

// What the scanner looks for and what it is allowed to turn off.
//
// LiteSynapse is not an antivirus and never says a file is malware. It reports facts about what starts with
// Windows and what uses the network — where a program lives, whether it carries a signature and whose, whether
// it starts itself — and leaves the verdict to Microsoft Defender, which is already on the PC. "Worth a look"
// here means exactly that.
//
// Turning something off is only ever offered for things on the lists below. Nothing else gets a button, so the
// scanner can never suggest switching off a part of Windows that matters.
internal static class ScanRules
{
	// Folders a normal program does not start itself from. A signed installer may use Temp briefly, but
	// something that starts with Windows from there every time is worth a look.
	internal static readonly string[] LooseFolders = new string[6]
	{
		"\\appdata\\local\\temp\\", "\\windows\\temp\\", "\\downloads\\", "\\users\\public\\",
		"\\appdata\\roaming\\microsoft\\windows\\start menu\\programs\\startup\\", "\\programdata\\temp\\"
	};

	// Programs that keep uploading or downloading in the background. Matched on the process or service name.
	internal static readonly (string Match, string Title, string What)[] NetworkHogs = new (string, string, string)[]
	{
		("GoogleUpdate", "Google updater", "Checks for Chrome updates and downloads them in the background."),
		("AdobeARM", "Adobe updater", "Checks for Adobe updates in the background."),
		("AdobeUpdateService", "Adobe update service", "Downloads Adobe updates in the background."),
		("NvTelemetry", "NVIDIA telemetry", "Uploads driver usage data."),
		("NvContainerLocalSystem", "NVIDIA container", "Runs GeForce Experience's background jobs, including downloads."),
		("SteamService", "Steam service", "Steam's background service; Steam itself also downloads and uploads updates."),
		("EpicOnlineServices", "Epic Online Services", "Epic's background service."),
		("EpicWebHelper", "Epic web helper", "Epic launcher's background helper."),
		("Dropbox", "Dropbox", "Syncs files: can use your whole upload."),
		("OneDrive", "OneDrive", "Syncs files: can use your whole upload."),
		("GoogleDriveFS", "Google Drive", "Syncs files: can use your whole upload."),
		("Creative Cloud", "Adobe Creative Cloud", "Syncs files and downloads updates."),
		("Discord", "Discord", "Stays connected; its updater downloads in the background."),
		("RazerAppEngine", "Razer Synapse", "Signs in and checks for updates in the background.")
	};

	// ---- Pure helpers (tested) -------------------------------------------------------------------------

	// A program that starts itself from one of these folders is worth a look.
	internal static bool IsLooseLocation(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		string p = path.Replace('/', '\\').ToLowerInvariant();
		return LooseFolders.Any(p.Contains);
	}

	// What the scanner says about an item that starts with Windows. Never "malware": these are the facts that
	// make something worth checking with Defender.
	//  signed: the file carries an Authenticode signature; publisher: who signed it (may be empty).
	internal static string Flag(bool fileExists, bool signed, string publisher, string path)
	{
		if (!fileExists)
		{
			return "missing";
		}
		if (IsLooseLocation(path))
		{
			return "location";
		}
		if (!signed)
		{
			return "unsigned";
		}
		return "";
	}

	// The flag for an entry of a Startup folder. A shortcut is judged by the program it points to (target; null
	// when it could not be read, which flags nothing): a shortcut there is the normal way to start something, and
	// the .lnk file itself carries no signature. A program file dropped into the folder is judged by where it is.
	internal static string FolderEntryFlag(string file, bool isShortcut, string target, bool exists, bool signed, string publisher)
	{
		if (isShortcut)
		{
			return (target == null) ? "" : Flag(exists, signed, publisher, target);
		}
		return IsLooseLocation(file) ? "location" : "";
	}

	// Items with a flag are listed first, then by name.
	internal static int Rank(string flag)
	{
		switch (flag)
		{
		case "location":
			return 0;
		case "unsigned":
			return 1;
		case "missing":
			return 2;
		default:
			return 3;
		}
	}

	// Plain words for a flag, shown next to the item.
	internal static string FlagText(string flag)
	{
		switch (flag)
		{
		case "location":
			return "Starts from a temporary or downloads folder, which a normal program does not do.";
		case "unsigned":
			return "Carries no digital signature, so Windows cannot tell you who made it.";
		case "missing":
			return "Its program file is gone: the entry does nothing but is left over.";
		default:
			return "";
		}
	}

	// A known background uploader/downloader, or null.
	internal static (string Match, string Title, string What)? NetworkHog(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return null;
		}
		string n = name.Trim();
		foreach (var row in NetworkHogs)
		{
			if (n.IndexOf(row.Match, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return row;
			}
		}
		return null;
	}

	// Windows Update's Delivery Optimization download mode (HKLM policy / DoSvc setting):
	// 0 = from Microsoft only, 1 = also PCs on your network, 2 = your network only (domain),
	// 3 = also PCs on the internet, 99 = simple, 100 = bypass. 1 and 3 upload to other PCs.
	internal static bool UploadsUpdates(int? mode)
	{
		// No value means the Windows default, which is 1 (LAN peering) on a home PC.
		int m = mode ?? 1;
		return m == 1 || m == 2 || m == 3;
	}

	internal static string DeliveryText(int? mode)
	{
		switch (mode ?? 1)
		{
		case 0:
			return "Downloads from Microsoft only. Nothing is uploaded.";
		case 1:
			return "Also shares updates with PCs on your own network, uploading to them.";
		case 2:
			return "Shares updates with PCs on your network (domain), uploading to them.";
		case 3:
			return "Shares updates with PCs on the internet: it uploads to strangers, which eats your upload.";
		case 99:
			return "Simple mode: downloads from Microsoft only.";
		case 100:
			return "Bypassed.";
		default:
			return "Set to an unknown mode.";
		}
	}
}

// One Windows setting from the catalog, with the state it is in on this PC right now.
public sealed class TweakRow
{
	public string Id { get; set; } = "";

	// input | sched | gpu | net | bg | sec
	public string Group { get; set; } = "";

	public string Title { get; set; } = "";

	// The thing the setting switches, and which side of it helps performance on THIS PC (see
	// Tweaks.Tweak.Thing). Usually the side applying the setting puts it on; see AppliedOn.
	public string Thing { get; set; } = "";

	public bool PerfOn { get; set; }

	// The side applying the setting puts the thing on (Tweaks.Tweak.PerfOn). Fixed per setting, unlike
	// PerfOn: on a dual-chiplet X3D without Process Lasso the low-latency power plan reads ON and helps OFF.
	public bool AppliedOn { get; set; }

	// Can only be applied from here, not undone (Tweaks.Tweak.OneWay).
	public bool OneWay { get; set; }

	// Shown, never switched: the user's own choice (Tweaks.Tweak.ReportOnly).
	public bool ReportOnly { get; set; }

	// What it changes, and why someone would want it.
	public string What { get; set; } = "";

	// What it gives up. Empty when it gives up nothing.
	public string Cost { get; set; } = "";

	// safe | caution | risky
	public string Risk { get; set; } = Tweaks.Safe;

	// Where the setting comes from (see Tweaks.SourceText).
	public string Source { get; set; } = "lite";

	public bool NeedsReboot { get; set; }

	public bool NeedsAdmin { get; set; }

	// on | off | part | other | unknown. "part" is a setting another tool applied only halfway.
	public string State { get; set; } = "unknown";

	// Windows would not say, so State is what LiteSynapse last set (see PerfLedger).
	public bool Remembered { get; set; }

	// LiteSynapse changed it since this boot and it takes effect after a restart.
	public bool Restart { get; set; }

	// Neither side makes a difference on this PC (PerfModel.Either).
	public bool Either { get; set; }

	// Shown under the row in place of the usual line on how the state was found.
	public string Note { get; set; } = "";

	// The state came from the last read made with administrator rights, at this time (UTC).
	public DateTime? FromAdmin { get; set; }

	// LiteSynapse applied it, at this time (UTC), and it still is.
	public DateTime? ChangedAt { get; set; }
}

// One thing the scan found.
public sealed class ScanItem
{
	// startup | service | network
	public string Kind { get; set; } = "startup";

	// What the window shows as the name.
	public string Name { get; set; } = "";

	// Where it lives (a program path, or a service name).
	public string Path { get; set; } = "";

	// Who signed the file, "" when it carries no signature.
	public string Publisher { get; set; } = "";

	// "" | unsigned | location | missing (see ScanRules.Flag). Never a claim that something is malware.
	public string Flag { get; set; } = "";

	// What it costs while it runs.
	public string Costs { get; set; } = "";

	// What the user gives up by turning it off.
	public string Lose { get; set; } = "";

	// on | off | running | stopped | auto | manual | disabled
	public string State { get; set; } = "on";

	// LiteSynapse may turn this one off (a Run value, or a service from the catalog).
	public bool CanDisable { get; set; }

	// It is off now and LiteSynapse can put it back.
	public bool CanEnable { get; set; }

	// safe | caution | risky, for services from the catalog.
	public string Risk { get; set; } = Tweaks.Safe;

	// A service that helps performance while it runs (ServiceCatalog.Row.KeepOn).
	public bool KeepOn { get; set; }

	// For a service: running right now.
	public bool Running { get; set; }

	// For a service: it costs nothing now (PerfModel.IsIdle).
	public bool Idle { get; set; }

	// The Run value's name, the file's name in the Startup folder, or the service name: what the turn-off step works on.
	public string Id { get; set; } = "";

	// For a start-up entry: which of Task Manager's lists has its switch (see StartupApproved). HKCU | HKLM, and
	// Run | Run32 | StartupFolder.
	public string Hive { get; set; } = "";

	public string List { get; set; } = "";

	// Names one start-up entry: the same program can be in several lists.
	public string StartupId => Hive + "|" + List + "|" + Id;

	// It starts for every account on the PC.
	public bool Everyone => Hive == "HKLM";

	// LiteSynapse turned this service off, at this time (UTC), and it still is.
	public DateTime? ChangedAt { get; set; }

	// It holds a network connection right now.
	public bool Network { get; set; }
}

public sealed class ScanResult
{
	public bool Checked { get; set; }

	// on | off | unknown
	public string Defender { get; set; } = "unknown";

	public List<ScanItem> Items { get; set; } = new List<ScanItem>();

	// Windows Update's Delivery Optimization mode, and whether it uploads to other PCs.
	public int DeliveryMode { get; set; } = 1;

	public bool UploadsUpdates { get; set; }

	public string DeliveryText { get; set; } = "";

	// Every Windows setting the Performance page offers, with the state it is in now.
	public List<TweakRow> Tweaks { get; set; } = new List<TweakRow>();

	public int Flagged => Items.Count(i => i.Flag.Length > 0);
}

// Runs the scan on Windows and turns things off. Registry and service reads plus one signature check per
// start-up program: about a second on a normal PC, and only when the user asks for it.
internal static class SystemScanner
{
	private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string ServicesKey = "SYSTEM\\CurrentControlSet\\Services";

	private const string DeliveryPolicy = "SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization";

	private const string DeliverySetting = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\DeliveryOptimization\\Settings";

	public static ScanResult Check()
	{
		ScanResult r = new ScanResult();
		try
		{
			r.Defender = DefenderState();
		}
		catch (Exception ex)
		{
			Cfg.Log("scan (defender): " + ex.Message);
		}
		try
		{
			int? mode = DeliveryMode();
			r.DeliveryMode = mode ?? 1;
			r.UploadsUpdates = ScanRules.UploadsUpdates(mode);
			r.DeliveryText = ScanRules.DeliveryText(mode);
		}
		catch (Exception ex2)
		{
			Cfg.Log("scan (delivery optimization): " + ex2.Message);
		}
		HashSet<string> online = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			online = Net.ProcessesWithConnections();
		}
		catch (Exception ex3)
		{
			Cfg.Log("scan (connections): " + ex3.Message);
		}
		try
		{
			r.Items.AddRange(StartupItems());
		}
		catch (Exception ex4)
		{
			Cfg.Log("scan (startup): " + ex4.Message);
		}
		try
		{
			r.Items.AddRange(ServiceItems(online));
		}
		catch (Exception ex5)
		{
			Cfg.Log("scan (services): " + ex5.Message);
		}
		foreach (ScanItem item in r.Items)
		{
			string exe = System.IO.Path.GetFileNameWithoutExtension(item.Path ?? "");
			if (exe.Length > 0 && online.Contains(exe))
			{
				item.Network = true;
			}
		}
		r.Items.Sort((ScanItem a, ScanItem b) =>
		{
			int byFlag = ScanRules.Rank(a.Flag).CompareTo(ScanRules.Rank(b.Flag));
			return (byFlag != 0) ? byFlag : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
		});
		try
		{
			r.Tweaks = TweakRows();
		}
		catch (Exception ex6)
		{
			Cfg.Log("scan (windows settings): " + ex6.Message);
		}
		r.Checked = true;
		int applied = r.Tweaks.Count((TweakRow t) => t.State == "on");
		Cfg.Log($"system scan: {r.Items.Count} item(s), {r.Flagged} worth a look, " +
			$"{applied}/{r.Tweaks.Count} windows setting(s) on, Defender {r.Defender}");
		return r;
	}

	// on | off | unknown. Read from the registry; policy or tamper protection can hide it, and then it is
	// reported as unknown rather than guessed at.
	private static string DefenderState()
	{
		using RegistryKey policy = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Policies\\Microsoft\\Windows Defender");
		if (policy?.GetValue("DisableAntiSpyware") is int off && off != 0)
		{
			return "off";
		}
		using RegistryKey rtp = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows Defender\\Real-Time Protection");
		if (rtp?.GetValue("DisableRealtimeMonitoring") is int rt)
		{
			return (rt != 0) ? "off" : "on";
		}
		using RegistryKey def = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows Defender");
		return (def != null) ? "on" : "unknown";
	}

	private static int? DeliveryMode()
	{
		using (RegistryKey p = Registry.LocalMachine.OpenSubKey(DeliveryPolicy))
		{
			if (p?.GetValue("DODownloadMode") is int v)
			{
				return v;
			}
		}
		using RegistryKey s = Registry.LocalMachine.OpenSubKey(DeliverySetting);
		return (s?.GetValue("DownloadMode") is int w) ? w : null;
	}

	// Everything in the Run keys plus the two Startup folders.
	private static List<ScanItem> StartupItems()
	{
		List<ScanItem> list = new List<ScanItem>();
		foreach ((RegistryHive hive, string hiveName) in new[] { (RegistryHive.CurrentUser, "HKCU"), (RegistryHive.LocalMachine, "HKLM") })
		{
			foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
			{
				using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
				using RegistryKey run = root.OpenSubKey(RunKey);
				// This account's Run key is one key in both views; the machine's are two, each with its own switches.
				string listName = (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32) ? "Run32" : "Run";
				if (run == null)
				{
					continue;
				}
				foreach (string name in run.GetValueNames())
				{
					// The key's own unnamed default value is not a start-up entry.
					if (string.IsNullOrWhiteSpace(name))
					{
						continue;
					}
					if (list.Any((ScanItem i) => i.Id == name && i.Hive == hiveName && i.List == listName))
					{
						continue;
					}
					// Per item: an unreadable value or a Task Manager switch that will not open loses that one
					// row, not the whole list.
					try
					{
						string command = run.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
						ScanItem item = Describe(name, command, hiveName, listName);
						// LiteSynapse does not put itself on the list.
						if (!string.Equals(name, "LiteSynapse", StringComparison.OrdinalIgnoreCase))
						{
							list.Add(item);
						}
					}
					catch (Exception ex)
					{
						Cfg.Log($"scan (startup {hiveName}\\{name}): " + ex.Message);
					}
				}
			}
		}
		foreach (Environment.SpecialFolder folder in new[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
		{
			string hiveName = (folder == Environment.SpecialFolder.Startup) ? "HKCU" : "HKLM";
			string dir = Environment.GetFolderPath(folder);
			if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
			{
				continue;
			}
			// One unreadable Startup folder must not take the Run entries with it.
			string[] files;
			try
			{
				files = Directory.GetFiles(dir);
			}
			catch (Exception ex)
			{
				Cfg.Log("scan (startup folder " + dir + "): " + ex.Message);
				continue;
			}
			foreach (string file in files)
			{
				string name = System.IO.Path.GetFileNameWithoutExtension(file);
				if (NotAProgram(System.IO.Path.GetFileName(file)) || string.Equals(name, "LiteSynapse", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string fileName = System.IO.Path.GetFileName(file);
				bool off = StartupApproved.IsDisabledElsewhere(Hive(hiveName), "StartupFolder", fileName);
				// A shortcut is judged by the program it points to (ScanRules.FolderEntryFlag): the row shows that
				// program's path and signature, and Defender can be pointed at it.
				bool isShortcut = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
				string target = isShortcut ? ShortcutTarget(file) : null;
				string program = target ?? file;
				bool exists = false;
				try
				{
					exists = program.Length > 0 && File.Exists(program);
				}
				catch
				{
				}
				string publisher = (exists && (target != null || !isShortcut)) ? Signer(program) : "";
				list.Add(new ScanItem
				{
					Kind = "startup",
					Name = name,
					Id = fileName,
					Hive = hiveName,
					List = "StartupFolder",
					Path = program,
					Publisher = publisher,
					Costs = "Starts with Windows from the Startup folder" + ((target != null) ? " (a shortcut to " + program + ")." : "."),
					Lose = "It no longer starts by itself. You can still open it yourself.",
					State = off ? "off" : "on",
					CanDisable = !off,
					CanEnable = off,
					Flag = ScanRules.FolderEntryFlag(file, isShortcut, target, exists, publisher.Length > 0, publisher)
				});
			}
		}
		return list;
	}

	// One Run value: where its program is, who signed it, and whether Task Manager has it turned off.
	private static ScanItem Describe(string name, string command, string hive, string list)
	{
		string path = RazerLeftovers.BinaryPath(Environment.ExpandEnvironmentVariables(command ?? ""));
		bool exists = false;
		try
		{
			exists = path.Length > 0 && File.Exists(path);
		}
		catch
		{
		}
		string publisher = exists ? Signer(path) : "";
		bool off = StartupApproved.IsDisabledElsewhere(Hive(hive), list, name);
		return new ScanItem
		{
			Kind = "startup",
			Name = name,
			Id = name,
			Hive = hive,
			List = list,
			Path = path,
			Publisher = publisher,
			Flag = ScanRules.Flag(exists, publisher.Length > 0, publisher, path),
			Costs = "Starts with Windows" + ((hive == "HKLM") ? " for every account." : "."),
			Lose = "It no longer starts by itself. You can still open it yourself.",
			State = off ? "off" : "on",
			CanDisable = !off,
			CanEnable = off
		};
	}

	private static RegistryHive Hive(string name)
	{
		return (name == "HKLM") ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
	}

	// The program a .lnk shortcut points to (environment variables expanded), or null when it cannot be read.
	// Through the Windows Script Host shell object, late bound: it resolves the link the way Explorer does.
	private static string ShortcutTarget(string lnk)
	{
		object shell = null;
		object link = null;
		try
		{
			Type t = Type.GetTypeFromProgID("WScript.Shell", throwOnError: false);
			if (t == null)
			{
				return null;
			}
			shell = Activator.CreateInstance(t);
			link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[1] { lnk });
			string target = link?.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) as string;
			return string.IsNullOrWhiteSpace(target) ? null : Environment.ExpandEnvironmentVariables(target.Trim());
		}
		catch (Exception ex) when (ex is COMException || ex is TargetInvocationException || ex is MissingMethodException
			|| ex is InvalidCastException || ex is ArgumentException || ex is NotSupportedException)
		{
			Cfg.Log("scan (shortcut " + lnk + "): " + (ex.InnerException ?? ex).Message);
			return null;
		}
		finally
		{
			if (link != null && Marshal.IsComObject(link))
			{
				Marshal.FinalReleaseComObject(link);
			}
			if (shell != null && Marshal.IsComObject(shell))
			{
				Marshal.FinalReleaseComObject(shell);
			}
		}
	}

	// Who signed the file ("" when it carries no signature). This reads the signature's subject; it does not
	// check the certificate chain, so it says who claims to have signed, not that Windows trusts it.
	private static string Signer(string path)
	{
		try
		{
			using X509Certificate cert = X509Certificate.CreateFromSignedFile(path);
			string subject = cert.Subject ?? "";
			foreach (string part in subject.Split(','))
			{
				string t = part.Trim();
				if (t.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
				{
					return t.Substring(3).Trim('"');
				}
			}
			return subject;
		}
		catch
		{
			return "";
		}
	}

	// The services in the catalog, plus any background uploader we know by name. Each row says which start
	// type Windows ships, so a service that is off can be put back from the same list.
	private static List<ScanItem> ServiceItems(HashSet<string> online)
	{
		List<ScanItem> list = new List<ScanItem>();
		PerfLedger ledger = PerfLedger.Load();
		using RegistryKey services = Registry.LocalMachine.OpenSubKey(ServicesKey);
		if (services == null)
		{
			return list;
		}
		string[] names = services.GetSubKeyNames();
		foreach (string name in names)
		{
			ServiceCatalog.Row row = ServiceCatalog.Find(name);
			var hog = ScanRules.NetworkHog(name);
			// A background uploader that is also one Windows must keep is reported, never offered.
			if (row == null && (!hog.HasValue || ServiceCatalog.IsProtected(name)))
			{
				continue;
			}
			try
			{
				using RegistryKey k = services.OpenSubKey(name);
				if (k == null)
				{
					continue;
				}
				int start = (k.GetValue("Start") is int st) ? st : 3;
				string image = k.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
				string state = (start == 4) ? "disabled" : ((start == 3) ? "manual" : "auto");
				PerfLedger.Entry last = (row == null) ? null : ledger.Get("svc:" + row.Service);
				list.Add(new ScanItem
				{
					Kind = "service",
					Name = row?.Title ?? (hog?.Title + " (service)"),
					Id = name,
					Path = RazerLeftovers.BinaryPath(image),
					Costs = row?.Costs ?? hog?.What ?? "",
					Lose = row?.Lose ?? "It stops running in the background.",
					Risk = row?.Risk ?? Tweaks.Caution,
					KeepOn = row?.KeepOn ?? false,
					State = state,
					CanDisable = row != null && start != 4,
					// Nothing to put back when the start type Windows ships is "disabled" too: offering it
					// would write the value it already has and then report a change that did not happen.
					CanEnable = row != null && start == 4
						&& ServiceCatalog.StartType(row, last?.Before) != "disabled",
					ChangedAt = PerfLedger.ChangedAt(last, changedTo: false, still: start == 4),
					Network = hog.HasValue || online.Contains(name)
				});
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
			}
		}
		// Whether each is running now: a demand-start service that is not running costs nothing at the moment,
		// and a disabled one that is still running goes only at the next restart. Both say so on their row. What runs
		// of a per-user template is its instances, "<name>_<sign-in id>".
		Dictionary<string, List<string>> runsAs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		foreach (ScanItem i in list)
		{
			runsAs[i.Id] = (ServiceCatalog.Find(i.Id)?.PerUser ?? false)
				? names.Where((string n) => n.StartsWith(i.Id + "_", StringComparison.OrdinalIgnoreCase)).ToList()
				: new List<string> { i.Id };
		}
		HashSet<string> running = RazerLeftovers.RunningServices(runsAs.Values.SelectMany((List<string> n) => n));
		foreach (ScanItem i in list)
		{
			bool? now = (running == null) ? null : runsAs[i.Id].Any(running.Contains);
			i.Running = now == true;
			i.Idle = PerfModel.IsIdle(i.State, now, i.KeepOn, ServiceCatalog.Find(i.Id)?.PerUser ?? false, runsAs[i.Id].Count > 0);
		}
		return list;
	}

	// The whole catalog, each entry with the state this PC is in. Reading is registry-only and takes a few
	// milliseconds. Entries that have no registry values of their own (bcdedit, the power plan, netsh, the
	// network walks) are read the way Windows itself reports them where it will (see Probe), and otherwise
	// show what LiteSynapse last set, flagged as such - never a blank.
	private static List<TweakRow> TweakRows()
	{
		List<TweakRow> rows = new List<TweakRow>();
		Tidy();
		PerfLedger ledger = PerfLedger.Load();
		DateTime boot = PerfLedger.BootUtc;
		(Dictionary<string, string> admin, DateTime adminAt) = LoadAdminRead();
		bool x3d = Hardware.DualCcdX3D;
		bool lasso = x3d && Hardware.ProcessLassoRunning();
		Tweaks.Reg[] recording = Tweaks.Find("gamedvrpolicy").Values;
		object allowDvr = ReadValue(recording.Single((Tweaks.Reg r) => r.Name == "AllowGameDVR"));
		object appCapture = ReadValue(recording.Single((Tweaks.Reg r) => r.Name == "AppCaptureEnabled"));
		bool recordingBlocked = RecordingBlocked(allowDvr, appCapture);
		foreach (Tweaks.Tweak t in Tweaks.Catalog)
		{
			if ((t.Id == "vcache" && !x3d) || (t.Id == "gamedvrpolicy" && !recordingBlocked))
			{
				continue;
			}
			string read = Tweaks.StateOf(t, ReadValue);
			if (t.Id == "bgrecording" && recordingBlocked)
			{
				// Background recording is off too when all Game Bar recording is.
				read = "on";
			}
			else if (t.Id == "gamedvrpolicy")
			{
				// Any one of its values blocks recording, whatever the others say.
				read = "off";
			}
			bool running = false;
			bool fromAdmin = false;
			bool waits = false;
			if (read == "unknown")
			{
				(string probed, bool isRunning) = Probe(t, Hardware.DriverParksCores(x3d, lasso));
				// What an administrator read of the stored setting said wins over a probe of the running boot
				// when it is at least as new as the boot, and when there is no probe at all; the two disagreeing
				// then means the stored setting is waiting for a restart.
				if (admin.TryGetValue(t.Id, out string stored) && (probed == null || !isRunning || adminAt > boot))
				{
					waits = isRunning && probed != null && probed != stored;
					read = stored;
					running = false;
					fromAdmin = true;
				}
				else
				{
					read = probed ?? "unknown";
					running = isRunning;
				}
			}
			// The prefetch row's registry value says nothing about memory compression, which it also turns off:
			// when an administrator read says the two disagree, it is only partly applied.
			if (t.Id == "prefetch" && (read == "on" || read == "off") && admin.TryGetValue("prefetch-mm", out string mm) && mm != read)
			{
				read = "part";
			}
			// The same for a timer setting of another tweak tool, which the performance counter does not show.
			bool leftovers = false;
			if (t.Id == "platformclock" && read == "on" && admin.TryGetValue("platformclock-extra", out string extra) && extra == "off")
			{
				read = "part";
				running = false;
				leftovers = true;
			}
			// A report-only row is never set from here, so what an older build once set says nothing about it now.
			PerfLedger.Entry last = t.ReportOnly ? null : ledger.Get(t.Id);
			(string state, bool remembered, bool restart) = PerfLedger.Resolve(read, last, t.NeedsReboot, running, boot);
			restart |= waits && state == read;
			if (fromAdmin && state == read)
			{
				remembered = false;
			}
			TweakRow row = new TweakRow
			{
				Id = t.Id,
				Group = t.Group,
				Title = t.Title,
				Thing = t.Thing,
				PerfOn = t.PerfOn,
				AppliedOn = t.PerfOn,
				OneWay = t.OneWay,
				ReportOnly = t.ReportOnly,
				What = t.What,
				Cost = t.Cost,
				Risk = t.Risk,
				Source = t.Source,
				NeedsReboot = t.NeedsReboot,
				NeedsAdmin = t.NeedsAdmin,
				State = state,
				Remembered = remembered,
				Restart = restart,
				FromAdmin = fromAdmin && state == read ? adminAt : (DateTime?)null,
				ChangedAt = PerfLedger.ChangedAt(last, changedTo: true, still: state == "on")
			};
			if (leftovers)
			{
				row.Note = "Another tweak tool left a timer setting behind (useplatformtick or tscsyncpolicy). Switching this OFF removes it.";
			}
			else if (t.Id == "platformclock" && !restart && !admin.ContainsKey("platformclock-extra"))
			{
				row.Note = "Press CHECK AGAIN to look for leftovers from other tweak tools.";
			}
			else if (t.Id == "bgrecording" && recordingBlocked)
			{
				row.Note = "All Game Bar recording is blocked on this PC. Turn OFF \"" + Tweaks.Find("gamedvrpolicy").Thing + "\" first.";
			}
			ForThisPc(row, x3d, lasso);
			if (t.Id == "vcache" && GameBarInstalled() is bool gameBar)
			{
				row.Note = (row.Note + " Xbox Game Bar, which it uses to recognize games, is " + (gameBar ? "" : "not ") + "installed.").Trim();
			}
			rows.Add(row);
		}
		return rows;
	}

	// All Game Bar recording is off, by policy or in Settings.
	internal static bool RecordingBlocked(object allowGameDvr, object appCapture)
	{
		return (allowGameDvr is int a && a == 0) || (appCapture is int c && c == 0);
	}

	// Where this PC's hardware changes which side helps. Pure, so it is tested. lassoRunning: Process Lasso's
	// engine is running, so it - not AMD's driver - is taken to keep games on the cache chiplet (Hardware).
	internal static void ForThisPc(TweakRow row, bool dualCcdX3D, bool lassoRunning)
	{
		if (!dualCcdX3D)
		{
			return;
		}
		if (lassoRunning)
		{
			if (row.Id == "powerplan")
			{
				row.Either = true;
				row.What += " Fine either way if Process Lasso has a CPU rule for your game. Not sure? Balanced is the safe choice.";
			}
			else if (row.Id == "vcache" && row.State == "off")
			{
				row.Either = true;
				row.Note = "Not installed, turned off or stopped. Process Lasso can do this job if it has a CPU rule for your game.";
			}
			return;
		}
		switch (row.Id)
		{
		case "powerplan":
			// AMD's V-Cache driver parks the chiplet without the cache while a game runs, and it can only do
			// that with core parking on. Ultimate, High performance and most optimizer plans turn it off.
			row.PerfOn = false;
			row.What = "On your CPU (a dual-chiplet Ryzen X3D) AMD's V-Cache driver keeps games on the cache cores by " +
				"parking the other chiplet, which needs core parking on (Windows' Balanced plan). A plan with core parking " +
				"off (Ultimate, High performance, most optimizer plans) lets CS2 spread onto the cores without the cache, " +
				"which costs frames - unless a tool such as Process Lasso pins games to the cache cores, and its engine " +
				"was not running when this was read. So on this PC the helping side is OFF.";
			row.Cost = "";
			break;
		case "gamemode":
			row.What += " On your CPU it is also what tells AMD's V-Cache driver a game is running.";
			break;
		case "bgapps":
			row.Risk = Tweaks.Caution;
			row.Cost += " On your CPU, Xbox Game Bar helps keep games on the fast cores, and this may stop it running in the background.";
			break;
		case "vcache":
			if (row.State == "off")
			{
				row.Note = "Not installed, turned off or stopped. Reinstall the AMD chipset driver from amd.com, then restart.";
			}
			break;
		}
	}

	private const string VCacheService = "amd3dvcacheSvc";

	// AMD's V-Cache service: on while it runs, off when it is missing (exists: false), disabled or stopped. running:
	// null when the service list could not be read, which says nothing about a service that is there.
	internal static string VCacheState(bool exists, HashSet<string> running)
	{
		if (!exists)
		{
			return "off";
		}
		return (running == null) ? null : (running.Contains(VCacheService) ? "on" : "off");
	}

	// Whether this account has Xbox Game Bar; null when Windows' list of its Store apps cannot be read.
	private static bool? GameBarInstalled()
	{
		try
		{
			using RegistryKey k = Registry.CurrentUser.OpenSubKey(
				"Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\AppModel\\Repository\\Packages");
			return k?.GetSubKeyNames().Any((string n) => n.StartsWith("Microsoft.XboxGamingOverlay_", StringComparison.OrdinalIgnoreCase));
		}
		catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
		{
			return null;
		}
	}

	// The adapters the nicpower row covers: real ones, not a VPN's or a virtual machine's. Tweaks.NetHelper changes
	// the same ones.
	internal static bool PhysicalNic(object driverDesc, object id, object characteristics)
	{
		const int ncfPhysical = 4;
		return driverDesc != null && id is string s && s.Length > 0 && characteristics is int c && (c & ncfPhysical) != 0;
	}

	private const string TcpInterfaces = "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces";

	private const string NetClass = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e972-e325-11ce-bfc1-08002be10318}";

	private const string PowerKey = "SYSTEM\\CurrentControlSet\\Control\\Power";

	private const string PowerSchemesKey = "SYSTEM\\CurrentControlSet\\Control\\Power\\User\\PowerSchemes";

	// The HPET's frequency. When useplatformclock forces it as the system clock, QueryPerformanceFrequency
	// reports exactly this; the invariant TSC Windows uses otherwise reports 10 MHz.
	private const long HpetFrequency = 14318180;

	private const long HpetFrequency24 = 24000000;

	private const long TscFrequency = 10000000;

	[DllImport("kernel32.dll")]
	private static extern int GetSystemDEPPolicy();

	[DllImport("kernel32.dll")]
	private static extern bool QueryPerformanceFrequency(out long frequency);

	// Reads a command-only setting the way Windows reports it, without administrator rights. Returns the
	// state (on = the setting is applied), or null when Windows will not say; running is true when the answer
	// describes the running boot rather than the stored configuration (see PerfLedger.Resolve).
	// driverParks: a dual-chiplet X3D whose games are kept on the cache cores by AMD's driver (Hardware).
	private static (string State, bool Running) Probe(Tweaks.Tweak t, bool driverParks)
	{
		try
		{
			switch (t.Id)
			{
			case "powerplan":
			{
				using RegistryKey k = Registry.LocalMachine.OpenSubKey(PowerSchemesKey);
				if (!(k?.GetValue("ActivePowerScheme") is string active))
				{
					return (null, false);
				}
				// What the active plan actually does, so another optimizer's plan (a copy of Ultimate under a
				// GUID of its own) is recognised instead of reading as "not set".
				(int? minState, int? minCores) = string.Equals(active, Tweaks.PlanGuid, StringComparison.OrdinalIgnoreCase)
					? (null, null)
					: ParseProcessorSettings(RunQuiet("powercfg.exe", "/qh SCHEME_CURRENT " + ProcessorGroup, 5000));
				return (PlanState(active, driverParks, minState, minCores), false);
			}
			case "hibernate":
			{
				using RegistryKey k = Registry.LocalMachine.OpenSubKey(PowerKey);
				return (k?.GetValue("HibernateEnabled") is int h) ? ((h == 0) ? "on" : "off", false) : (null, false);
			}
			case "nagle":
				// The helper writes both values on every interface, so "on" is every interface having both.
				return (Count(TcpInterfaces, (RegistryKey k) => true,
					(RegistryKey k) => k.GetValue("TcpAckFrequency") is int a && a == 1 && k.GetValue("TCPNoDelay") is int d && d == 1), false);
			case "nicpower":
				// The helper writes PnPCapabilities = 24 on every physical adapter.
				return (Count(NetClass, (RegistryKey k) => PhysicalNic(k.GetValue("DriverDesc"), k.GetValue("NetCfgInstanceId"),
						k.GetValue("Characteristics")),
					(RegistryKey k) => k.GetValue("PnPCapabilities") is int p && p == 24), false);
			case "vcache":
			{
				using RegistryKey k = Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + VCacheService);
				return (VCacheState(k != null, RazerLeftovers.RunningServices(new[] { VCacheService })), false);
			}
			case "dep":
				// 0 AlwaysOff (applied), 2 OptIn (Windows' default), 1 AlwaysOn / 3 OptOut set by something else.
				return (GetSystemDEPPolicy() switch
				{
					0 => "on",
					2 => "off",
					_ => "other"
				}, true);
			case "platformclock":
				// 10 MHz is the invariant TSC Windows uses by default; the HPET runs at 14.318 MHz on older
				// chipsets and 24 MHz on newer Intel ones. Anything else (the ACPI PM timer, a VM) says nothing.
				if (!QueryPerformanceFrequency(out long f))
				{
					return (null, false);
				}
				return (f == TscFrequency) ? ("on", true) : ((f == HpetFrequency || f == HpetFrequency24) ? ("off", true) : (null, false));
			}
		}
		catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException
			|| ex is EntryPointNotFoundException || ex is DllNotFoundException)
		{
		}
		return (null, false);
	}

	// The last administrator read of the boot settings and TCP auto-tuning (Tweaks.AdminReadScript).
	private static (Dictionary<string, string> States, DateTime At) LoadAdminRead()
	{
		try
		{
			string file = Tweaks.AdminReadFile;
			if (File.Exists(file))
			{
				return (Tweaks.ParseAdminRead(File.ReadAllText(file)), File.GetLastWriteTimeUtc(file));
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			Cfg.Log("system scan: admin read: " + ex.Message);
		}
		return (new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), DateTime.MinValue);
	}

	// Reads the settings only an administrator can see. null when it ran, or what went wrong.
	public static string ReadAsAdmin()
	{
		try
		{
			int code = RazerLeftovers.RunElevated("$failed = 0\n" + Tweaks.AdminReadScript(Tweaks.AdminReadFile) + "exit $failed\n", 60000);
			Cfg.Log($"system scan: read as administrator -> exit code {code}");
			return (code == 0) ? null : ((code == -2) ? "It did not finish in time." : $"It exited with {code}.");
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return "Cancelled: Windows did not get administrator permission, so nothing was read.";
		}
		catch (Exception ex2)
		{
			Cfg.Log("system scan: " + ex2.Message);
			return "Could not read it: " + ex2.Message;
		}
	}

	private const string ProcessorGroup = "54533251-82be-4824-96c1-47b60b740d00";

	private const string MinProcessorState = "893dee8e-2bef-41e0-89c6-b55d0929964c";

	// Core parking: the share of cores that must stay unparked. 100 means parking is off.
	private const string MinUnparkedCores = "0cc5b647-c1df-4637-891a-dec35c318583";

	// The low-latency plan's state from the active scheme and what that scheme sets:
	//   - the plan LiteSynapse 1.2.4 and earlier could create is on;
	//   - on a dual-chiplet X3D whose games AMD's driver keeps on the cache cores (driverParks) the question is
	//     core parking, which that driver needs: a plan with it off (100% unparked - Ultimate, High performance,
	//     most optimizer plans) is on, one with it is off;
	//   - anywhere else a plan that holds the processor at 100% or keeps every core unparked is on - another
	//     optimizer's low-latency plan - and one that does neither is off.
	// When powercfg could not say, the well-known plans are judged by their GUID and anything else is "other".
	internal static string PlanState(string active, bool driverParks, int? minState, int? minCores)
	{
		if (string.Equals(active, Tweaks.PlanGuid, StringComparison.OrdinalIgnoreCase))
		{
			return "on";
		}
		if (driverParks && minCores.HasValue)
		{
			return (minCores.Value >= 100) ? "on" : "off";
		}
		if (!driverParks && (minState.HasValue || minCores.HasValue))
		{
			return (minState == 100 || minCores >= 100) ? "on" : "off";
		}
		if (string.Equals(active, Hardware.UltimatePlan, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(active, Hardware.HighPerformancePlan, StringComparison.OrdinalIgnoreCase))
		{
			return "on";
		}
		if (string.Equals(active, Hardware.BalancedPlan, StringComparison.OrdinalIgnoreCase))
		{
			return "off";
		}
		return "other";
	}

	// "powercfg /qh SCHEME_CURRENT <processor group>" -> the mains (AC) values of the minimum processor state
	// and of core parking. The labels are translated on a non-English Windows, so this goes by the setting
	// GUIDs and the hex values only: in each setting's block the last two are the AC and DC values.
	internal static (int? MinState, int? MinCores) ParseProcessorSettings(string output)
	{
		return (AcValue(output, MinProcessorState), AcValue(output, MinUnparkedCores));
	}

	private static int? AcValue(string output, string setting)
	{
		if (string.IsNullOrEmpty(output))
		{
			return null;
		}
		int at = output.IndexOf(setting, StringComparison.OrdinalIgnoreCase);
		if (at < 0)
		{
			return null;
		}
		int from = at + setting.Length;
		// The block ends where the next setting's GUID starts.
		System.Text.RegularExpressions.Match next = System.Text.RegularExpressions.Regex.Match(output.Substring(from),
			"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
		string block = next.Success ? output.Substring(from, next.Index) : output.Substring(from);
		System.Text.RegularExpressions.MatchCollection hex = System.Text.RegularExpressions.Regex.Matches(block, "0x([0-9a-fA-F]{8})");
		if (hex.Count < 2)
		{
			return null;
		}
		return int.TryParse(hex[hex.Count - 2].Groups[1].Value, System.Globalization.NumberStyles.HexNumber,
			System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : null;
	}

	// A console tool's output, hidden, with a time limit; "" when it could not run.
	private static string RunQuiet(string exe, string args, int waitMs)
	{
		try
		{
			System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
				Path.Combine(Environment.SystemDirectory, exe), args)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			using System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi);
			if (p == null)
			{
				return "";
			}
			System.Threading.Tasks.Task<string> stdout = p.StandardOutput.ReadToEndAsync();
			p.StandardError.ReadToEndAsync();
			if (!p.WaitForExit(waitMs))
			{
				try
				{
					p.Kill();
				}
				catch
				{
				}
				return "";
			}
			return stdout.Wait(1000) ? stdout.Result : "";
		}
		catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException
			|| ex is IOException || ex is PlatformNotSupportedException)
		{
			return "";
		}
	}

	// on when every key the filter picks matches, off when none does, part for a mix, null when no key could
	// be read at all.
	private static string Count(string parent, Func<RegistryKey, bool> pick, Func<RegistryKey, bool> match)
	{
		using RegistryKey root = Registry.LocalMachine.OpenSubKey(parent);
		if (root == null)
		{
			return null;
		}
		int all = 0;
		int hit = 0;
		foreach (string name in root.GetSubKeyNames())
		{
			try
			{
				using RegistryKey k = root.OpenSubKey(name);
				if (k == null || !pick(k))
				{
					continue;
				}
				all++;
				if (match(k))
				{
					hit++;
				}
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
			}
		}
		if (all == 0)
		{
			return null;
		}
		return (hit == all) ? "on" : ((hit == 0) ? "off" : "part");
	}

	// One registry value for Tweaks.StateOf; null when the key or the value is not there, or cannot be read.
	private static object ReadValue(Tweaks.Reg r)
	{
		return TryRead(r).Value;
	}

	private static (bool Read, object Value) TryRead(Tweaks.Reg r)
	{
		try
		{
			RegistryKey root = (r.Hive == "HKCU") ? Registry.CurrentUser : Registry.LocalMachine;
			using RegistryKey k = root.OpenSubKey(r.Key);
			return (true, k?.GetValue(r.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
		}
		catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
		{
			return (false, null);
		}
	}

	// How a service starts now, for PerfLedger.Entry.Before; null when it is off already or cannot be read.
	private static Dictionary<string, string> CaptureService(string name)
	{
		try
		{
			using RegistryKey k = Registry.LocalMachine.OpenSubKey(ServicesKey + "\\" + name);
			if (!(k?.GetValue("Start") is int start) || start == ServiceCatalog.Disabled)
			{
				return null;
			}
			return new Dictionary<string, string>
			{
				["Start"] = start.ToString(System.Globalization.CultureInfo.InvariantCulture),
				["DelayedAutostart"] = (k.GetValue("DelayedAutostart") is int d && d == 1) ? "1" : "0"
			};
		}
		catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
		{
			return null;
		}
	}

	// ---- Turning things on and off --------------------------------------------------------------------

	// One call for everything the Performance page can change: start-up entries, services and Windows
	// settings, each with its own on/off. Only what the user ticked is touched - there is no "apply all".
	//
	// Every choice carries the KIND of thing it is ("start", "svc" or "tweak") as well as its id, and is
	// dispatched on that kind alone. Matching a bare id against all three in turn was a real hole: a start-up
	// entry's id is a Run value name read straight out of the registry, and any program can create
	// HKCU\...\Run\accel or \Run\Spooler without administrator rights. Ticking "Pointer acceleration off"
	// then found the start-up entry first and reported "already like that" without applying the tweak, and
	// ticking a service could disable a start-up program the user never ticked while leaving the service
	// running.
	//
	// Start-up entries go through Task Manager's own switches (StartupApproved). Services and settings go into one
	// elevated script, except the settings that live in this account's registry.
	public static PerfResult Apply(IReadOnlyList<(string Kind, string Id, bool On)> choices)
	{
		if (choices == null || choices.Count == 0)
		{
			return "Nothing was selected.";
		}
		ScanResult before = Check();
		List<string> done = new List<string>();
		List<string> refused = new List<string>();
		List<string> already = new List<string>();
		bool reboot = false;
		Dictionary<string, string> svcNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		Batch batch = new Batch();
		List<(string Service, bool On)> svc = batch.Services;
		List<(string Id, bool On)> tweaks = batch.Tweaks;
		PerfLedger ledger = PerfLedger.Load();

		foreach ((string kind, string id, bool on) in choices)
		{
			switch (kind)
			{
			case "start":
			{
				ScanItem item = before.Items.FirstOrDefault((ScanItem i) =>
					i.Kind == "startup" && string.Equals(i.StartupId, id, StringComparison.OrdinalIgnoreCase));
				if (item == null)
				{
					continue;
				}
				if (on ? !item.CanEnable : !item.CanDisable)
				{
					// Already in the state that was asked for. Saying so beats "nothing was changed",
					// which reads like a failure.
					already.Add(item.Name);
					continue;
				}
				try
				{
					if (on)
					{
						StartupApproved.Enable(Hive(item.Hive), item.List, item.Id);
					}
					else
					{
						StartupApproved.Disable(Hive(item.Hive), item.List, item.Id);
					}
					done.Add(item.Name + (on ? " ON" : " OFF"));
					Cfg.Log($"system scan: start-up \"{item.StartupId}\" turned {(on ? "on" : "off")}");
				}
				catch (Exception ex)
				{
					Cfg.Log("system scan (startup " + item.StartupId + "): " + ex.Message);
					refused.Add(item.Name);
				}
				continue;
			}
			case "svc":
			{
				ScanItem item = before.Items.FirstOrDefault((ScanItem i) =>
					i.Kind == "service" && string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
				if (item == null)
				{
					continue;
				}
				if (on ? item.CanEnable : item.CanDisable)
				{
					// Named as changed only once the elevated run says it was (see below).
					svc.Add((item.Id, on));
					svcNames[item.Id] = item.Name;
					if (!on)
					{
						batch.Was["svc:" + item.Id] = CaptureService(item.Id);
					}
				}
				else
				{
					already.Add(item.Name);
				}
				continue;
			}
			case "tweak":
			{
				Tweaks.Tweak t = Tweaks.Find(id);
				if (t == null)
				{
					continue;
				}
				tweaks.Add((t.Id, on));
				if (on)
				{
					batch.Was[t.Id] = Tweaks.Capture(t, TryRead);
				}
				continue;
			}
			}
		}

		// Values in this account's own registry need no administrator rights - and must not be written by an
		// elevated process either, because on a standard-user account the UAC prompt collects a different
		// account's credentials and HKCU: would then resolve to that administrator's profile. So the split is
		// by hive, not by entry: an entry owning both hives has each half run in the right place.
		// Each half reports which settings it applied in full (see Tweaks.Script), so the tab can show a setting
		// Windows will not describe afterwards as set, and a refused one is named rather than counted.
		HashSet<string> okUser = null;
		HashSet<string> okMachine = null;
		if (Tweaks.HasWork(tweaks, Tweaks.UserScope))
		{
			string result = ResultFile();
			try
			{
				RazerLeftovers.RunPowerShell(Tweaks.Script(tweaks, Tweaks.UserScope, result, before: (string id) => ledger.Get(id)?.Before,
					dropOldVrr: ledger.Get("flip")?.On == true), 60000, out int lcode);
				Cfg.Log($"system scan: settings for this account -> exit code {lcode}");
				okUser = TakeResult(result);
				// Exit 0 is $failed == 0: every step of every setting went through, whatever the file says.
				if (lcode == 0)
				{
					okUser.UnionWith(tweaks.Where(((string Id, bool On) x) => Tweaks.HasWork(new[] { x }, Tweaks.UserScope))
						.Select(((string Id, bool On) x) => x.Id));
				}
				if (okUser.Count == 0)
				{
					Problem(lcode, refused, "the settings for this account");
				}
			}
			catch (Exception ex0)
			{
				Cfg.Log("system scan (this account): " + ex0.Message);
				refused.Add("the settings for this account");
			}
		}
		if (svc.Count > 0 || Tweaks.HasWork(tweaks, Tweaks.MachineScope))
		{
			string result = ResultFile();
			// The elevated run also reads back what only an administrator can see, so a boot setting or the
			// TCP auto-tuning level shows what it is now set to rather than what was asked for.
			// The settings half writes the result file, so it has to be there even when only services were picked.
			string script = WithAdminRead(Combine(
				ServiceCatalog.Script(svc, report: true, before: (string name) => ledger.Get("svc:" + name)?.Before),
				Tweaks.Script(tweaks, Tweaks.MachineScope, result, force: true, before: (string id) => ledger.Get(id)?.Before)));
			try
			{
				int code = RazerLeftovers.RunElevated(script, 180000);
				Cfg.Log($"system scan: {svc.Count} service(s), {tweaks.Count} windows setting(s) -> exit code {code}");
				if (code == -2)
				{
					// Still running: whatever it reports later is picked up by the next scan.
					Late(result, batch);
				}
				okMachine = TakeResult(result);
				if (code == 0)
				{
					okMachine.UnionWith(tweaks.Where(((string Id, bool On) x) => Tweaks.HasWork(new[] { x }, Tweaks.MachineScope))
						.Select(((string Id, bool On) x) => x.Id));
					okMachine.UnionWith(svc.Select(((string Service, bool On) x) => "svc:" + x.Service));
				}
				foreach ((string name, bool on) in svc)
				{
					string shown = svcNames.TryGetValue(name, out string n) ? n : name;
					bool ok = okMachine.Contains("svc:" + name);
					if (ok)
					{
						done.Add(shown + (on ? " ON" : " OFF"));
					}
					else
					{
						refused.Add(shown);
					}
					// A timeout or a script that never ran says nothing about the service itself.
					if (code >= 0 && code != RazerLeftovers.Tampered)
					{
						MarkRefused(name, !ok);
					}
				}
				// Settings and services name themselves; this line is for what they cannot account for (a
				// timeout, a script that never started or was refused as tampered).
				if (code < 0 || code == RazerLeftovers.Tampered)
				{
					Problem(code, refused, "the settings that need administrator rights");
				}
			}
			catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
			{
				Record(batch, okUser, null);
				bool any = done.Count > 0 || (okUser?.Count ?? 0) > 0;
				return new PerfResult("Cancelled: Windows did not get administrator permission, so " +
					(any ? "only the changes that do not need it were made." : "nothing was changed."), Problem: true);
			}
			catch (Exception ex2)
			{
				Cfg.Log("system scan: " + ex2.Message);
				Record(batch, okUser, null);
				return new PerfResult("Could not finish: " + ex2.Message, Problem: true);
			}
		}
		foreach ((string id, bool on) in tweaks)
		{
			Tweaks.Tweak t = Tweaks.Find(id);
			if (Applied(id, on, okUser, okMachine))
			{
				// Named by the thing and the side it is now on: "Pointer acceleration OFF".
				bool thingOn = on ? t.PerfOn : !t.PerfOn;
				done.Add(t.Thing + (thingOn ? " ON" : " OFF"));
				reboot |= t.NeedsReboot;
			}
			else
			{
				refused.Add(t.Thing);
			}
		}
		Record(batch, okUser, okMachine);
		return Report(done, refused, already, reboot);
	}

	// Services Windows refused to change this session (Delivery Optimization is protected even from an
	// administrator), so the Services page can say so on the row instead of offering the same APPLY again.
	private static readonly HashSet<string> refusedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static void MarkRefused(string service, bool refused)
	{
		lock (refusedServices)
		{
			if (refused)
			{
				refusedServices.Add(service);
			}
			else
			{
				refusedServices.Remove(service);
			}
		}
	}

	internal static bool Refused(string service)
	{
		lock (refusedServices)
		{
			return service != null && refusedServices.Contains(service);
		}
	}

	// A setting counts as applied when every half it has work in reported it in full. A half that never ran
	// (cancelled consent) reports nothing, so its settings stay unapplied.
	private static bool Applied(string id, bool on, HashSet<string> okUser, HashSet<string> okMachine)
	{
		(string, bool)[] one = new[] { (id, on) };
		bool user = !Tweaks.HasWork(one, Tweaks.UserScope) || (okUser != null && okUser.Contains(id));
		bool machine = !Tweaks.HasWork(one, Tweaks.MachineScope) || (okMachine != null && okMachine.Contains(id));
		return user && machine;
	}

	// What one APPLY is changing.
	private sealed class Batch
	{
		public readonly List<(string Id, bool On)> Tweaks = new List<(string, bool)>();

		public readonly List<(string Service, bool On)> Services = new List<(string, bool)>();

		// What was there before, by ledger id (PerfLedger.Entry.Before).
		public readonly Dictionary<string, Dictionary<string, string>> Was =
			new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
	}

	// What LiteSynapse set goes into the ledger, so a setting Windows will not describe still shows its state, and
	// what was there before with it, so an undo puts that back.
	// userDone: the account's half is not in question (a late machine result, whose user half was recorded
	// when it ran).
	private static void Record(Batch batch, HashSet<string> okUser, HashSet<string> okMachine, bool userDone = false)
	{
		PerfLedger ledger = PerfLedger.Load();
		DateTime now = DateTime.UtcNow;
		bool any = false;
		// The first record stays until it is undone: a second APPLY would otherwise record our own values.
		void Set(string id, bool on, bool applied)
		{
			ledger.Set(id, on, now, applied ? (ledger.Get(id)?.Before ?? batch.Was.GetValueOrDefault(id)) : null);
			any = true;
		}
		foreach ((string name, bool on) in batch.Services)
		{
			if (okMachine != null && okMachine.Contains("svc:" + name))
			{
				Set("svc:" + name, on, applied: !on);
			}
		}
		foreach ((string id, bool on) in batch.Tweaks)
		{
			bool ok = userDone
				? (Tweaks.HasWork(new[] { (id, on) }, Tweaks.MachineScope) && okMachine != null && okMachine.Contains(id))
				: Applied(id, on, okUser, okMachine);
			if (ok)
			{
				Set(id, on, applied: on);
				if (id == "windowed")
				{
					// Its leftover went with this change (Tweaks.Script, dropOldVrr).
					ledger.Remove("flip");
				}
			}
		}
		if (any)
		{
			ledger.Save();
		}
	}

	// Elevated runs that outlived their wait: (result file, what they were applying).
	private static readonly List<(string File, Batch Batch)> late = new List<(string, Batch)>();

	private static void Late(string file, Batch batch)
	{
		lock (late)
		{
			late.Add((file, batch));
		}
	}

	// Records what a late elevated run reported once its file has appeared, and removes leftovers: result
	// files and oversized-script files older than ten minutes that nothing is waiting for (an app killed with
	// a consent prompt open leaves one).
	private static void Tidy()
	{
		lock (late)
		{
			for (int i = late.Count - 1; i >= 0; i--)
			{
				(string file, Batch batch) = late[i];
				if (File.Exists(file))
				{
					HashSet<string> ok = TakeResult(file);
					Record(batch, null, ok, userDone: true);
					late.RemoveAt(i);
				}
			}
		}
		try
		{
			DateTime cutoff = DateTime.UtcNow.AddMinutes(-10);
			foreach (string pattern in new[] { "perf-result-*.txt", "run-*.ps1" })
			{
				foreach (string f in Directory.GetFiles(Cfg.Dir, pattern))
				{
					bool waited;
					lock (late)
					{
						waited = late.Any(((string File, Batch Batch) x) => string.Equals(x.File, f, StringComparison.OrdinalIgnoreCase));
					}
					if (!waited && File.GetLastWriteTimeUtc(f) < cutoff)
					{
						File.Delete(f);
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private static string ResultFile()
	{
		return Path.Combine(Cfg.Dir, "perf-result-" + Guid.NewGuid().ToString("N") + ".txt");
	}

	// Reads and deletes a script's result file. Missing (the script never got that far) is an empty set.
	private static HashSet<string> TakeResult(string file)
	{
		try
		{
			if (!File.Exists(file))
			{
				return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			}
			HashSet<string> ids = Tweaks.ReadResult(File.ReadAllText(file));
			try
			{
				File.Delete(file);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				// Swept at the next scan; the ids already read still count.
			}
			return ids;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			Cfg.Log("system scan: result file: " + ex.Message);
			return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		}
	}

	// What a script's exit code means. It is the number of steps that failed, but the runner also uses -2 for
	// "it did not finish in time" and -1 for "it never started" - and those used to pass the `code > 0` test
	// and be reported as complete success, with the "Changed:" list having been built before the script ran.
	private static void Problem(int code, List<string> refused, string what)
	{
		if (code == 0)
		{
			return;
		}
		if (code == -2)
		{
			refused.Add(what + " (it did not finish in time and may still be running - check again in a moment)");
			return;
		}
		if (code == RazerLeftovers.Tampered)
		{
			refused.Add(what + " (the script file was changed before it ran, so it was not run)");
			return;
		}
		if (code < 0)
		{
			refused.Add(what + " (it could not be started)");
			return;
		}
		refused.Add($"{code} step(s) Windows would not apply");
	}

	// Two scripts into one, so the whole selection costs a single consent prompt. Each half counts its own
	// failures into $failed and the exit code carries the total.
	internal static string Combine(string first, string second)
	{
		string a = Strip(first);
		string b = Strip(second);
		return "$failed = 0\n" + a + b + "exit $failed\n";
	}

	internal static string WithAdminRead(string script)
	{
		const string tail = "exit $failed\n";
		string body = script ?? "";
		if (body.EndsWith(tail, StringComparison.Ordinal))
		{
			body = body.Substring(0, body.Length - tail.Length);
		}
		return body + Tweaks.AdminReadScript(Tweaks.AdminReadFile) + tail;
	}

	private static string Strip(string script)
	{
		string body = script ?? "";
		const string head = "$failed = 0\n";
		if (body.StartsWith(head, StringComparison.Ordinal))
		{
			body = body.Substring(head.Length);
		}
		const string tail = "exit $failed\n";
		if (body.EndsWith(tail, StringComparison.Ordinal))
		{
			body = body.Substring(0, body.Length - tail.Length);
		}
		return body;
	}

	internal static PerfResult Report(List<string> done, List<string> refused, List<string> already, bool reboot)
	{
		// What did not go through, and the restart, first: they are what the user must not miss.
		List<string> parts = new List<string>();
		if (refused.Count > 0)
		{
			parts.Add("Not changed: " + string.Join(", ", refused) + ".");
		}
		if (reboot)
		{
			parts.Add("Restart the PC for all of it to take effect: " + PerfModel.RestartHow);
		}
		if (done.Count > 0)
		{
			parts.Add("Changed: " + string.Join(", ", done) + ".");
		}
		if (already.Count > 0)
		{
			parts.Add("Already like that: " + string.Join(", ", already) + ".");
		}
		if (parts.Count == 0)
		{
			return "Nothing was changed.";
		}
		return new PerfResult(string.Join(" ", parts), Problem: refused.Count > 0);
	}

	// Windows' own hidden file in every Startup folder, which holds the folder's display name.
	internal static bool NotAProgram(string fileName)
	{
		return string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase);
	}

	// Asks Microsoft Defender to scan one file or folder. LiteSynapse never judges a file itself.
	public static PerfResult DefenderScan(string path)
	{
		string target = (path ?? "").Trim();
		if (target.Length == 0 || !File.Exists(target))
		{
			return new PerfResult("That program's file is not there any more, so there is nothing to scan.", Problem: true);
		}
		try
		{
			// Compared as plain text: in a -like pattern a [ in the name would mean something else. With the backslash, or
			// update.exe would also find gameupdate.exe.
			string script = "$f = " + RazerLeftovers.Ps("\\" + System.IO.Path.GetFileName(target)) + "\n" +
				"try { Start-MpScan -ScanType CustomScan -ScanPath " + RazerLeftovers.Ps(target) + " -ErrorAction Stop } catch { exit 5 }\n" +
				"$t = Get-MpThreatDetection -ErrorAction SilentlyContinue | " +
				"Where-Object { @($_.Resources | Where-Object { \"$_\".IndexOf($f, [StringComparison]::OrdinalIgnoreCase) -ge 0 }).Count -gt 0 }\n" +
				"if ($t) { exit 9 }\n" + "exit 0\n";
			int code = RazerLeftovers.RunElevated(script, 180000);
			Cfg.Log($"defender scan of {target} -> exit code {code}");
			if (code == 9)
			{
				return new PerfResult("Microsoft Defender reported something for this file. Open Windows Security › Protection history to see what it found and what to do.",
					Problem: true);
			}
			if (code == 0)
			{
				return "Microsoft Defender scanned it and found nothing.";
			}
			if (code == -2)
			{
				return new PerfResult("The scan is still running. Look in Windows Security › Protection history in a moment.", Problem: true);
			}
			return new PerfResult($"The scan did not finish (exit code {code}). Run it from Windows Security instead.", Problem: true);
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return new PerfResult("Cancelled: Windows did not get administrator permission, so nothing was scanned.", Problem: true);
		}
		catch (Exception ex2)
		{
			return new PerfResult("Could not start the scan: " + ex2.Message, Problem: true);
		}
	}

	// Which programs hold a network connection right now (names without .exe).
	private static class Net
	{
		[DllImport("iphlpapi.dll", SetLastError = true)]
		private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int af, int cls, int reserved);

		private const int AF_INET = 2;

		private const int TCP_TABLE_OWNER_PID_ALL = 5;

		public static HashSet<string> ProcessesWithConnections()
		{
			HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			int size = 0;
			GetExtendedTcpTable(IntPtr.Zero, ref size, order: false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
			if (size <= 0)
			{
				return names;
			}
			nint buffer = Marshal.AllocHGlobal(size);
			try
			{
				if (GetExtendedTcpTable(buffer, ref size, order: false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0)
				{
					return names;
				}
				int rows = Marshal.ReadInt32(buffer);
				// MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, owning pid.
				const int rowSize = 24;
				Dictionary<int, string> byPid = Processes();
				for (int i = 0; i < rows; i++)
				{
					int pid = Marshal.ReadInt32(buffer, 4 + i * rowSize + 20);
					if (byPid.TryGetValue(pid, out string name))
					{
						names.Add(name);
					}
				}
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
			return names;
		}

		private static Dictionary<int, string> Processes()
		{
			Dictionary<int, string> map = new Dictionary<int, string>();
			foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
			{
				using (p)
				{
					try
					{
						map[p.Id] = p.ProcessName;
					}
					catch
					{
					}
				}
			}
			return map;
		}
	}
}
