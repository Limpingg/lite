using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace LiteSynapse.Tests;

// Runs against copies of the user's real profiles.json, games.json and settings.json as version 1.2.34 wrote them
// (tests/LiteSynapse.Tests/OldData; the originals are never touched).
public class DataMigrationsTests : IDisposable
{
	private readonly ProfileStore store;

	private readonly List<GameRule> games;

	private readonly string dir;

	public DataMigrationsTests()
	{
		(store, games, dir) = TestData.LoadRealCopy();
	}

	public void Dispose()
	{
		Directory.Delete(dir, recursive: true);
	}

	private MouseProfile Mouse(string name)
	{
		return store.Mouse.Single((MouseProfile p) => p.Name == name);
	}

	private GameRule Rule(string profile)
	{
		return games.Single((GameRule g) => g.Profile == profile);
	}

	// settings.json of the same data set.
	private AppSettings Settings()
	{
		return Cfg.Load<AppSettings>(Path.Combine(dir, "settings.json"));
	}

	[Fact]
	public void Every_profile_runs_at_800_dpi()
	{
		// As on a PC that already had version 1.
		store.MigrationVersion = 1;
		DataMigrations.Result r = DataMigrations.Run(store, games);
		Assert.Equal(14, r.Dpi);
		Assert.Equal(0, r.Lighting + r.Buttons + r.Exes);
		Assert.All(store.Mouse, (MouseProfile p) =>
		{
			Assert.Equal(800, p.Dpi);
			// What the mouse itself is told.
			Assert.Equal(800, OnboardMemory.ActiveDpi(p));
		});
		Assert.Equal(new[] { 400, 800 }, Mouse("DEADLOCK").DpiStages);
	}

	[Fact]
	public void A_dpi_set_by_hand_stays_and_400_can_be_picked_again()
	{
		store.MigrationVersion = 1;
		ProfileOps.SetDpiStages(Mouse("Halo"), new List<int> { 1200 }, 1);
		ProfileOps.SetDpiStages(Mouse("metro"), new List<int> { 400 }, 1);
		DataMigrations.Run(store, games);
		Assert.Equal(1200, OnboardMemory.ActiveDpi(Mouse("Halo")));
		Assert.Equal(800, OnboardMemory.ActiveDpi(Mouse("metro")));

		ProfileOps.SetDpiStages(Mouse("phas"), new List<int> { 400, 800 }, 1);
		Assert.False(DataMigrations.Run(store, games).Changed);
		Assert.Equal(400, Mouse("phas").Dpi);
	}

	[Fact]
	public void Real_data_gets_the_expected_additions()
	{
		Assert.Equal(0, store.MigrationVersion);
		DataMigrations.Result r = DataMigrations.Run(store, games);
		Assert.True(r.Changed);
		Assert.Equal(47, r.Lighting);
		Assert.Equal(8, r.Buttons);
		Assert.Equal(18, r.Exes);
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
		Assert.All(store.Mouse, (MouseProfile p) => Assert.NotNull(p.Lighting));
		Assert.All(store.Mouse, (MouseProfile p) => Assert.Equal(100, p.Lighting.Brightness));
		Assert.Equal(30, store.Mouse.Count((MouseProfile p) => p.Lighting.Effect == "static"));
		Assert.Equal(17, store.Mouse.Count((MouseProfile p) => p.Lighting.Effect == "spectrum"));
		Assert.Equal("#00FF00", Mouse("CS2").Lighting.Color);
		Assert.Equal("#C000C0", Mouse("SIEGE").Lighting.Color);
		Assert.Equal("#FFC0C0", Mouse("rust").Lighting.Color);
		Assert.Equal("spectrum", Mouse("cyberpunk").Lighting.Effect);
		Assert.Equal("DISABLED", Mouse("APEXLEGENDS").Buttons["Side3"].Key);
		Assert.Equal("DISABLED", Mouse("APEXLEGENDS").Buttons["Side4"].Key);
		Assert.Equal("DISABLED", Mouse("deadrising").Buttons["Side1"].Key);
		Assert.Equal("DISABLED", Mouse("Fallout76").Buttons["Side2"].Key);
		Assert.Equal("DISABLED", Mouse("Halo").Buttons["Side2"].Key);
		Assert.Equal("DISABLED", Mouse("phas").Buttons["Side2"].Key);
		Assert.Equal("DISABLED", Mouse("phas").Buttons["Side3"].Key);
		Assert.Equal("MOUSE_MIDDLE", Mouse("Tarky").Buttons["Side4"].Key);
		Assert.Equal(new[] { "Embr.exe", "FireProject.exe" }, Rule("embr").Exes);
		Assert.Equal(new[] { "ProjectZomboid64.exe", "ProjectZomboid32.exe" }, Rule("zomb").Exes);
		Assert.Equal(6, Rule("deadrising").Exes.Count);
		Assert.Equal(new[] { "cod.exe", "BlackOps6.exe", "BlackOpsColdWar.exe", "ModernWarfare.exe", "cod22-cod.exe", "cod23-cod.exe", "sp22-cod.exe", "sp23-cod.exe" }, Rule("Call of Duty").Exes);
		Assert.Equal(new[] { "tlou-i.exe", "tlou-ii.exe", "tlou-i-l.exe", "tlou-ii-l.exe" }, Rule("lastofus").Exes);
		Assert.Equal(new[] { "haloinfinite.exe", "MCC-Win64-Shipping.exe", "MCCWinStore-Win64-Shipping.exe" }, Rule("Halo").Exes);
		Assert.Equal(new[] { "PortalWars-Win64-Shipping.exe", "PortalWars.exe" }, Rule("splitgate").Exes);
		Assert.Equal(new[] { "Wow.exe", "WowClassic.exe" }, Rule("WorldofWarcraft").Exes);
	}

	// ---- Version 3: the keyboard is out of the data ----

	// The user's data as 1.2.34 left it: side button 4 of "dealer" and of "gta" sends the up arrow, and the keyboard
	// profile "gamer - S3" ran the macro "W Jumpthrow" on that key. 1 is the version the user's own PC has.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	public void The_arrow_button_that_ran_a_macro_now_runs_it_itself(int version)
	{
		store.MigrationVersion = version;
		AppSettings settings = Settings();
		Assert.Equal("KEY_UP_ARROW", Mouse("dealer").Buttons["Side4"].Key);
		Assert.Equal("KEY_UP_ARROW", Mouse("gta").Buttons["Side4"].Key);
		Assert.Equal("gamer - S3", settings.ExtraData["DefaultKeyboard"].GetString());
		Assert.Equal("gamer - S3", Rule("CS2").ExtraData["KeyboardProfile"].GetString());
		string macros = JsonSerializer.Serialize(store.Macros);

		DataMigrations.Result r = DataMigrations.Run(store, games, settings);

		Assert.True(r.Changed);
		Assert.True(r.VersionChanged);
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
		Assert.Equal(1, r.MacroButtons);
		Assert.Equal(1, r.KeyboardProfiles);
		// "dealer" is not an anti-cheat game: its button runs the macro itself now.
		KeyTarget dealer = Mouse("dealer").Buttons["Side4"];
		Assert.Equal("MACRO:W Jumpthrow", dealer.Key);
		Assert.Empty(dealer.Mods);
		Assert.Null(dealer.ExtraData);
		// "gta" is one (GTA Online): macros are off there, so nothing in the profile changes.
		Assert.True(AntiCheat.ProtectsProfile("gta", games));
		Assert.False(AntiCheat.ProtectsProfile("dealer", games));
		Assert.Equal("KEY_UP_ARROW", Mouse("gta").Buttons["Side4"].Key);
		Assert.Equal(new[]
		{
			"\"dealer\" side button 4 (Up Arrow) now runs the macro \"W Jumpthrow\"",
			"\"gta\" side button 4 (Up Arrow) stays as it is: macros are off in anti-cheat games"
		}, r.Notes);
		// Both macros are still there as they were. "Jumpthrow" was on the right arrow, which no button sends.
		Assert.Equal(macros, JsonSerializer.Serialize(store.Macros));
		Assert.Equal(new[] { "Jumpthrow", "W Jumpthrow" }, store.Macros.Select((Macro m) => m.Name));
		Assert.Equal(new[] { "side button 4 in \"dealer\"" }, MacroEdit.Bindings(store, "W Jumpthrow"));
		Assert.Empty(MacroEdit.Bindings(store, "Jumpthrow"));
		// No other button in any profile runs a macro, and no other button sends an arrow key.
		Assert.Equal(new[] { "dealer/Side4" }, store.Mouse.SelectMany((MouseProfile p) => p.Buttons
			.Where((KeyValuePair<string, KeyTarget> b) => KeyTarget.IsMacro(b.Value.Key)).Select((KeyValuePair<string, KeyTarget> b) => p.Name + "/" + b.Key)));
		Assert.Equal(new[] { "gta/Side4" }, store.Mouse.SelectMany((MouseProfile p) => p.Buttons
			.Where((KeyValuePair<string, KeyTarget> b) => Keys2.Vk(b.Value.Key) >= 37 && Keys2.Vk(b.Value.Key) <= 40).Select((KeyValuePair<string, KeyTarget> b) => p.Name + "/" + b.Key)));
		// The summary for the log names both numbers.
		Assert.Contains("1 arrow-key buttons now run their macro", r.ToString());
		Assert.Contains("1 keyboard profiles removed", r.ToString());
	}

	[Fact]
	public void The_converted_button_arms_its_macro_and_needs_the_hook()
	{
		DataMigrations.Run(store, games, Settings());
		MouseProfile dealer = Mouse("dealer");
		Dictionary<string, Macro> byName = store.Macros.ToDictionary((Macro m) => m.Name);
		Macro[] triggers = MacroEdit.MacroTriggers(dealer, byName);
		// Side button 4 sends F16, slot 3. Nothing else is armed.
		Assert.Equal("KEY_F16", KeyTarget.ForMouse("Side4", dealer.Buttons["Side4"]).Key);
		Assert.Equal(3, MacroEdit.MacroSlot(Keys2.Vk("KEY_F16")));
		Assert.Equal("W Jumpthrow", triggers[3].Name);
		Assert.Equal(1, triggers.Count((Macro m) => m != null));
		// The mouse runs the profile itself: the hook is there for the macro button only.
		EngineInputs e = ServicePlan.Engine(dealer, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true);
		Assert.Same(dealer, e.MacroMouse);
		Assert.False(e.IsOff);
		// "gta" kept its arrow key: no macro, no hook, and nothing at all with the game in front.
		MouseProfile gta = Mouse("gta");
		Assert.All(MacroEdit.MacroTriggers(gta, byName), Assert.Null);
		Assert.True(ServicePlan.Engine(gta, gameInFront: true, mouseOnboard: true, "gta", suspended: false, foregroundExe: "GTA5.exe").IsOff);
		Assert.True(ServicePlan.Engine(gta, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true).IsOff);
		// What the mouse is told for the two buttons.
		OnboardMemory.BuildCommands(1, dealer, out List<string> problems);
		Assert.Empty(problems);
	}

	[Fact]
	public void Every_trace_of_the_keyboard_leaves_the_three_files()
	{
		AppSettings settings = Settings();
		Assert.True(store.ExtraData.ContainsKey("Keyboard"));
		Assert.All(games, (GameRule g) => Assert.True(g.ExtraData.ContainsKey("KeyboardProfile")));
		DataMigrations.Result r = DataMigrations.Run(store, games, settings);
		Assert.True(r.SettingsChanged);
		// profiles.json once, each of the 47 rules, settings.json once.
		Assert.Equal(1 + games.Count + 1, r.KeyboardFields);
		Assert.Null(store.ExtraData);
		Assert.All(games, (GameRule g) => Assert.Null(g.ExtraData));
		Assert.Null(settings.ExtraData);
		Assert.Equal("CS2", settings.DefaultMouse);
		string profiles = Path.Combine(dir, "profiles.json");
		string gamesFile = Path.Combine(dir, "games.json");
		string settingsFile = Path.Combine(dir, "settings.json");
		Cfg.Save(profiles, store);
		Cfg.Save(gamesFile, games);
		Cfg.Save(settingsFile, settings);
		foreach (string file in new[] { profiles, gamesFile, settingsFile })
		{
			string text = File.ReadAllText(file);
			Assert.DoesNotContain("keyboard", text, StringComparison.OrdinalIgnoreCase);
			Assert.DoesNotContain("gamer - S3", text);
			Assert.DoesNotContain("MacroKeys", text);
			Assert.DoesNotContain("SnapTap", text);
		}
		// And what was written loads as the same data, with nothing left to do.
		ProfileStore loaded = Cfg.Load<ProfileStore>(profiles);
		List<GameRule> loadedGames = Cfg.Load<List<GameRule>>(gamesFile);
		AppSettings loadedSettings = Cfg.Load<AppSettings>(settingsFile);
		Assert.Equal(JsonSerializer.Serialize(store), JsonSerializer.Serialize(loaded));
		Assert.Equal(JsonSerializer.Serialize(games), JsonSerializer.Serialize(loadedGames));
		DataMigrations.Result again = DataMigrations.Run(loaded, loadedGames, loadedSettings);
		Assert.False(again.Changed);
		Assert.False(again.SettingsChanged);
		Assert.Empty(again.Notes);
	}

	// The update stopped between two files: profiles.json is new, games.json and settings.json are still the old
	// ones. The next start finishes the job and converts nothing twice.
	[Fact]
	public void An_update_cut_off_between_the_files_is_finished_on_the_next_start()
	{
		var (_, oldGames, oldDir) = TestData.LoadRealCopy();
		try
		{
			DataMigrations.Run(store, games, Settings());
			string saved = JsonSerializer.Serialize(store);
			string profiles = Path.Combine(dir, "profiles.json");
			Cfg.Save(profiles, store);
			ProfileStore next = Cfg.Load<ProfileStore>(profiles);
			AppSettings oldSettings = Cfg.Load<AppSettings>(Path.Combine(oldDir, "settings.json"));
			DataMigrations.Result r = DataMigrations.Run(next, oldGames, oldSettings);
			Assert.True(r.Changed);
			Assert.True(r.SettingsChanged);
			Assert.False(r.VersionChanged);
			Assert.Equal(0, r.MacroButtons + r.KeyboardProfiles + r.Lighting + r.Buttons + r.Exes + r.Dpi);
			Assert.Equal(saved, JsonSerializer.Serialize(next));
			Assert.All(oldGames, (GameRule g) => Assert.Null(g.ExtraData));
			Assert.Null(oldSettings.ExtraData);
			Assert.Equal("MACRO:W Jumpthrow", next.Mouse.Single((MouseProfile p) => p.Name == "dealer").Buttons["Side4"].Key);
			Assert.False(DataMigrations.Run(next, oldGames, oldSettings).Changed);
		}
		finally
		{
			Directory.Delete(oldDir, recursive: true);
		}
	}

	[Fact]
	public void Unidentified_games_are_not_linked()
	{
		DataMigrations.Run(store, games);
		foreach (string profile in new[] { "SPECTRE", "dealer", "paintgame", "Marathon" })
		{
			Assert.Empty(Rule(profile).Exes);
		}
		Assert.Equal(new[] { "project8.exe" }, Rule("DEADLOCK").Exes);
		Assert.DoesNotContain(games.SelectMany((GameRule g) => g.Exes), (string e) => e.Equals("DEADLOCK.exe", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void Running_again_changes_nothing()
	{
		Assert.True(DataMigrations.Apply(store, games));
		string before = JsonSerializer.Serialize(store) + JsonSerializer.Serialize(games);
		Assert.False(DataMigrations.Apply(store, games));
		Assert.Equal(before, JsonSerializer.Serialize(store) + JsonSerializer.Serialize(games));
		// Even when the version is lost, the content is not added twice.
		store.MigrationVersion = 0;
		DataMigrations.Result r = DataMigrations.Run(store, games);
		Assert.Equal(0, r.Lighting + r.Buttons + r.Exes + r.Dpi + r.MacroButtons + r.KeyboardProfiles + r.KeyboardFields);
		Assert.Empty(r.Notes);
		Assert.Equal(before, JsonSerializer.Serialize(store) + JsonSerializer.Serialize(games));
	}

	[Fact]
	public void Nothing_the_user_has_is_removed_or_changed()
	{
		var (original, originalGames, originalDir) = TestData.LoadRealCopy();
		try
		{
			DataMigrations.Run(store, games);
			Assert.Equal(original.Mouse.Select((MouseProfile p) => p.Name), store.Mouse.Select((MouseProfile p) => p.Name));
			foreach (MouseProfile o in original.Mouse)
			{
				MouseProfile m = Mouse(o.Name);
				// The one change the user asked for: 400 DPI became 800, the next stage in the same list.
				(int dpi, int active) = (o.Dpi == 400) ? (800, 2) : (o.Dpi, o.DpiActive);
				Assert.Equal((o.PollingRate, dpi, active, o.ClickSwap), (m.PollingRate, m.Dpi, m.DpiActive, m.ClickSwap));
				Assert.Equal(o.DpiStages, m.DpiStages);
				foreach (var (id, t) in o.Buttons)
				{
					if (o.Name == "dealer" && id == "Side4")
					{
						// The one button that changes: it sent the up arrow for the macro, now it runs the macro.
						Assert.Equal(("KEY_UP_ARROW", "MACRO:W Jumpthrow"), (t.Key, m.Buttons[id].Key));
						Assert.Empty(t.Mods);
						Assert.Empty(m.Buttons[id].Mods);
						continue;
					}
					Assert.Equal(t.Key, m.Buttons[id].Key);
					Assert.Equal(t.Mods, m.Buttons[id].Mods);
				}
				Assert.True(m.Buttons.Count - o.Buttons.Count <= 2);
				Assert.Null(m.ExtraData);
			}
			Assert.Equal(JsonSerializer.Serialize(original.Macros), JsonSerializer.Serialize(store.Macros));
			Assert.Equal(originalGames.Select((GameRule g) => (g.Profile, g.HasAntiCheat, g.PathContains)), games.Select((GameRule g) => (g.Profile, g.HasAntiCheat, g.PathContains)));
			foreach (GameRule o in originalGames)
			{
				Assert.Equal(o.Exes, Rule(o.Profile).Exes.Take(o.Exes.Count));
			}
			// Only the keyboard's own data is gone: its profile, and the name of it in every game.
			Assert.Equal(new[] { "Keyboard" }, original.ExtraData.Keys);
			Assert.All(originalGames, (GameRule g) => Assert.Equal(new[] { "KeyboardProfile" }, g.ExtraData.Keys));
			Assert.Null(store.ExtraData);
			Assert.All(games, (GameRule g) => Assert.Null(g.ExtraData));
		}
		finally
		{
			Directory.Delete(originalDir, recursive: true);
		}
	}

	[Fact]
	public void Values_the_user_set_win_over_the_migration()
	{
		Mouse("CS2").Lighting = new MouseLightingSettings { Effect = "off", Color = "#123456", Brightness = 3 };
		Mouse("APEXLEGENDS").Buttons["Side3"] = new KeyTarget { Key = "KEY_X" };
		Mouse("Tarky").Buttons["Side4"] = new KeyTarget { Key = "KEY_4", Mods = new List<string> { "KEY_LEFT_ALT" } };
		// An exe that already belongs to another rule is never added: the first matching rule would change.
		Rule("CS2").Exes.Add("fireproject.EXE");
		DataMigrations.Result r = DataMigrations.Run(store, games);
		Assert.Equal(46, r.Lighting);
		Assert.Equal(6, r.Buttons);
		Assert.Equal(17, r.Exes);
		Assert.Equal(("off", "#123456", 3), (Mouse("CS2").Lighting.Effect, Mouse("CS2").Lighting.Color, Mouse("CS2").Lighting.Brightness));
		Assert.Equal("KEY_X", Mouse("APEXLEGENDS").Buttons["Side3"].Key);
		Assert.Equal("DISABLED", Mouse("APEXLEGENDS").Buttons["Side4"].Key);
		Assert.Equal("KEY_4", Mouse("Tarky").Buttons["Side4"].Key);
		Assert.Equal(new[] { "KEY_LEFT_ALT" }, Mouse("Tarky").Buttons["Side4"].Mods);
		Assert.Equal(new[] { "Embr.exe" }, Rule("embr").Exes);
	}

	[Fact]
	public void Missing_profiles_and_rules_are_not_created()
	{
		store.Mouse.RemoveAll((MouseProfile p) => p.Name == "Tarky");
		games.RemoveAll((GameRule g) => g.Profile == "zomb");
		int rules = games.Count;
		DataMigrations.Result r = DataMigrations.Run(store, games);
		Assert.Equal(46, r.Lighting);
		Assert.Equal(7, r.Buttons);
		Assert.Equal(16, r.Exes);
		Assert.Equal(rules, games.Count);
		Assert.DoesNotContain(store.Mouse, (MouseProfile p) => p.Name == "Tarky");
	}

	[Fact]
	public void Migrated_data_survives_a_save_and_load()
	{
		Assert.True(DataMigrations.Apply(store, games));
		string profiles = Path.Combine(dir, "profiles.json");
		string gamesFile = Path.Combine(dir, "games.json");
		Cfg.Save(profiles, store);
		Cfg.Save(gamesFile, games);
		ProfileStore loaded = Cfg.Load<ProfileStore>(profiles);
		List<GameRule> loadedGames = Cfg.Load<List<GameRule>>(gamesFile);
		Assert.Equal(DataMigrations.CurrentVersion, loaded.MigrationVersion);
		Assert.Equal("MOUSE_MIDDLE", loaded.Mouse.Single((MouseProfile p) => p.Name == "Tarky").Buttons["Side4"].Key);
		Assert.Equal("#8080FF", loaded.Mouse.Single((MouseProfile p) => p.Name == "fortnite").Lighting.Color);
		Assert.Equal(JsonSerializer.Serialize(store), JsonSerializer.Serialize(loaded));
		Assert.Equal(JsonSerializer.Serialize(games), JsonSerializer.Serialize(loadedGames));
		Assert.Equal("MACRO:W Jumpthrow", loaded.Mouse.Single((MouseProfile p) => p.Name == "dealer").Buttons["Side4"].Key);
		Assert.Equal("KEY_UP_ARROW", loaded.Mouse.Single((MouseProfile p) => p.Name == "gta").Buttons["Side4"].Key);
		Assert.False(DataMigrations.Apply(loaded, loadedGames));
	}

	[Fact]
	public void Migrated_buttons_and_lighting_can_be_written_to_the_mouse()
	{
		DataMigrations.Run(store, games);
		foreach (MouseProfile p in store.Mouse)
		{
			OnboardMemory.BuildCommands(1, p, out List<string> problems);
			Assert.Empty(problems);
			Assert.All(p.Buttons.Values, (KeyTarget t) => Assert.True(OnboardMemory.CanWrite(t), p.Name + " " + t.Key));
		}
	}

	[Fact]
	public void No_store_means_no_change()
	{
		Assert.False(DataMigrations.Apply(null, games));
		// Without the profiles nothing is touched, not even what the games say about keyboards.
		Assert.All(games, (GameRule g) => Assert.True(g.ExtraData.ContainsKey("KeyboardProfile")));
		List<GameRule> present = new List<GameRule> { new GameRule { Profile = "CS2", Exes = new List<string> { "cs2.exe" } } };
		Assert.False(DataMigrations.Run(new ProfileStore { MigrationVersion = DataMigrations.CurrentVersion }, present).Changed);
		// No games list: profiles are still migrated.
		Assert.True(DataMigrations.Apply(store, null));
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
	}

	[Fact]
	public void Lighting_table_covers_every_profile_of_the_user()
	{
		Assert.All(store.Mouse, (MouseProfile p) => Assert.NotNull(DataMigrations.LightingFor(p.Name)));
		Assert.Equal("spectrum", DataMigrations.LightingFor("Valorant (1)").Effect);
		Assert.Null(DataMigrations.LightingFor("Some new game"));
		Assert.Null(DataMigrations.LightingFor(null));
		// Each call returns a fresh object, so profiles never share settings.
		Assert.NotSame(DataMigrations.LightingFor("CS2"), DataMigrations.LightingFor("CS2"));
	}
}
