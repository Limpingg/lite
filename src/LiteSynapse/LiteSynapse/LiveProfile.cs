using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LiteSynapse;

// Runs a mouse profile from the mouse's own memory ("live" profiles).
//
// Slots 1 and 2 are LiteSynapse's live slots; 3..5 belong to the user. data/onboard.json records what each
// slot holds with a content hash, so a profile that is already on the mouse is only switched to (or nothing is
// sent when the active slot already holds it), and a slot is only written when its content really differs.
// A write never goes to the active slot, so a half-written slot is never in use.
//
// Not thread-safe for device work: the Service calls it from its device worker only (the CLI tests use it
// from one thread). Names() may be called from any thread.
internal class LiveProfile
{
	private readonly string tablePath;

	private readonly object tableLock = new object();

	private OnboardSlots table;

	private DateTime tableStamp;

	private int returnSlot;

	// The live slot (1 or 2) the mouse was switched to by Apply; -1 when the mouse is on the user's own slot.
	private int liveSlot = -1;

	// When each slot was last written or switched to (bigger = more recent), to pick which live slot to overwrite.
	private readonly long[] lastUse = new long[OnboardSlots.SlotCount + 1];

	private long useClock;

	public string Status = "";

	// Called right before the mouse is told to change slots (waits for held buttons, see InputQuiet).
	public Action BeforeSwitch;

	// Wraps the abort question of a slot write, so that the write pauses while the mouse is in use (see InputQuiet).
	public Func<Func<bool>, Func<bool>> PaceWrite;

	public int ReturnSlot => returnSlot;

	public int LiveSlot => liveSlot;

	// The last Apply/Restore changed the active slot (the slot's own lighting and DPI may now be in effect).
	public bool Switched { get; private set; }

	// The last Apply wrote the mouse's memory.
	public bool Wrote { get; private set; }

	// The last Apply stopped part way because its abort callback said so.
	public bool Aborted { get; private set; }

	// What was last sent as lighting, and to which slot; null = unknown.
	private string lastLighting;

	// What each slot's own lighting storage is known to hold (MouseLighting.Describe); null = unknown.
	private readonly string[] slotLighting = new string[OnboardSlots.SlotCount + 1];

	private static string SlotFile => Path.Combine(Cfg.Dir, "return-slot.txt");

	public static string TableFile => Path.Combine(Cfg.Dir, "onboard.json");

	public LiveProfile()
		: this(TableFile)
	{
	}

	public LiveProfile(string tablePath)
	{
		this.tablePath = tablePath;
		returnSlot = LoadReturnSlot();
	}

	public static int LoadReturnSlot()
	{
		try
		{
			if (File.Exists(SlotFile) && int.TryParse(File.ReadAllText(SlotFile).Trim(), out var s) && s > 2 && s <= 5)
			{
				return s;
			}
		}
		catch
		{
		}
		try
		{
			int own = OnboardSlots.Load(TableFile).Slots.FirstOrDefault((int i) => i > 2 && i <= 5);
			if (own > 0)
			{
				return own;
			}
		}
		catch
		{
		}
		return -1;
	}

	private void Remember(int slot)
	{
		if (returnSlot == slot)
		{
			return;
		}
		returnSlot = slot;
		try
		{
			File.WriteAllText(SlotFile, slot.ToString());
		}
		catch
		{
		}
	}

	// ---- Slot table -------------------------------------------------------------------------------------

	// Reloads data/onboard.json when someone else (the classic window, another copy) rewrote it.
	private OnboardSlots Table()
	{
		lock (tableLock)
		{
			DateTime stamp = Stamp();
			if (table == null || stamp != tableStamp)
			{
				table = OnboardSlots.Load(tablePath);
				tableStamp = stamp;
			}
			return table;
		}
	}

	private void SaveTable()
	{
		lock (tableLock)
		{
			try
			{
				table.Save(tablePath);
			}
			catch (Exception ex)
			{
				Cfg.Log("onboard.json: " + ex.Message);
			}
			tableStamp = Stamp();
		}
	}

	private DateTime Stamp()
	{
		try
		{
			return File.Exists(tablePath) ? File.GetLastWriteTimeUtc(tablePath) : DateTime.MinValue;
		}
		catch
		{
			return DateTime.MinValue;
		}
	}

	// Slot number -> profile name last written there, for the UI.
	public Dictionary<string, string> Names()
	{
		lock (tableLock)
		{
			return Table().Names();
		}
	}

	private void Touch(int slot)
	{
		if (slot >= 1 && slot <= OnboardSlots.SlotCount)
		{
			lastUse[slot] = ++useClock;
		}
	}

	// Writes p into slot and records it. The slot is marked unknown first, so a write that fails half way is
	// never mistaken for a good copy.
	public string WriteSlot(RazerDevice dev, int slot, MouseProfile p, Action<string> progress = null, Func<bool> abort = null)
	{
		string hash = OnboardSlots.ContentHash(p);
		lock (tableLock)
		{
			Table().Forget(slot);
			SaveTable();
		}
		slotLighting[slot] = null;
		string err = OnboardMemory.Write(dev, slot, p, progress, (PaceWrite == null) ? abort : PaceWrite(abort));
		if (err != null)
		{
			return err;
		}
		lock (tableLock)
		{
			Table().Set(slot, p.Name, hash);
			SaveTable();
		}
		slotLighting[slot] = StoredLighting(p);
		Touch(slot);
		return null;
	}

	// ---- Live profile -----------------------------------------------------------------------------------

	// Makes the mouse run p from a slot: nothing is sent when the active slot already holds it, a live slot that
	// holds it is switched to, otherwise the least recently used live slot that is not active is written first.
	// force: write regardless of what the records say (see OnboardSlots.PlanApply).
	// abort: asked between the commands of a slot write; true stops it with the active slot untouched (see Aborted).
	public string Apply(RazerDevice dev, MouseProfile p, bool force = false, Func<bool> abort = null)
	{
		Switched = false;
		Wrote = false;
		Aborted = false;
		int active = dev.GetActiveSlot() ?? (-1);
		if (active < 1)
		{
			return "could not read the mouse's active slot";
		}
		if (active > 2)
		{
			Remember(active);
		}
		string hash = OnboardSlots.ContentHash(p);
		SlotPlan plan = Table().PlanApply(active, hash, lastUse, force);
		int slot = plan.Slot;
		if (plan.Action == SlotAction.Write)
		{
			string err = WriteSlot(dev, slot, p, null, (abort == null) ? null : () => Aborted = abort());
			if (err != null)
			{
				return err;
			}
			Wrote = true;
		}
		if (plan.Action != SlotAction.None)
		{
			BeforeSwitch?.Invoke();
			if (abort != null && abort())
			{
				// Another profile was asked for meanwhile: its own request is waiting.
				Aborted = true;
				return "stopped: a game came to the front";
			}
			if (!dev.SetActiveSlot(slot))
			{
				return "could not activate the slot";
			}
			Switched = true;
		}
		Touch(slot);
		liveSlot = OnboardSlots.IsLiveSlot(slot) ? slot : (-1);
		// Written by an earlier run of LiteSynapse: the content hash that matched covers the lighting too. An entry that
		// is known to differ (the lighting was changed since) stays, so ApplyLighting puts it right.
		slotLighting[slot] ??= StoredLighting(p);
		// The slot stores the DPI, and the slot now holds this profile (written, or its content hash matched), so
		// the mouse is already at p.Dpi: no DPI command is sent at a game start. The polling rate is not stored
		// with the slot, so it is still ensured (and skipped by the cache when it is already right).
		dev.SeedDpi(OnboardMemory.ActiveDpi(p));
		dev.SetPolling(p.PollingRate);
		Status = $"\"{p.Name}\" is running on the mouse (slot {slot}, {OnboardMemory.SlotNames[slot]})";
		string how = plan.Action switch
		{
			SlotAction.None => "already active",
			SlotAction.Switch => "switched, no write",
			_ => force ? "written and switched (first write, the records were not trusted)" : "written and switched",
		};
		Cfg.Log($"live slot {slot} <- {p.Name}: {how}");
		return null;
	}

	// Puts p into an idle live slot ahead of time (no switch), so the next game start only switches slots.
	// Returns null when done or when nothing was needed.
	public string Prewrite(RazerDevice dev, MouseProfile p, Func<bool> abort = null)
	{
		int active = dev.GetActiveSlot() ?? (-1);
		if (active < 1)
		{
			return "could not read the mouse's active slot";
		}
		if (active > 2)
		{
			Remember(active);
		}
		SlotPlan plan = Table().PlanPrewrite(active, OnboardSlots.ContentHash(p), lastUse);
		if (plan.Action != SlotAction.Write)
		{
			return null;
		}
		string err = WriteSlot(dev, plan.Slot, p, null, abort);
		Cfg.Log($"pre-wrote \"{p.Name}\" to slot {plan.Slot}: {err ?? "ok"}");
		return err;
	}

	// Marks what a slot holds as unknown: something was written into it outside a full slot write (the DPI
	// slider sends the new DPI to the slot the mouse is on), so its recorded profile no longer describes it and
	// must never be switched to as a match.
	public void ForgetSlot(int slot)
	{
		if (slot < 1 || slot > OnboardSlots.SlotCount)
		{
			return;
		}
		lock (tableLock)
		{
			Table().Forget(slot);
			SaveTable();
		}
	}

	// After a first write that did not trust the records: only the slot just written is known. The other live slot's
	// record is as old as this one's was, and a game start would trust it and run whatever Synapse left there.
	public void ForgetOtherLiveSlots()
	{
		foreach (int slot in OnboardSlots.LiveSlots)
		{
			if (slot != liveSlot)
			{
				ForgetSlot(slot);
			}
		}
	}

	// Forgets which live slot is active and the lighting it shows (after a reconnect); what the slots hold, their
	// lighting included, stays known.
	public void Forget()
	{
		liveSlot = -1;
		lastLighting = null;
	}

	// The slot the mouse is on was written by hand: the lighting last sent is not what it shows now.
	public void ForgetShownLighting()
	{
		lastLighting = null;
	}

	// The lighting a slot holds after p was written into it; null when p has none that could be written.
	private static string StoredLighting(MouseProfile p)
	{
		return (p.Lighting != null && MouseLighting.Validate(p.Lighting) == null) ? MouseLighting.Describe(p.Lighting) : null;
	}

	// Per-profile mouse lighting, written to the slot the mouse is running (its storage byte is the slot number;
	// 0x01 only reaches slot 1). Skipped when it is already showing.
	// live: live profiles are on. force: send even if it was sent last (the user changed it). switched: the mouse just
	// moved to another slot, which shows its own stored lighting; nothing is sent when that is known to be this
	// lighting. gameInFront: the same trust in what the slot stores without a switch (a reconnect during a match).
	public void ApplyLighting(RazerDevice dev, MouseLightingSettings s, bool live, bool force, bool switched = false, bool gameInFront = false)
	{
		byte store = dev.ActiveStorage();
		if (live && !OnboardSlots.IsLiveSlot(store))
		{
			// The mouse is still on one of the user's own slots (it moves to a live slot next): their slot keeps
			// its lighting; the live slot write brings this one.
			lastLighting = null;
			return;
		}
		string want = MouseLighting.Describe(s);
		string key = want + "|" + store;
		if (!force && !switched && key == lastLighting)
		{
			return;
		}
		if (!force && (switched || gameInFront) && slotLighting[store] == want)
		{
			// Without a switch lastLighting stays as it is, so the next sync on the desktop still repairs the lighting.
			if (switched)
			{
				lastLighting = key;
			}
			return;
		}
		string err = MouseLighting.Apply(dev, s, store);
		// Remembered either way. A zone the mouse refuses is refused again next time, and retrying on every
		// game start and desktop restore sent up to twelve commands each time. It is tried again when the
		// lighting or the profile changes, or the device is reset. (There is no 0x01 fallback: 0x01 reaches
		// slot 1 only, so for the slot the mouse is on it changed nothing visible and overwrote slot 1.)
		lastLighting = key;
		slotLighting[store] = want;
		Cfg.Log($"mouse lighting {want} (slot {store}): {err ?? "ok"}");
	}

	// Forgets what every slot holds: something other than LiteSynapse (Razer Synapse) may have written them, so
	// no recorded profile can be trusted to be on the mouse. The next Apply writes the profile again.
	public void ForgetAll()
	{
		lock (tableLock)
		{
			for (int slot = 1; slot <= OnboardSlots.SlotCount; slot++)
			{
				Table().Forget(slot);
			}
			SaveTable();
		}
		liveSlot = -1;
	}

	// Puts the mouse back on the user's own slot (the last slot 3..5 it was on).
	public string Restore(RazerDevice dev)
	{
		Switched = false;
		Wrote = false;
		int active = dev.GetActiveSlot() ?? (-1);
		if (active < 1)
		{
			return "could not read the mouse's active slot";
		}
		liveSlot = -1;
		if (active > 2)
		{
			Remember(active);
			Status = "";
			return null;
		}
		if (returnSlot > 2)
		{
			BeforeSwitch?.Invoke();
			if (!dev.SetActiveSlot(returnSlot))
			{
				if (!dev.SlotRefused)
				{
					// Busy or no answer: the slot is fine, so it stays remembered for the next time.
					return "could not switch back to slot " + returnSlot;
				}
				// The mouse will not switch to this slot - it is not actually set on the device (some models have
				// fewer onboard slots than the five the protocol allows, and a stale record can name one that is not
				// there). Stop treating it as the user's own slot, so the next exit does not try it again; the mouse
				// stays on the live slot it is on, which holds a valid profile. Not an error.
				int bad = returnSlot;
				ForgetReturnSlot(bad);
				Status = "left the mouse on the live slot (its own slot " + bad + " is not set on the mouse)";
				return null;
			}
			Switched = true;
			Touch(returnSlot);
			Status = $"back on slot {returnSlot} ({OnboardMemory.SlotNames[returnSlot]})";
		}
		else
		{
			Status = "";
		}
		return null;
	}

	// Drops the remembered "user's own slot" when the mouse will not switch to it, and forgets it in the slot table,
	// so neither this session nor a later one tries that slot again.
	private void ForgetReturnSlot(int slot)
	{
		returnSlot = -1;
		try
		{
			if (File.Exists(SlotFile))
			{
				File.Delete(SlotFile);
			}
		}
		catch
		{
		}
		lock (tableLock)
		{
			Table().Forget(slot);
			SaveTable();
		}
	}
}
