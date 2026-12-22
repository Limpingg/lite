using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

// What a Performance job says when it ends, and whether something in it did not go through.
public readonly record struct PerfResult(string Text, bool Problem)
{
	public static implicit operator PerfResult(string text) => new PerfResult(text, Problem: false);
}

// What the Performance tab says about one row, worked out from what the scan read. Kept apart from the drawing
// so the rules are tested.
//
// Every row answers two questions the same way, whatever kind of thing it is:
//
//   Is it ON or OFF?            The thing itself: "Pointer acceleration", "Print Spooler", "Steam at sign-in".
//   Is that HELPING or HURTING? Whether the side it is on is the one that is better for games.
//
// Before this the tab mixed the two: a row titled "Pointer acceleration off" showed "ON" when acceleration was
// off, a service showed "AUTOMATIC", and the buttons said "turn ticked on" - so there was no way to tell at a
// glance whether something was costing frames.
internal static class PerfModel
{
	// The side the thing is on is the better one for games.
	public const string Helping = "helping";

	// The side the thing is on costs performance.
	public const string Hurting = "hurting";

	// A security feature on its default side: it costs a little, and it protects you. Not called "hurting",
	// because that would read as "turn this off", which is a trade-off and not a fix.
	public const string SafeDefault = "safe";

	// Turning it to the "helping" side gives something up, and only the user knows whether that is worth it.
	public const string Choice = "choice";

	// Neither side makes a difference on this PC right now: a service that only starts when asked and is not
	// running, or the power plan while Process Lasso keeps games on the cache cores.
	public const string Either = "either";

	// Windows will not say.
	public const string Unknown = "unknown";

	// A tweak's scan state ("on" = the setting is applied) as the state of the thing it switches.
	public static string ThingState(string tweakState, bool perfOn)
	{
		switch (tweakState)
		{
		case "on":
			return perfOn ? "on" : "off";
		case "off":
			return perfOn ? "off" : "on";
		case "part":
		case "other":
			return tweakState;
		default:
			return "unknown";
		}
	}

	// A service's start type as on/off: disabled is off, anything that can start is on.
	public static string ServiceState(string scanState)
	{
		switch (scanState)
		{
		case "disabled":
		case "off":
		case "absent":
		case "removing":
			return "off";
		case "auto":
		case "manual":
		case "running":
		case "stopped":
		case "on":
		case "enabled":
		case "ready":
			return "on";
		default:
			return "unknown";
		}
	}

	// Whether the side the thing is on helps. helpsWhenOn: which side does. Risky rows (security features)
	// left on are a safe default rather than "hurting"; one Windows needs on (Event Log) is hurting when off.
	// neutral: Choice, Either or "" (see NeutralFor); half applied ("part") counts as not helping, because some of the gain is missing.
	public static string Verdict(string thingState, bool helpsWhenOn, string risk, string neutral = "")
	{
		if (thingState != "on" && thingState != "off" && thingState != "part")
		{
			return Unknown;
		}
		bool helping = thingState != "part" && (thingState == "on") == helpsWhenOn;
		if (!helping && risk == Tweaks.Risky && !helpsWhenOn)
		{
			return SafeDefault;
		}
		if (neutral == Either)
		{
			return Either;
		}
		if (helping)
		{
			return Helping;
		}
		return (neutral == Choice) ? Choice : Hurting;
	}

	// The neutral verdict a setting or service row asks for. A row that cannot be switched here is not a choice:
	// on its hurting side it still counts as hurting. Report rows (a running Synapse) and this account's flagged
	// start-up programs use Caution too, but only to color their tag, so they never come through here.
	public static string NeutralFor(bool either, bool can, string risk)
	{
		if (either)
		{
			return Either;
		}
		return (can && risk == Tweaks.Caution) ? Choice : "";
	}

	// A service that costs nothing now: it starts only when asked and is not running. running: null when Windows
	// would not say. A per-user template never runs under its own name, so without an instance of it to look at
	// this makes no claim.
	public static bool IsIdle(string scanState, bool? running, bool keepOn, bool perUser, bool hasInstance)
	{
		return scanState == "manual" && running == false && !keepOn && (!perUser || hasInstance);
	}

	// "12 hurting  ·  7 your choice  ·  5 helping", leaving out what there is none of.
	public static string Counts(int hurting, int choice, int helping)
	{
		List<string> parts = new List<string>();
		if (hurting > 0)
		{
			parts.Add(hurting + " hurting");
		}
		if (choice > 0)
		{
			parts.Add(choice + " your choice");
		}
		if (helping > 0)
		{
			parts.Add(helping + " helping");
		}
		return string.Join("  ·  ", parts);
	}

	// What a pending flip to a side with this verdict does, for "Will turn OFF when you press Apply - ".
	public static string Effect(string verdict)
	{
		return verdict switch
		{
			Helping => "that helps performance.",
			Hurting => "that costs performance.",
			Choice => "your choice - read the row first.",
			Either => "either side is fine.",
			_ => "that puts the safe default back."
		};
	}

	// The same for one row's flip, where the verdict alone would mislead.
	public static string PendingEffect(string id, bool helpsWhenOn, string risk, string neutral, bool on)
	{
		// Event Log, Task Scheduler and the like are not about speed.
		if (risk == Tweaks.Risky && helpsWhenOn)
		{
			return on ? Effect(SafeDefault) : "Windows needs this on - keep it on.";
		}
		string verdict = Verdict(on ? "on" : "off", helpsWhenOn, risk, neutral);
		// Idle costs nothing, but a service that is off can no longer start when something asks for it.
		if (verdict == Either && !on && id.StartsWith("svc:", StringComparison.Ordinal))
		{
			return (risk == Tweaks.Safe)
				? "no speed gain right now."
				: "no speed gain right now, and it turns a feature off - read the row first.";
		}
		return Effect(verdict);
	}

	// Whether a flip turns off a security feature or a part of Windows it needs. Every risky thing protects when ON.
	public static bool GivesUpSafety(string risk, bool? want)
	{
		return risk == Tweaks.Risky && want == false;
	}

	// true for on, false for off, null when it is neither.
	public static bool? AsBool(string thingState)
	{
		return thingState switch
		{
			"on" => true,
			"off" => false,
			_ => null
		};
	}

	public static string StateLabel(string thingState)
	{
		return thingState switch
		{
			"on" => "ON",
			"off" => "OFF",
			"part" => "PARTLY ON",
			"other" => "CUSTOM",
			_ => "?"
		};
	}

	public static string VerdictLabel(string verdict)
	{
		return verdict switch
		{
			Helping => "HELPING",
			Hurting => "HURTING",
			SafeDefault => "SAFE DEFAULT",
			Choice => "YOUR CHOICE",
			Either => "EITHER IS FINE",
			_ => "CAN'T TELL"
		};
	}

	// For a tweak: what to ask Apply for so the thing ends up on the wanted side.
	public static bool TweakOn(bool wantThingOn, bool perfOn)
	{
		return wantThingOn == perfOn;
	}

	// The next position of a row's switch when it is clicked. current: what the PC is set to (null when it
	// cannot be read); want: the pending change (null when none). Returns the new pending change.
	//
	// A known row flips between "change it" and "leave it". An unknown one goes to the helping side first,
	// then the other side, then back to "leave it". oneWay: the other side cannot be set from here.
	public static bool? NextWant(bool? current, bool? want, bool helpsWhenOn, bool oneWay = false)
	{
		if (current.HasValue)
		{
			return want.HasValue ? null : !current.Value;
		}
		if (!want.HasValue)
		{
			return helpsWhenOn;
		}
		return (want.Value == helpsWhenOn && !oneWay) ? !helpsWhenOn : null;
	}

	// Is this a change at all? Wanting the side it is already on is not.
	public static bool IsChange(bool? current, bool? want)
	{
		return want.HasValue && (!current.HasValue || current.Value != want.Value);
	}

	// Start-up programs that help a gaming PC rather than cost it: a process-priority tool is the reason
	// someone's games run well, LiteSynapse itself does the profile switching, and the tools that drive gaming
	// hardware (MSI Afterburner / RivaTuner for the GPU's fan curve and frame cap, GoXLR for the mixer) have to be
	// running for that hardware to work as set up. Shown as helping when on, and "fix all" turns them back on
	// rather than off.
	public static bool HelpsAtSignIn(string name, string path)
	{
		string text = (name ?? "") + "|" + (path ?? "");
		foreach (string word in new[]
		{
			"ProcessLasso", "Process Lasso", "ProcessGovernor", "Bitsum", "LiteSynapse",
			"MSIAfterburner", "MSI Afterburner", "RTSS", "RivaTuner", "GoXLR"
		})
		{
			if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	// Keeps files in sync or backed up: turned off, that stops without a word.
	public static bool SyncsFiles(string name, string path)
	{
		string text = (name ?? "") + "|" + (path ?? "");
		return new[] { "OneDrive", "GoogleDrive", "Google Drive", "Dropbox", "iCloud" }
			.Any((string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase));
	}

	// How careful to be with a start-up entry's switch. choice: only the user can say. That is file sync, and what starts
	// for every account, a list that often holds driver helpers (audio, touchpad). FIX ALL leaves those alone.
	public static string StartupRisk(bool security, bool helps, bool flagged, bool choice)
	{
		if (security)
		{
			return Tweaks.Risky;
		}
		return (flagged || (choice && !helps)) ? Tweaks.Caution : Tweaks.Safe;
	}

	// What to say about a restart. With Fast Startup, Shut down saves Windows' kernel and drivers to disk instead of
	// closing them; only Restart starts them fresh.
	public const string RestartHow = "Start, Power, Restart. Shut down may not be enough.";

	// Start-up entries that are Windows' own security: turning one off is a trade-off, not a fix.
	public static bool IsSecurity(string name, string path)
	{
		string text = (name ?? "") + "|" + (path ?? "");
		return text.IndexOf("SecurityHealth", StringComparison.OrdinalIgnoreCase) >= 0
			|| text.IndexOf("Windows Defender", StringComparison.OrdinalIgnoreCase) >= 0
			|| text.IndexOf("MSASCui", StringComparison.OrdinalIgnoreCase) >= 0;
	}
}
