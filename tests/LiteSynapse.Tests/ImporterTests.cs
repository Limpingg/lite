using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace LiteSynapse.Tests;

// Payloads use the shape of the user's Synapse 4 exports (profiles.*.synapse4, decoded).
public class ImporterTests
{
	private static JsonNode Payload(string mappings, string side, string quickEffects = "{\"selectedEffectId\": 1, \"selectedEffectSetting\": {\"color1\": \"#ffc0c0\"}}",
		string brightness = "{\"isEnabled\": true, \"value\": 100}")
	{
		return JsonNode.Parse("{\"name\": \"P\", \"pollingRate\": 1000, \"quickEffects\": " + quickEffects + ", \"brightness\": " + brightness +
			", \"dpiStages\": {\"stages\": [{\"x\": 400, \"y\": 400, \"visible\": true, \"index\": 0}, {\"x\": 800, \"y\": 800, \"visible\": true, \"index\": 1}], \"active\": 2}" +
			", \"mappings\": [" + mappings + "], \"sidePanelMappings\": {\"12ButtonSide\": [" + side + "]}}");
	}

	private const string SwapMappings =
		"{\"inputID\": \"LeftClick\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"Menu\"}}," +
		"{\"inputID\": \"RightClick\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"Click\"}}," +
		"{\"inputID\": \"ScrollButton\", \"outputType\": \"keyboardGroup\", \"keyboardGroup\": {\"key\": \"KEY_SPACEBAR\", \"keyGroup\": 0, \"modifiers\": []}}";

	private static string Key(string input, string key, string mods = "")
	{
		return "{\"inputID\": \"" + input + "\", \"outputType\": \"keyboardGroup\", \"keyboardGroup\": {\"key\": \"" + key + "\", \"keyGroup\": 0, \"modifiers\": [" + mods + "]}}";
	}

	[Fact]
	public void Keys_modifiers_and_dpi_come_over()
	{
		List<string> notes = new List<string>();
		MouseProfile p = Importer.MouseFrom(Payload(SwapMappings, Key("KEY_3", "KEY_T", "\"KEY_LEFT_ALT\"")), notes);
		Assert.Equal("P", p.Name);
		Assert.Equal("KEY_SPACEBAR", p.Buttons["Scroll"].Key);
		Assert.Equal("KEY_T", p.Buttons["Side3"].Key);
		Assert.Equal(new[] { "KEY_LEFT_ALT" }, p.Buttons["Side3"].Mods);
		Assert.Equal(new[] { 400, 800 }, p.DpiStages);
		Assert.Equal(2, p.DpiActive);
		Assert.Equal(800, p.Dpi);
		Assert.Empty(notes);
	}

	[Fact]
	public void A_macro_on_a_side_button_comes_over()
	{
		string macro = "{\"inputID\": \"KEY_4\", \"outputType\": \"macroGroup\", \"macroGroup\": {\"name\": \"Heal\"}}";
		Assert.Equal("MACRO:Heal", Importer.MouseFrom(Payload(SwapMappings, macro)).Buttons["Side4"].Key);
	}

	[Fact]
	public void Old_exports_number_the_last_side_buttons_ten_to_twelve()
	{
		MouseProfile p = Importer.MouseFrom(Payload(SwapMappings, Key("KEY_10", "KEY_A") + "," + Key("KEY_11", "KEY_S") + "," + Key("KEY_12", "KEY_D")));
		Assert.Equal("KEY_A", p.Buttons["Side10"].Key);
		Assert.Equal("KEY_S", p.Buttons["Side11"].Key);
		Assert.Equal("KEY_D", p.Buttons["Side12"].Key);
		Assert.Equal("Side10", Importer.ButtonId("KEY_0"));
		Assert.Equal("Side11", Importer.ButtonId("KEY_HYPEN"));
		Assert.Equal("Side12", Importer.ButtonId("KEY_EQUAL"));
	}

	[Fact]
	public void Keyboard_function_without_a_key_becomes_disabled()
	{
		MouseProfile p = Importer.MouseFrom(Payload(SwapMappings,
			"{\"inputID\": \"KEY_3\", \"outputType\": \"keyboardGroup\", \"keyboardGroup\": {}}," +
			"{\"inputID\": \"KEY_4\", \"outputType\": \"keyboardGroup\", \"keyboardGroup\": {}}"));
		Assert.Equal("DISABLED", p.Buttons["Side3"].Key);
		Assert.Equal("DISABLED", p.Buttons["Side4"].Key);
		Assert.Empty(p.Buttons["Side3"].Mods);
	}

	[Fact]
	public void Middle_click_on_a_side_button_becomes_mouse_middle()
	{
		List<string> notes = new List<string>();
		MouseProfile p = Importer.MouseFrom(Payload(SwapMappings,
			"{\"inputID\": \"KEY_4\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"ScrollButton\"}}," +
			"{\"inputID\": \"KEY_5\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"Back\"}}"), notes);
		Assert.Equal("MOUSE_MIDDLE", p.Buttons["Side4"].Key);
		Assert.False(p.Buttons.ContainsKey("Side5"));
		Assert.Single(notes);
		Assert.Contains("Side5", notes[0]);
	}

	[Fact]
	public void Left_handed_click_swap_is_read_from_the_click_mappings()
	{
		Assert.True(Importer.MouseFrom(Payload(SwapMappings, "")).ClickSwap);
		// Valorant (1): no LeftClick/RightClick mappings = the mouse's own order.
		Assert.False(Importer.MouseFrom(Payload(Key("ScrollButton", "KEY_SPACEBAR"), "")).ClickSwap);
		string unswapped = "{\"inputID\": \"LeftClick\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"Click\"}}," +
			"{\"inputID\": \"RightClick\", \"outputType\": \"mouseGroup\", \"mouseGroup\": {\"mouseAssignment\": \"Menu\"}}";
		Assert.False(Importer.MouseFrom(Payload(unswapped, "")).ClickSwap);
	}

	[Fact]
	public void Quick_effects_and_brightness_become_lighting()
	{
		MouseLightingSettings s = Importer.MouseFrom(Payload(SwapMappings, "")).Lighting;
		Assert.Equal("static", s.Effect);
		Assert.Equal("#FFC0C0", s.Color);
		Assert.Equal(100, s.Brightness);
		s = Importer.MouseFrom(Payload(SwapMappings, "", "{\"selectedEffectId\": 3}", "{\"isEnabled\": true, \"value\": 60}")).Lighting;
		Assert.Equal("spectrum", s.Effect);
		Assert.Equal(60, s.Brightness);
		s = Importer.MouseFrom(Payload(SwapMappings, "", "{\"selectedEffectId\": 3}", "{\"isEnabled\": false, \"value\": 60}")).Lighting;
		Assert.Equal(0, s.Brightness);
		List<string> notes = new List<string>();
		Assert.Null(Importer.MouseFrom(Payload(SwapMappings, "", "{\"selectedEffectId\": 9}"), notes).Lighting);
		Assert.Single(notes);
		Assert.Null(Importer.LightingFrom(JsonNode.Parse("{\"name\": \"x\"}")));
	}

	private static string Merge(ProfileStore store, string name, string json, List<string> replaced)
	{
		return Merge(store, replaced, (name, json));
	}

	// Several files in one import, in this order.
	private static string Merge(ProfileStore store, List<string> replaced, params (string Name, string Json)[] files)
	{
		string dir = System.IO.Directory.CreateTempSubdirectory("litesynapse-import").FullName;
		try
		{
			List<string> paths = new List<string>();
			foreach ((string name, string json) in files)
			{
				string file = System.IO.Path.Combine(dir, name);
				System.IO.File.WriteAllText(file, json);
				paths.Add(file);
			}
			return Importer.Merge(store, paths.ToArray(), replaced);
		}
		finally
		{
			System.IO.Directory.Delete(dir, recursive: true);
		}
	}

	private static string B64(string json)
	{
		return System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
	}

	// A Synapse 4 export file: a category, profiles (each a base64 payload) and the macros they use.
	private static string Synapse4(string category, IEnumerable<string> profilePayloads, params string[] macroNames)
	{
		// Press W, wait 50 ms, release W.
		string macro = B64("{\"macroEvents\":[{\"Type\":\"1\",\"KeyEvent\":{\"Makecode\":87,\"IsExtended\":\"false\",\"State\":0}}," +
			"{\"Type\":\"0\",\"Number\":0.05},{\"Type\":\"1\",\"KeyEvent\":{\"Makecode\":87,\"IsExtended\":\"false\",\"State\":1}}]}");
		return "{\"category\":\"" + category + "\",\"profiles\":[" + string.Join(",", profilePayloads.Select((string p) => "{\"payload\":\"" + p + "\"}")) +
			"],\"macros\":[" + string.Join(",", macroNames.Select((string n) => "{\"name\":\"" + n + "\",\"payload\":\"" + macro + "\"}")) + "]}";
	}

	// A keyboard profile as Synapse 4 exports it: a name, a brightness and a macro on the up arrow.
	private const string SynapseKeyboard = "{\"name\": \"gamer - S3\", \"brightness\": {\"isEnabled\": true, \"value\": 7}, \"mappings\": [" +
		"{\"inputID\": \"KEY_UP_ARROW\", \"outputType\": \"macroGroup\", \"macroGroup\": {\"name\": \"W Jumpthrow\"}}]}";

	// A keyboard profile as the profile menu's Export wrote it up to 1.2.34.
	private const string OldKeyboardExport = "{\"Name\":\"work\",\"Brightness\":40,\"Effect\":\"breathing\",\"EffectSpeed\":2,\"SnapTap\":true," +
		"\"MacroKeys\":{\"KEY_UP_ARROW\":\"W Jumpthrow\"}}";

	// Nothing of a keyboard may reach profiles.json through an import.
	private static void AssertNoKeyboardData(ProfileStore store)
	{
		Assert.Null(store.ExtraData);
		string json = System.Text.Json.JsonSerializer.Serialize(store);
		Assert.DoesNotContain("Keyboard", json);
		Assert.DoesNotContain("MacroKeys", json);
		Assert.DoesNotContain("SnapTap", json);
	}

	// What the profile menu's Export writes can be imported again, next to the profile it came from.
	[Fact]
	public void An_exported_profile_can_be_imported()
	{
		MouseProfile mouse = new MouseProfile { Name = "Halo", Dpi = 1200, DpiStages = new List<int> { 1200 }, Lighting = new MouseLightingSettings { Effect = "static", Color = "#123456" } };
		mouse.Buttons["Side1"] = new KeyTarget { Key = "KEY_X", Mods = new List<string> { "KEY_LEFT_ALT" } };
		ProfileStore store = new ProfileStore();
		store.Mouse.Add(mouse);
		List<string> replaced = new List<string>();
		Assert.Contains("mouse profile Halo (2)", Merge(store, "Halo.json", System.Text.Json.JsonSerializer.Serialize(mouse), replaced));
		Assert.Empty(replaced);
		MouseProfile back = store.Mouse[1];
		Assert.Equal(("Halo (2)", 1200, "#123456"), (back.Name, back.Dpi, back.Lighting.Color));
		Assert.Equal("KEY_X", back.Buttons["Side1"].Key);
	}

	// A mouse profile exported by 1.2.34, with a side button that still sends an arrow key and one that runs a macro
	// this PC does not have: it comes in as it is, and nothing is armed for the macro that is missing.
	[Fact]
	public void A_mouse_profile_exported_by_an_older_version_can_be_imported()
	{
		const string old = "{\"Name\":\"dealer\",\"Dpi\":800,\"DpiStages\":[800],\"DpiActive\":1,\"PollingRate\":1000,\"ClickSwap\":true," +
			"\"Buttons\":{\"Side4\":{\"Key\":\"KEY_UP_ARROW\",\"Mods\":[]},\"Side5\":{\"Key\":\"MACRO:Gone\",\"Mods\":[]}},\"Lighting\":null}";
		ProfileStore store = new ProfileStore();
		List<string> replaced = new List<string>();
		Assert.Contains("mouse profile dealer", Merge(store, "dealer.json", old, replaced));
		MouseProfile p = Assert.Single(store.Mouse);
		Assert.Equal("KEY_UP_ARROW", p.Buttons["Side4"].Key);
		Assert.Equal("MACRO:Gone", p.Buttons["Side5"].Key);
		Assert.All(MacroEdit.MacroTriggers(p, new Dictionary<string, Macro>()), Assert.Null);
		AssertNoKeyboardData(store);
	}

	[Fact]
	public void A_keyboard_profile_exported_by_an_older_version_is_skipped()
	{
		ProfileStore store = new ProfileStore();
		store.Mouse.Add(new MouseProfile { Name = "work" });
		List<string> replaced = new List<string>();
		string result = Merge(store, "work.json", OldKeyboardExport, replaced);
		Assert.Contains("work.json: " + Importer.KeyboardSkipped, result);
		Assert.Contains("Total: 1 mouse profiles, 0 macros", result);
		Assert.Empty(replaced);
		// The mouse profile of the same name is not touched, renamed or doubled.
		Assert.Equal("work", Assert.Single(store.Mouse).Name);
		Assert.Empty(store.Macros);
		AssertNoKeyboardData(store);
	}

	[Fact]
	public void A_Synapse_keyboard_export_adds_no_profile_and_keeps_its_macros()
	{
		ProfileStore store = new ProfileStore();
		// A mouse profile that happens to carry the keyboard profile's name: an import may not take it for the one
		// to replace.
		MouseProfile same = new MouseProfile { Name = "gamer - S3", Dpi = 1600 };
		store.Mouse.Add(same);
		List<string> replaced = new List<string>();
		// The second "profile" is not even a payload: a keyboard's profiles are not read at all.
		string result = Merge(store, "keyboard.synapse4",
			Synapse4("KEYBOARD", new[] { B64(SynapseKeyboard), "%% not a payload %%" }, "W Jumpthrow"), replaced);
		Assert.Contains("keyboard.synapse4: " + Importer.KeyboardSkipped, result);
		Assert.DoesNotContain("KEYBOARD", result);
		Assert.Contains("Total: 1 mouse profiles, 1 macros", result);
		Assert.Empty(replaced);
		Assert.Same(same, Assert.Single(store.Mouse));
		Assert.Equal(1600, same.Dpi);
		// The macro the keyboard ran is kept: any side button can run it.
		Macro m = Assert.Single(store.Macros);
		Assert.Equal(("W Jumpthrow", 3), (m.Name, m.Steps.Count));
		AssertNoKeyboardData(store);
	}

	[Fact]
	public void A_mixed_import_takes_the_mouse_profiles_and_macros_and_skips_the_keyboards()
	{
		ProfileStore store = new ProfileStore();
		store.Macros.Add(new Macro { Name = "Jumpthrow", Steps = new List<MacroStep> { new MacroStep { Vk = 32, Down = true } } });
		List<string> replaced = new List<string>();
		MouseProfile own = new MouseProfile { Name = "Halo", Dpi = 1200 };
		own.Buttons["Side1"] = new KeyTarget { Key = "MACRO:W Jumpthrow" };
		string result = Merge(store, replaced,
			("keyboard.synapse4", Synapse4("KEYBOARD", new[] { B64(SynapseKeyboard) }, "W Jumpthrow", "Jumpthrow")),
			("mouse.synapse4", Synapse4("MOUSE", new[] { B64(Payload(SwapMappings, Key("KEY_3", "KEY_T")).ToJsonString()) }, "W Jumpthrow")),
			("work.json", OldKeyboardExport),
			("Halo.json", System.Text.Json.JsonSerializer.Serialize(own)));
		Assert.Equal(new[] { "P", "Halo" }, store.Mouse.Select((MouseProfile p) => p.Name));
		Assert.Equal("KEY_T", store.Mouse[0].Buttons["Side3"].Key);
		Assert.Equal("MACRO:W Jumpthrow", store.Mouse[1].Buttons["Side1"].Key);
		// A macro the PC already has stays as it was; the new one is added once, whichever file named it first.
		Assert.Equal(new[] { "Jumpthrow", "W Jumpthrow" }, store.Macros.Select((Macro m) => m.Name));
		Assert.Single(store.Macros[0].Steps);
		Assert.Equal(3, store.Macros[1].Steps.Count);
		Assert.Empty(replaced);
		string[] lines = result.Split('\n', System.StringSplitOptions.RemoveEmptyEntries).Select((string l) => l.Trim()).ToArray();
		Assert.Equal(new[]
		{
			"keyboard.synapse4: " + Importer.KeyboardSkipped,
			"mouse.synapse4: MOUSE",
			"work.json: " + Importer.KeyboardSkipped,
			"mouse profile Halo",
			"Total: 2 mouse profiles, 2 macros"
		}, lines);
		AssertNoKeyboardData(store);
		// The imported macro runs from the imported profile's side button.
		Dictionary<string, Macro> byName = store.Macros.ToDictionary((Macro m) => m.Name);
		Assert.Equal("W Jumpthrow", MacroEdit.MacroTriggers(store.Mouse[1], byName)[0].Name);
	}

	[Fact]
	public void A_file_that_is_no_profile_is_refused()
	{
		ProfileStore store = new ProfileStore();
		Assert.Throws<System.IO.InvalidDataException>(() => Merge(store, "x.json", "{\"a\": 1}", new List<string>()));
		Assert.Empty(store.Mouse);
	}
}
