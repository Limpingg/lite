using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace LiteSynapse.Tests;

// Data version 3 on small made-up data sets: which keyboard profile counted for a mouse profile, what is left
// alone, and files whose keyboard part is missing or is not what an old version would have written. Everything
// goes through files and Cfg.Load, as at a start of the app.
public class KeyboardMigrationTests : IDisposable
{
	private readonly string dir;

	public KeyboardMigrationTests()
	{
		dir = Path.Combine(Path.GetTempPath(), "litesynapse-kbmig-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
	}

	public void Dispose()
	{
		Directory.Delete(dir, recursive: true);
	}

	private const string Macros = "[{\"Name\":\"One\",\"Steps\":[{\"Vk\":49,\"Down\":true},{\"Vk\":49}]}," +
		"{\"Name\":\"Two\",\"Steps\":[{\"Vk\":50,\"Down\":true},{\"Vk\":50}]}," +
		"{\"Name\":\"Three\",\"Steps\":[{\"Vk\":51,\"Down\":true},{\"Vk\":51}]}," +
		"{\"Name\":\"Empty\",\"Steps\":[]}]";

	// A keyboard profile as 1.2.34 stored it, with a macro on some arrow keys.
	private static string Kb(string name, params (string Key, string Macro)[] keys)
	{
		return "{\"Name\":\"" + name + "\",\"Brightness\":7,\"MacroKeys\":{" +
			string.Join(",", keys.Select(((string Key, string Macro) k) => "\"" + k.Key + "\":\"" + k.Macro + "\"")) +
			"},\"Effect\":\"static\",\"EffectSpeed\":2,\"SnapTap\":true}";
	}

	private static string Mouse(string name, params (string Id, string Key)[] buttons)
	{
		return "{\"Name\":\"" + name + "\",\"Dpi\":800,\"DpiStages\":[800],\"DpiActive\":1,\"PollingRate\":1000,\"ClickSwap\":true,\"Buttons\":{" +
			string.Join(",", buttons.Select(((string Id, string Key) b) => "\"" + b.Id + "\":{\"Key\":\"" + b.Key + "\",\"Mods\":[]}")) + "}}";
	}

	// keyboards: the JSON of the "Keyboard" field, or null for a file without that field.
	private static string Profiles(string mouse, string keyboards, int version = 2, string macros = Macros)
	{
		return "{\"Mouse\":[" + mouse + "]," + (keyboards == null ? "" : "\"Keyboard\":" + keyboards + ",") +
			"\"Macros\":" + macros + ",\"MigrationVersion\":" + version + "}";
	}

	private static string Rule(string profile, string keyboard, string exes = "\"game.exe\"", bool antiCheat = false)
	{
		return "{\"Profile\":\"" + profile + "\",\"Exes\":[" + exes + "]" + (keyboard == null ? "" : ",\"KeyboardProfile\":" + keyboard) +
			(antiCheat ? ",\"HasAntiCheat\":true" : "") + "}";
	}

	private T Load<T>(string name, string json) where T : new()
	{
		string path = Path.Combine(dir, name);
		File.WriteAllText(path, json);
		return Cfg.Load<T>(path);
	}

	private (ProfileStore Store, List<GameRule> Games, AppSettings Settings, DataMigrations.Result Result) Migrate(string profiles, string games, string settings)
	{
		ProfileStore store = Load<ProfileStore>("profiles.json", profiles);
		List<GameRule> rules = Load<List<GameRule>>("games.json", games);
		AppSettings st = (settings == null) ? null : Load<AppSettings>("settings.json", settings);
		DataMigrations.Result r = DataMigrations.Run(store, rules, st);
		// Whatever the data was: afterwards it is the present version and holds no keyboard field.
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
		Assert.True(store.ExtraData == null || !store.ExtraData.Keys.Any((string k) => k.Equals("Keyboard", StringComparison.OrdinalIgnoreCase)));
		Assert.All(rules, (GameRule g) => Assert.True(g?.ExtraData == null || !g.ExtraData.Keys.Any((string k) => k.Equals("KeyboardProfile", StringComparison.OrdinalIgnoreCase))));
		Assert.True(st?.ExtraData == null || !st.ExtraData.Keys.Any((string k) => k.Contains("Keyboard", StringComparison.OrdinalIgnoreCase)));
		// And a second run finds nothing to do.
		string after = JsonSerializer.Serialize(store) + JsonSerializer.Serialize(rules) + JsonSerializer.Serialize(st);
		DataMigrations.Result again = DataMigrations.Run(store, rules, st);
		Assert.False(again.Changed);
		Assert.False(again.SettingsChanged);
		Assert.Equal(after, JsonSerializer.Serialize(store) + JsonSerializer.Serialize(rules) + JsonSerializer.Serialize(st));
		return (store, rules, st, r);
	}

	private const string Gamer = "{\"DefaultMouse\":\"PEAK\",\"DefaultKeyboard\":\"gamer\",\"GameKeyboardDefault\":\"\"}";

	private static string Key(ProfileStore s, string button, string profile = "PEAK")
	{
		return s.Mouse.Single((MouseProfile p) => p.Name == profile).Buttons[button].Key;
	}

	[Fact]
	public void Each_arrow_button_takes_the_macro_its_key_ran()
	{
		var (s, _, _, r) = Migrate(
			Profiles(Mouse("PEAK", ("Side1", "KEY_LEFT_ARROW"), ("Side4", "KEY_UP_ARROW"), ("Side7", "KEY_RIGHT_ARROW"), ("Side12", "KEY_DOWN_ARROW"), ("Side3", "KEY_W")),
				"[" + Kb("gamer", ("KEY_UP_ARROW", "One"), ("KEY_RIGHT_ARROW", "Two"), ("KEY_DOWN_ARROW", "Three")) + "]"),
			"[" + Rule("PEAK", "\"\"") + "]", Gamer);
		Assert.Equal(3, r.MacroButtons);
		Assert.Equal(1, r.KeyboardProfiles);
		// No macro was on the left arrow: that button keeps sending the key.
		Assert.Equal("KEY_LEFT_ARROW", Key(s, "Side1"));
		Assert.Equal("MACRO:One", Key(s, "Side4"));
		Assert.Equal("MACRO:Two", Key(s, "Side7"));
		Assert.Equal("MACRO:Three", Key(s, "Side12"));
		Assert.Equal("KEY_W", Key(s, "Side3"));
		Assert.Equal(new[]
		{
			"\"PEAK\" side button 4 (Up Arrow) now runs the macro \"One\"",
			"\"PEAK\" side button 7 (Right Arrow) now runs the macro \"Two\"",
			"\"PEAK\" side button 12 (Down Arrow) now runs the macro \"Three\""
		}, r.Notes);
		Assert.Equal("lighting on 0 profiles, 0 buttons, 0 game exes, 800 DPI on 0 profiles, 3 arrow-key buttons now run their macro, 1 keyboard profiles removed", r.ToString());
		// What the hook arms for the profile now: side button n is slot n - 1.
		MouseProfile p = s.Mouse.Single();
		Macro[] armed = MacroEdit.MacroTriggers(p, s.Macros.ToDictionary((Macro m) => m.Name));
		Assert.Equal(new[] { null, null, null, "One", null, null, "Two", null, null, null, null, "Three" }, armed.Select((Macro m) => m?.Name));
		Assert.Same(p, ServicePlan.Engine(p, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false, foregroundExe: "game.exe").MacroMouse);
	}

	// A profile of an anti-cheat game stays exactly as it is. Three ways a profile is one: its name, a linked game the
	// user marked, a linked program LiteSynapse knows as protected.
	[Theory]
	[InlineData("CS2", "\"cs2.exe\"", false)]
	[InlineData("gta", "", false)]
	[InlineData("Valorant", "\"other.exe\"", false)]
	[InlineData("PEAK", "\"game.exe\"", true)]
	[InlineData("PEAK", "\"game.exe\",\"cs2.exe\"", false)]
	[InlineData("PEAK", "\"VALORANT-Win64-Shipping.exe\"", false)]
	public void A_profile_of_an_anti_cheat_game_is_not_touched(string profile, string exes, bool marked)
	{
		string mouse = Mouse(profile, ("Side4", "KEY_UP_ARROW"), ("Side5", "KEY_RIGHT_ARROW"), ("Side6", "KEY_E"));
		ProfileStore before = Load<ProfileStore>("before.json", Profiles(mouse, null));
		var (s, games, _, r) = Migrate(
			Profiles(mouse, "[" + Kb("gamer", ("KEY_UP_ARROW", "One"), ("KEY_RIGHT_ARROW", "Two")) + "]"),
			"[" + Rule(profile, "\"gamer\"", exes, marked) + "]", Gamer);
		Assert.True(AntiCheat.ProtectsProfile(profile, games));
		Assert.Equal(0, r.MacroButtons);
		Assert.Equal(JsonSerializer.Serialize(before.Mouse), JsonSerializer.Serialize(s.Mouse));
		Assert.Equal(new[]
		{
			"\"" + profile + "\" side button 4 (Up Arrow) stays as it is: macros are off in anti-cheat games",
			"\"" + profile + "\" side button 5 (Right Arrow) stays as it is: macros are off in anti-cheat games"
		}, r.Notes);
		// The keyboard profile goes all the same.
		Assert.Equal(1, r.KeyboardProfiles);
	}

	[Fact]
	public void A_protected_profile_next_to_a_free_one_changes_only_the_free_one()
	{
		var (s, _, _, r) = Migrate(
			Profiles(Mouse("CS2", ("Side4", "KEY_UP_ARROW")) + "," + Mouse("PEAK", ("Side4", "KEY_UP_ARROW")) + "," + Mouse("marked", ("Side4", "KEY_UP_ARROW")),
				"[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "]"),
			"[" + Rule("CS2", "\"gamer\"", "\"cs2.exe\"") + "," + Rule("PEAK", "\"gamer\"") + "," + Rule("marked", "\"gamer\"", "\"m.exe\"", antiCheat: true) + "]", Gamer);
		Assert.Equal(1, r.MacroButtons);
		Assert.Equal("KEY_UP_ARROW", Key(s, "Side4", "CS2"));
		Assert.Equal("MACRO:One", Key(s, "Side4", "PEAK"));
		Assert.Equal("KEY_UP_ARROW", Key(s, "Side4", "marked"));
	}

	// Which keyboard profile counted for the mouse profile "PEAK". The starting one runs "One" on the up arrow,
	// "games" runs "Two", "own" runs "Three".
	[Theory]
	// The game names its own keyboard profile.
	[InlineData("\"own\"", null, "\"start\"", "\"\"", "MACRO:Three")]
	// It names none: the starting keyboard profile.
	[InlineData("\"\"", null, "\"start\"", "\"\"", "MACRO:One")]
	[InlineData(null, null, "\"start\"", "\"\"", "MACRO:One")]
	// It names none and there is a keyboard profile for games without their own.
	[InlineData("\"\"", null, "\"start\"", "\"games\"", "MACRO:Two")]
	// It names one that is gone: as if it named none.
	[InlineData("\"gone\"", null, "\"start\"", "\"\"", "MACRO:One")]
	[InlineData("\"gone\"", null, "\"start\"", "\"games\"", "MACRO:Two")]
	// Two games use the mouse profile and agree.
	[InlineData("\"own\"", "\"own\"", "\"start\"", "\"\"", "MACRO:Three")]
	[InlineData("\"own\"", "\"\"", "\"start\"", "\"\"", "MACRO:Three")]
	// They disagree: the starting keyboard profile.
	[InlineData("\"own\"", "\"games\"", "\"start\"", "\"\"", "MACRO:One")]
	[InlineData("\"own\"", "\"\"", "\"start\"", "\"games\"", "MACRO:One")]
	// No keyboard profile counted at all: the button is left alone.
	[InlineData("\"\"", null, "\"\"", "\"\"", "KEY_UP_ARROW")]
	[InlineData("\"\"", null, "\"gone\"", "\"\"", "KEY_UP_ARROW")]
	[InlineData("\"\"", null, "null", "\"\"", "KEY_UP_ARROW")]
	[InlineData("\"own\"", "\"games\"", "\"gone\"", "\"\"", "KEY_UP_ARROW")]
	public void The_keyboard_profile_that_went_with_the_mouse_profile_decides(string rule1, string rule2, string starting, string forGames, string expected)
	{
		string keyboards = "[" + Kb("start", ("KEY_UP_ARROW", "One")) + "," + Kb("games", ("KEY_UP_ARROW", "Two")) + "," + Kb("own", ("KEY_UP_ARROW", "Three")) + "]";
		string games = "[" + Rule("other", "\"own\"", "\"o.exe\"") + "," + Rule("PEAK", rule1) + (rule2 == null ? "" : "," + Rule("PEAK", rule2, "\"second.exe\"")) + "]";
		string settings = "{\"DefaultMouse\":\"PEAK\",\"DefaultKeyboard\":" + starting + ",\"GameKeyboardDefault\":" + forGames + "}";
		var (s, _, st, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), keyboards), games, settings);
		Assert.Equal(expected, Key(s, "Side4"));
		Assert.Equal(expected == "KEY_UP_ARROW" ? 0 : 1, r.MacroButtons);
		Assert.Equal(3, r.KeyboardProfiles);
		Assert.True(r.SettingsChanged);
		Assert.Equal("PEAK", st.DefaultMouse);
	}

	[Fact]
	public void A_mouse_profile_no_game_uses_goes_by_the_starting_keyboard_profile()
	{
		var (s, _, _, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), "[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "," + Kb("own", ("KEY_UP_ARROW", "Three")) + "]"),
			"[" + Rule("other", "\"own\"") + "]", Gamer);
		Assert.Equal("MACRO:One", Key(s, "Side4"));
		Assert.Equal(1, r.MacroButtons);
	}

	// settings.json written before the starting keyboard profile could be chosen has no such field. Every version
	// used "gamer - S3" then. The same when the settings are not given at all.
	[Theory]
	[InlineData("{\"DefaultMouse\":\"PEAK\"}")]
	[InlineData("{}")]
	[InlineData(null)]
	public void Settings_without_a_starting_keyboard_profile_mean_the_one_every_old_version_used(string settings)
	{
		var (s, _, st, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), "[" + Kb("other", ("KEY_UP_ARROW", "Two")) + "," + Kb("gamer - S3", ("KEY_UP_ARROW", "One")) + "]"),
			"[" + Rule("PEAK", "\"\"") + "]", settings);
		Assert.Equal("MACRO:One", Key(s, "Side4"));
		Assert.Equal(1, r.MacroButtons);
		Assert.False(r.SettingsChanged);
		Assert.Null(st?.ExtraData);
	}

	[Fact]
	public void Of_two_keyboard_profiles_with_one_name_the_first_counts()
	{
		var (s, _, _, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), "[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "," + Kb("gamer", ("KEY_UP_ARROW", "Two")) + "]"),
			"[]", Gamer);
		Assert.Equal("MACRO:One", Key(s, "Side4"));
		Assert.Equal(2, r.KeyboardProfiles);
	}

	// Only a side button that sends a bare arrow key which ran a macro with steps is changed.
	[Fact]
	public void Everything_else_is_left_as_it_is()
	{
		string mouse = "{\"Name\":\"PEAK\",\"Dpi\":800,\"DpiStages\":[800],\"DpiActive\":1,\"PollingRate\":1000,\"ClickSwap\":true,\"Buttons\":{" +
			// Held with Ctrl: a macro button holds no modifier, so it is not turned into one.
			"\"Side1\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[\"KEY_LEFT_CTRL\"]}," +
			// The wheel click, the two top buttons and the wheel tilt cannot run a macro.
			"\"Scroll\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[]},\"M1\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[]},\"TiltL\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[]}," +
			// The macro on the left arrow is gone, the one on the down arrow has no steps: neither ever ran.
			"\"Side2\":{\"Key\":\"KEY_LEFT_ARROW\",\"Mods\":[]},\"Side3\":{\"Key\":\"KEY_DOWN_ARROW\",\"Mods\":[]}," +
			// Not an arrow key, switched off, the middle button, a macro already, nothing at all.
			"\"Side5\":{\"Key\":\"KEY_F16\",\"Mods\":[]},\"Side6\":{\"Key\":\"DISABLED\",\"Mods\":[]},\"Side7\":{\"Key\":\"MOUSE_MIDDLE\",\"Mods\":[]}," +
			"\"Side8\":{\"Key\":\"MACRO:Two\",\"Mods\":[]},\"Side9\":null,\"Side10\":{\"Key\":null,\"Mods\":null}," +
			// The one that is changed. Mods missing in the file is no modifier.
			"\"Side4\":{\"Key\":\"KEY_UP_ARROW\"},\"Side11\":{\"Key\":\"key_up_arrow\",\"Mods\":[],\"Turbo\":true}}}";
		ProfileStore before = Load<ProfileStore>("before.json", Profiles(mouse, null));
		var (s, _, _, r) = Migrate(
			Profiles(mouse, "[" + Kb("gamer", ("KEY_UP_ARROW", "One"), ("KEY_LEFT_ARROW", "Gone"), ("KEY_DOWN_ARROW", "Empty")) + "]"),
			"[" + Rule("PEAK", "\"gamer\"") + "]", Gamer);
		Dictionary<string, KeyTarget> was = before.Mouse[0].Buttons;
		Dictionary<string, KeyTarget> now = s.Mouse[0].Buttons;
		Assert.Equal(was.Keys, now.Keys);
		foreach (string id in was.Keys.Except(new[] { "Side4", "Side11" }))
		{
			Assert.Equal(JsonSerializer.Serialize(was[id]), JsonSerializer.Serialize(now[id]));
		}
		Assert.Equal("MACRO:One", now["Side4"].Key);
		Assert.Equal("MACRO:One", now["Side11"].Key);
		Assert.Equal(2, r.MacroButtons);
		Assert.Equal(2, r.Notes.Count);
		// The macros are the same list as before.
		Assert.Equal(JsonSerializer.Serialize(before.Macros), JsonSerializer.Serialize(s.Macros));
	}

	// Files without any keyboard data: written by a version before keyboards, edited by hand, or already updated.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(99)]
	public void Files_without_keyboard_data_load_and_keep_their_buttons(int version)
	{
		ProfileStore store = Load<ProfileStore>("profiles.json", Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW"), ("Side5", "MACRO:One")), null, version));
		List<GameRule> rules = Load<List<GameRule>>("games.json", "[" + Rule("PEAK", null) + "]");
		AppSettings st = Load<AppSettings>("settings.json", "{\"DefaultMouse\":\"PEAK\",\"LiveWrite\":false}");
		DataMigrations.Result r = DataMigrations.Run(store, rules, st);
		Assert.Equal(version < DataMigrations.CurrentVersion, r.Changed);
		Assert.Equal(Math.Max(version, DataMigrations.CurrentVersion), store.MigrationVersion);
		Assert.Equal(0, r.MacroButtons + r.KeyboardProfiles + r.KeyboardFields);
		Assert.False(r.SettingsChanged);
		Assert.Empty(r.Notes);
		Assert.Equal("KEY_UP_ARROW", Key(store, "Side4"));
		Assert.Equal("MACRO:One", Key(store, "Side5"));
		Assert.False(st.LiveWrite);
	}

	// A "Keyboard" field that is not a list of keyboard profiles, in every shape JSON has. None is an error, none
	// changes a button, and the field is gone afterwards.
	[Theory]
	[InlineData("null")]
	[InlineData("5")]
	[InlineData("true")]
	[InlineData("\"gamer\"")]
	[InlineData("{}")]
	[InlineData("{\"Name\":\"gamer\",\"MacroKeys\":{\"KEY_UP_ARROW\":\"One\"}}")]
	[InlineData("[]")]
	[InlineData("[null, 3, \"gamer\", [], {}]")]
	[InlineData("[{\"Name\":7,\"MacroKeys\":{\"KEY_UP_ARROW\":\"One\"}}]")]
	[InlineData("[{\"MacroKeys\":{\"KEY_UP_ARROW\":\"One\"}}]")]
	[InlineData("[{\"Name\":\"\",\"MacroKeys\":{\"KEY_UP_ARROW\":\"One\"}}]")]
	[InlineData("[{\"Name\":\"gamer\"}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":null}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":[\"KEY_UP_ARROW\",\"One\"]}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":\"KEY_UP_ARROW\"}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":{\"KEY_UP_ARROW\":5,\"KEY_DOWN_ARROW\":null,\"KEY_LEFT_ARROW\":{},\"KEY_RIGHT_ARROW\":[\"One\"]}}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":{\"KEY_UP_ARROW\":\"\",\"UP\":\"One\",\"key_up_arrow\":\"One\",\"38\":\"One\"}}]")]
	[InlineData("[{\"Name\":\"gamer\",\"MacroKeys\":{\"KEY_UP_ARROW\":\"No such macro\"}}]")]
	public void A_keyboard_field_that_is_garbage_is_dropped_without_an_error(string keyboards)
	{
		var (s, _, _, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), keyboards, 1), "[" + Rule("PEAK", "\"gamer\"") + "]", Gamer);
		Assert.True(r.Changed);
		Assert.Equal(0, r.MacroButtons);
		Assert.Equal("KEY_UP_ARROW", Key(s, "Side4"));
		Assert.Null(s.ExtraData);
		Assert.Equal(4, s.Macros.Count);
	}

	// The same for what names a keyboard profile in games.json and settings.json.
	[Theory]
	[InlineData("12", "5", "[]")]
	[InlineData("{}", "{\"x\":1}", "true")]
	[InlineData("null", "null", "null")]
	[InlineData("[\"gamer\"]", "[\"gamer\"]", "{}")]
	public void Garbage_where_a_keyboard_profile_is_named_is_dropped_without_an_error(string inRule, string starting, string forGames)
	{
		var (s, games, st, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), "[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "]", 1),
			"[null," + Rule("PEAK", inRule) + ",{\"KeyboardProfile\":\"gamer\"},{\"Profile\":null,\"Exes\":null,\"KeyboardProfile\":\"gamer\"}]",
			"{\"DefaultMouse\":\"PEAK\",\"DefaultKeyboard\":" + starting + ",\"GameKeyboardDefault\":" + forGames + ",\"Future\":1}");
		// A starting keyboard profile that is no text is none (null) or, when the field is anything else, the old
		// default "gamer - S3", which this data does not have: either way no keyboard profile counted.
		Assert.Equal("KEY_UP_ARROW", Key(s, "Side4"));
		Assert.Equal(0, r.MacroButtons);
		Assert.True(r.SettingsChanged);
		Assert.Equal(4, games.Count);
		Assert.Null(games[0]);
		// What other versions wrote stays.
		Assert.Equal(new[] { "Future" }, st.ExtraData.Keys);
	}

	// The files were read without minding upper and lower case, so the fields are found and removed the same way.
	[Fact]
	public void Field_names_in_another_case_are_read_and_removed_too()
	{
		string profiles = "{\"mouse\":[" + Mouse("PEAK", ("Side4", "KEY_UP_ARROW")) + "],\"KEYBOARD\":[{\"name\":\"gamer\",\"macrokeys\":{\"KEY_UP_ARROW\":\"One\"}}]," +
			"\"macros\":" + Macros + ",\"migrationversion\":2}";
		var (s, games, st, r) = Migrate(profiles, "[{\"profile\":\"PEAK\",\"exes\":[\"game.exe\"],\"keyboardprofile\":\"gamer\"}]",
			"{\"defaultmouse\":\"PEAK\",\"defaultkeyboard\":\"nothing\",\"GAMEKEYBOARDDEFAULT\":\"\"}");
		Assert.Equal("MACRO:One", Key(s, "Side4"));
		Assert.Equal(1, r.MacroButtons);
		Assert.Null(s.ExtraData);
		Assert.Null(games[0].ExtraData);
		Assert.Null(st.ExtraData);
		Assert.Equal("PEAK", st.DefaultMouse);
	}

	// Version 2 set 800 DPI once. Data that had that keeps a DPI picked by hand afterwards; older data gets it now.
	[Theory]
	[InlineData(1, 800)]
	[InlineData(2, 400)]
	public void Only_the_steps_the_data_has_not_had_are_run(int version, int dpi)
	{
		string mouse = "{\"Name\":\"dealer\",\"Dpi\":400,\"DpiStages\":[400,800],\"DpiActive\":1,\"PollingRate\":1000,\"ClickSwap\":true," +
			"\"Buttons\":{\"Side4\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[]}}}";
		var (s, _, _, r) = Migrate(Profiles(mouse, "[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "]", version), "[]", Gamer);
		Assert.Equal(dpi, s.Mouse[0].Dpi);
		Assert.Equal(version < 2 ? 1 : 0, r.Dpi);
		Assert.Equal(0, r.Lighting + r.Buttons + r.Exes);
		Assert.Equal("MACRO:One", s.Mouse[0].Buttons["Side4"].Key);
	}

	// A profiles.json of the present version that has keyboard profiles again (an older version was run on it and
	// saved): its arrow buttons are converted like any other before the keyboard profiles are dropped.
	[Fact]
	public void Keyboard_profiles_written_by_an_older_version_later_are_handled_like_the_first_time()
	{
		var (s, _, _, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), "[" + Kb("gamer", ("KEY_UP_ARROW", "One")) + "]", DataMigrations.CurrentVersion),
			"[" + Rule("PEAK", "\"gamer\"") + "]", Gamer);
		Assert.False(r.VersionChanged);
		Assert.True(r.Changed);
		Assert.Equal(1, r.MacroButtons);
		Assert.Equal("MACRO:One", Key(s, "Side4"));
	}

	// Old games.json and settings.json next to an updated profiles.json (put back from a backup, or the update was
	// cut off): they are cleaned, the settings are marked for saving, no button changes.
	[Fact]
	public void Old_games_and_settings_next_to_updated_profiles_are_cleaned()
	{
		var (s, games, st, r) = Migrate(Profiles(Mouse("PEAK", ("Side4", "KEY_UP_ARROW")), null, DataMigrations.CurrentVersion),
			"[" + Rule("PEAK", "\"gamer\"") + "," + Rule("other", "\"\"", "\"o.exe\"") + "]", Gamer);
		Assert.True(r.Changed);
		Assert.True(r.SettingsChanged);
		Assert.False(r.VersionChanged);
		Assert.Equal(3, r.KeyboardFields);
		Assert.Equal(0, r.MacroButtons + r.KeyboardProfiles);
		Assert.Equal("KEY_UP_ARROW", Key(s, "Side4"));
		Assert.All(games, (GameRule g) => Assert.Null(g.ExtraData));
		Assert.Null(st.ExtraData);
		Assert.Equal(new[] { "game.exe" }, games[0].Exes);
	}

	// Empty and missing files (a first start, or a file Windows lost): nothing to do but the version.
	[Fact]
	public void Empty_data_is_only_given_the_version()
	{
		ProfileStore store = Cfg.Load<ProfileStore>(Path.Combine(dir, "missing.json"));
		List<GameRule> rules = Cfg.Load<List<GameRule>>(Path.Combine(dir, "missing-games.json"));
		AppSettings st = Cfg.Load<AppSettings>(Path.Combine(dir, "missing-settings.json"));
		DataMigrations.Result r = DataMigrations.Run(store, rules, st);
		Assert.True(r.VersionChanged);
		Assert.Equal(0, r.Lighting + r.Buttons + r.Exes + r.Dpi + r.MacroButtons + r.KeyboardProfiles + r.KeyboardFields);
		Assert.False(r.SettingsChanged);
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
		// Lists that are null in the file (edited by hand) are no error either.
		ProfileStore holes = Load<ProfileStore>("holes.json", "{\"Mouse\":[null,{\"Name\":\"x\",\"Buttons\":null},{\"Name\":null,\"Buttons\":{\"Side4\":null}}]," +
			"\"Keyboard\":[" + Kb("gamer - S3", ("KEY_UP_ARROW", "One")) + "],\"Macros\":[null,{\"Name\":\"One\",\"Steps\":null},{\"Name\":null}]}");
		DataMigrations.Result h = DataMigrations.Run(holes, null, null);
		Assert.Equal(1, h.KeyboardProfiles);
		Assert.Equal(0, h.MacroButtons);
		Assert.Null(holes.ExtraData);
		ProfileStore nulls = Load<ProfileStore>("nulls.json", "{\"Mouse\":null,\"Keyboard\":[" + Kb("gamer - S3", ("KEY_UP_ARROW", "One")) + "],\"Macros\":null}");
		Assert.Equal(1, DataMigrations.Run(nulls, new List<GameRule> { null }, new AppSettings()).KeyboardProfiles);
	}
}
