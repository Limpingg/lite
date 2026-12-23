using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace LiteSynapse;

// One-time fixes for data imported by earlier versions. ProfileStore.MigrationVersion records what has run.
// Version 1 only adds: a value is only filled in where the field is empty. Version 2 changes a DPI the user asked to
// have changed. Version 3 takes the BlackWidow keyboard out of the data: a side button that sent an arrow key to run
// a macro runs that macro itself, and the keyboard profiles and everything that names one are dropped.
internal static class DataMigrations
{
	public const int CurrentVersion = 3;

	internal sealed class Result
	{
		public int Lighting;

		public int Buttons;

		public int Exes;

		public int Dpi;

		// Version 3: side buttons that sent an arrow key and now run the macro that key ran.
		public int MacroButtons;

		// Keyboard profiles taken out of profiles.json.
		public int KeyboardProfiles;

		// Fields naming a keyboard profile taken out of games.json and settings.json.
		public int KeyboardFields;

		// settings.json had such a field: it has to be saved too.
		public bool SettingsChanged;

		// What version 3 did, button by button, for the log.
		public readonly List<string> Notes = new List<string>();

		public bool VersionChanged;

		public bool Changed => VersionChanged || Lighting + Buttons + Exes + Dpi + MacroButtons + KeyboardProfiles + KeyboardFields > 0;

		public override string ToString()
		{
			return $"lighting on {Lighting} profiles, {Buttons} buttons, {Exes} game exes, 800 DPI on {Dpi} profiles, " +
				$"{MacroButtons} arrow-key buttons now run their macro, {KeyboardProfiles} keyboard profiles removed";
		}
	}

	// Version 1: the Synapse settings the first importer dropped (key: profiles, migration.json) and exe names
	// for game rules (key: gms3, link-suggestions.json; high/medium confidence only).

	// Static colours per mouse profile; every other profile listed in SpectrumProfiles used spectrum cycling.
	private static readonly Dictionary<string, string> StaticColors = new Dictionary<string, string>
	{
		["APEXLEGENDS"] = "#00FF00",
		["CS2"] = "#00FF00",
		["DEADLOCK"] = "#00FF00",
		["paintgame"] = "#00FF00",
		["PEAK"] = "#00FF00",
		["raft"] = "#00FF00",
		["roblox"] = "#00FF00",
		["REPO"] = "#00FF00",
		["Schedule1"] = "#00FF00",
		["SPECTRE"] = "#00FF00",
		["crabgame"] = "#008000",
		["rogue"] = "#008000",
		["splitgate"] = "#008000",
		["SeaOfthieves"] = "#008000",
		["embr"] = "#008080",
		["Harrypotter"] = "#008080",
		["Valorant"] = "#008080",
		["BF"] = "#404040",
		["Call of Duty"] = "#404040",
		["zomb"] = "#404040",
		["lethalcompany"] = "#FFFFFF",
		["Marathon"] = "#FFFFFF",
		["Tarky"] = "#FFFFFF",
		["Amongus"] = "#C06000",
		["Arc Raiders"] = "#808000",
		["fortnite"] = "#8080FF",
		["lastofus"] = "#FF8000",
		["PUBG"] = "#804000",
		["rust"] = "#FFC0C0",
		["SIEGE"] = "#C000C0"
	};

	private static readonly string[] SpectrumProfiles = new string[19]
	{
		"cyberpunk", "deadrising", "dealer", "Deceit", "Fallout76", "gta", "h1z1", "Halo", "LeagueOfLegends", "metro",
		"minecraft", "MarvelRivals", "new world", "overcooked", "Overwatch", "phas", "Valorant (1)", "Valorant (2)", "WorldofWarcraft"
	};

	// Side buttons Synapse had switched off (empty keyboard function) or set to middle click.
	private static readonly (string Profile, string Button, string Key)[] ButtonFixes = new (string, string, string)[8]
	{
		("APEXLEGENDS", "Side3", KeyTarget.Disabled),
		("APEXLEGENDS", "Side4", KeyTarget.Disabled),
		("deadrising", "Side1", KeyTarget.Disabled),
		("Fallout76", "Side2", KeyTarget.Disabled),
		("Halo", "Side2", KeyTarget.Disabled),
		("phas", "Side2", KeyTarget.Disabled),
		("phas", "Side3", KeyTarget.Disabled),
		("Tarky", "Side4", KeyTarget.MouseMiddle)
	};

	// Exes added to existing game rules. Deliberately absent: SPECTRE, dealer, paintgame, Marathon (no reliable exe)
	// and DEADLOCK.exe (project8.exe owns the game window).
	internal static readonly (string Profile, string[] Exes)[] GameExes = new (string, string[])[8]
	{
		("embr", new string[1] { "FireProject.exe" }),
		("zomb", new string[2] { "ProjectZomboid64.exe", "ProjectZomboid32.exe" }),
		("deadrising", new string[6] { "DRDR.exe", "DeadRising.exe", "deadrising2.exe", "deadrising2otr.exe", "deadrising3.exe", "deadrising4.exe" }),
		("Call of Duty", new string[4] { "cod22-cod.exe", "cod23-cod.exe", "sp22-cod.exe", "sp23-cod.exe" }),
		("lastofus", new string[2] { "tlou-i-l.exe", "tlou-ii-l.exe" }),
		("Halo", new string[1] { "MCCWinStore-Win64-Shipping.exe" }),
		("splitgate", new string[2] { "PortalWars-Win64-Shipping.exe", "PortalWars.exe" }),
		("WorldofWarcraft", new string[2] { "Wow.exe", "WowClassic.exe" })
	};

	// Runs the migrations this data has not had yet. True when store or games changed (save both then).
	public static bool Apply(ProfileStore store, List<GameRule> games)
	{
		return Apply(store, games, null, out _);
	}

	// settings: data/settings.json as loaded (old versions kept the starting keyboard profile there).
	// settingsChanged: it has to be saved too.
	public static bool Apply(ProfileStore store, List<GameRule> games, AppSettings settings, out bool settingsChanged)
	{
		Result r = Run(store, games, settings);
		settingsChanged = r.SettingsChanged;
		if (r.Changed)
		{
			Cfg.Log($"data migration {CurrentVersion}: {r}");
			foreach (string note in r.Notes)
			{
				Cfg.Log("data migration: " + note);
			}
		}
		return r.Changed;
	}

	internal static Result Run(ProfileStore store, List<GameRule> games, AppSettings settings = null)
	{
		Result r = new Result();
		if (store == null)
		{
			return r;
		}
		if (store.MigrationVersion < CurrentVersion)
		{
			if (store.MigrationVersion < 1)
			{
				AddLighting(store, r);
				AddButtons(store, r);
				AddGameExes(games, r);
			}
			if (store.MigrationVersion < 2)
			{
				SetDpi800(store, r);
			}
			store.MigrationVersion = CurrentVersion;
			r.VersionChanged = true;
		}
		// Version 3 goes by what the files hold, not by the number: a profiles.json with keyboard profiles in it (an
		// old one, or one an older version wrote again later) has its arrow-key buttons converted before those
		// profiles are dropped, and a games.json or settings.json of an old version put back by hand is cleaned too.
		// Data without keyboard profiles is left alone, so a second run changes nothing.
		ArrowButtonsToMacros(store, games, ReadKeyboards(store, settings), r);
		DropKeyboardData(store, games, settings, r);
		return r;
	}

	internal static MouseLightingSettings LightingFor(string profile)
	{
		if (profile == null)
		{
			return null;
		}
		if (StaticColors.TryGetValue(profile, out var color))
		{
			return new MouseLightingSettings { Effect = "static", Color = color, Brightness = 100 };
		}
		if (Array.IndexOf(SpectrumProfiles, profile) >= 0)
		{
			return new MouseLightingSettings { Effect = "spectrum", Brightness = 100 };
		}
		return null;
	}

	// Version 2: these profiles came from Synapse at 400 DPI and all others at 800, so the pointer changed speed with
	// the game. The user asked for 800 everywhere. One that is not at 400 any more was changed by hand and stays.
	private static readonly string[] Dpi400Profiles = new string[14]
	{
		"cyberpunk", "deadrising", "dealer", "Deceit", "DEADLOCK", "fortnite", "Fallout76", "Halo", "metro", "MarvelRivals",
		"phas", "rogue", "splitgate", "SPECTRE"
	};

	private static void SetDpi800(ProfileStore store, Result r)
	{
		foreach (MouseProfile p in store.Mouse ?? new List<MouseProfile>())
		{
			if (p == null || p.Dpi != 400 || Array.IndexOf(Dpi400Profiles, p.Name) < 0)
			{
				continue;
			}
			// The 800 stage becomes the active one; 400 stays in the list for the mouse's DPI buttons.
			List<int> stages = p.DpiStages ??= new List<int>();
			int at = stages.IndexOf(800);
			if (at < 0 && stages.Count > 0)
			{
				at = Math.Clamp(p.DpiActive, 1, stages.Count) - 1;
				stages[at] = 800;
			}
			p.DpiActive = Math.Max(at, 0) + 1;
			p.Dpi = 800;
			r.Dpi++;
		}
	}

	private static void AddLighting(ProfileStore store, Result r)
	{
		foreach (MouseProfile p in store.Mouse ?? new List<MouseProfile>())
		{
			if (p == null || p.Lighting != null)
			{
				continue;
			}
			MouseLightingSettings s = LightingFor(p.Name);
			if (s != null)
			{
				p.Lighting = s;
				r.Lighting++;
			}
		}
	}

	private static void AddButtons(ProfileStore store, Result r)
	{
		foreach (var (profile, button, key) in ButtonFixes)
		{
			MouseProfile p = store.Mouse?.FirstOrDefault((MouseProfile x) => x?.Name == profile);
			if (p == null)
			{
				continue;
			}
			p.Buttons ??= new Dictionary<string, KeyTarget>();
			if (!p.Buttons.ContainsKey(button))
			{
				p.Buttons[button] = new KeyTarget { Key = key };
				r.Buttons++;
			}
		}
	}

	private static void AddGameExes(List<GameRule> games, Result r)
	{
		if (games == null)
		{
			return;
		}
		foreach (var (profile, exes) in GameExes)
		{
			GameRule rule = games.FirstOrDefault((GameRule g) => g?.Profile == profile);
			if (rule == null)
			{
				continue;
			}
			rule.Exes ??= new List<string>();
			foreach (string exe in exes)
			{
				// Never add an exe another rule already claims: the first matching rule would change.
				if (!games.Any((GameRule g) => g?.Exes != null && g.Exes.Contains(exe, StringComparer.OrdinalIgnoreCase)))
				{
					rule.Exes.Add(exe);
					r.Exes++;
				}
			}
		}
	}

	// ---- Version 3: no keyboard any more ---------------------------------------------------------------------
	//
	// Up to 1.2.34 a keyboard profile could run a macro on an arrow key, and a Naga side button that sends that arrow
	// key ran the macro with it. Now the side button runs the macro itself (KeyTarget.MacroPrefix), where that is
	// what it did:
	//  - a mouse profile of an anti-cheat game (AntiCheat.ProtectsProfile, what the window warns with) is left alone:
	//    macros never ran there, and the arrow key is what its game gets;
	//  - otherwise the keyboard profile that went with the mouse profile is the one its game rules name (KeyboardFor),
	//    else the starting keyboard profile;
	//  - a side button that sends a plain arrow key on which that keyboard profile ran an existing macro becomes
	//    "MACRO:<name>". Every other button stays as it is.
	// The keyboard profiles and the fields that name one are then dropped (DropKeyboardData).

	// Virtual-key codes 37..40.
	private static readonly string[] ArrowKeys = new string[4] { "KEY_LEFT_ARROW", "KEY_UP_ARROW", "KEY_RIGHT_ARROW", "KEY_DOWN_ARROW" };

	// What an old file said about keyboards. The classes no longer have these fields, so they are read from ExtraData;
	// anything an old version would not have written is ignored, never an error.
	private sealed class OldKeyboards
	{
		// Keyboard profile -> the macro on each arrow key (KEY_UP_ARROW -> macro name).
		public readonly Dictionary<string, Dictionary<string, string>> MacroKeys = new Dictionary<string, Dictionary<string, string>>();

		// The starting keyboard profile.
		public string Default = "";

		// The keyboard profile of games whose rule named none.
		public string GameDefault = "";

		public bool Exists(string name)
		{
			return !string.IsNullOrEmpty(name) && MacroKeys.ContainsKey(name);
		}
	}

	private static OldKeyboards ReadKeyboards(ProfileStore store, AppSettings settings)
	{
		OldKeyboards old = new OldKeyboards();
		if (Extra(store.ExtraData, "Keyboard") is JsonElement list && list.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement kb in list.EnumerateArray())
			{
				string name = Text(Field(kb, "Name"));
				// The first of two with the same name, as the app looked them up.
				if (string.IsNullOrEmpty(name) || old.MacroKeys.ContainsKey(name))
				{
					continue;
				}
				Dictionary<string, string> keys = new Dictionary<string, string>();
				if (Field(kb, "MacroKeys") is JsonElement bound && bound.ValueKind == JsonValueKind.Object)
				{
					foreach (JsonProperty key in bound.EnumerateObject())
					{
						if (key.Value.ValueKind == JsonValueKind.String)
						{
							keys[key.Name] = key.Value.GetString();
						}
					}
				}
				old.MacroKeys[name] = keys;
			}
		}
		// A settings file without the field meant "gamer - S3", the default every old version had.
		JsonElement? starting = Extra(settings?.ExtraData, "DefaultKeyboard");
		old.Default = (starting?.ValueKind == JsonValueKind.Null) ? "" : (Text(starting) ?? "gamer - S3");
		old.GameDefault = Text(Extra(settings?.ExtraData, "GameKeyboardDefault")) ?? "";
		return old;
	}

	// The keyboard profile that went with a mouse profile: the one its game rules name (their own, else the one for
	// games without their own), else the starting keyboard profile. Also the starting one when two rules name
	// different ones. May name a profile that does not exist.
	private static string KeyboardFor(string mouseProfile, List<GameRule> games, OldKeyboards old)
	{
		string named = null;
		foreach (GameRule g in games)
		{
			if (g == null || g.Profile != mouseProfile)
			{
				continue;
			}
			string own = Text(Extra(g.ExtraData, "KeyboardProfile"));
			string kb = old.Exists(own) ? own : (old.Exists(old.GameDefault) ? old.GameDefault : null);
			if (kb == null)
			{
				continue;
			}
			if (named != null && named != kb)
			{
				return old.Default;
			}
			named = kb;
		}
		return named ?? old.Default;
	}

	private static void ArrowButtonsToMacros(ProfileStore store, List<GameRule> games, OldKeyboards old, Result r)
	{
		if (old.MacroKeys.Count == 0)
		{
			return;
		}
		List<GameRule> rules = games ?? new List<GameRule>();
		foreach (MouseProfile p in store.Mouse ?? new List<MouseProfile>())
		{
			if (p?.Buttons == null)
			{
				continue;
			}
			bool looked = false;
			bool antiCheat = false;
			Dictionary<string, string> keys = null;
			foreach (string id in p.Buttons.Keys.ToList())
			{
				KeyTarget t = p.Buttons[id];
				int vk = Keys2.Vk(t?.Key);
				// Only the 12 side buttons can run a macro, and a macro button holds no Ctrl, Shift or Alt.
				if (vk < 37 || vk > 40 || KeyTarget.MacroTrigger(id) == null || (t.Mods != null && t.Mods.Count > 0))
				{
					continue;
				}
				if (!looked)
				{
					looked = true;
					antiCheat = AntiCheat.ProtectsProfile(p.Name, rules);
					string kb = KeyboardFor(p.Name, rules, old);
					keys = old.Exists(kb) ? old.MacroKeys[kb] : null;
				}
				string arrow = ArrowKeys[vk - 37];
				if (keys == null || !keys.TryGetValue(arrow, out string macro) || !Runs(store, macro))
				{
					continue;
				}
				string what = "\"" + p.Name + "\" side button " + id.Substring(4) + " (" + MacroEdit.Pretty(arrow) + ")";
				if (antiCheat)
				{
					r.Notes.Add(what + " stays as it is: macros are off in anti-cheat games");
					continue;
				}
				p.Buttons[id] = new KeyTarget { Key = KeyTarget.MacroPrefix + macro };
				r.MacroButtons++;
				r.Notes.Add(what + " now runs the macro \"" + macro + "\"");
			}
		}
	}

	// The macro the hook would have armed for that name: the first one with steps to send (InputEngine.SetProfile).
	private static bool Runs(ProfileStore store, string macro)
	{
		if (string.IsNullOrEmpty(macro))
		{
			return false;
		}
		Macro m = (store.Macros ?? new List<Macro>()).FirstOrDefault((Macro x) => x?.Name == macro && x.Steps != null);
		return m != null && m.Steps.Count > 0;
	}

	private static void DropKeyboardData(ProfileStore store, List<GameRule> games, AppSettings settings, Result r)
	{
		JsonElement? profiles = Extra(store.ExtraData, "Keyboard");
		if (Remove(store.ExtraData, "Keyboard"))
		{
			r.KeyboardProfiles += (profiles?.ValueKind == JsonValueKind.Array) ? profiles.Value.GetArrayLength() : 0;
			r.KeyboardFields++;
			store.ExtraData = (store.ExtraData.Count > 0) ? store.ExtraData : null;
		}
		foreach (GameRule g in games ?? new List<GameRule>())
		{
			if (g != null && Remove(g.ExtraData, "KeyboardProfile"))
			{
				r.KeyboardFields++;
				g.ExtraData = (g.ExtraData.Count > 0) ? g.ExtraData : null;
			}
		}
		if (settings != null && (Remove(settings.ExtraData, "DefaultKeyboard") | Remove(settings.ExtraData, "GameKeyboardDefault")))
		{
			r.KeyboardFields++;
			r.SettingsChanged = true;
			settings.ExtraData = (settings.ExtraData.Count > 0) ? settings.ExtraData : null;
		}
	}

	// A field the class does not have, by its name in any letter case (as the files were read).
	private static JsonElement? Extra(Dictionary<string, JsonElement> extra, string name)
	{
		if (extra != null)
		{
			foreach (KeyValuePair<string, JsonElement> kv in extra)
			{
				if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
				{
					return kv.Value;
				}
			}
		}
		return null;
	}

	private static bool Remove(Dictionary<string, JsonElement> extra, string name)
	{
		bool removed = false;
		foreach (string key in extra?.Keys.ToList() ?? new List<string>())
		{
			if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
			{
				removed |= extra.Remove(key);
			}
		}
		return removed;
	}

	private static JsonElement? Field(JsonElement obj, string name)
	{
		if (obj.ValueKind == JsonValueKind.Object)
		{
			foreach (JsonProperty p in obj.EnumerateObject())
			{
				if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
				{
					return p.Value;
				}
			}
		}
		return null;
	}

	// The text of a field, or null when it is not there or not text.
	private static string Text(JsonElement? e)
	{
		return (e?.ValueKind == JsonValueKind.String) ? e.Value.GetString() : null;
	}
}
