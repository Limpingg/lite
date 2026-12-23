using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace LiteSynapse;

internal static class Importer
{
	private static readonly string[] SideIds = new string[12]
	{
		"KEY_1", "KEY_2", "KEY_3", "KEY_4", "KEY_5", "KEY_6", "KEY_7", "KEY_8", "KEY_9", "KEY_0",
		"KEY_HYPEN", "KEY_EQUAL"
	};

	public static string ButtonId(string inputId)
	{
		int i = Array.IndexOf(SideIds, inputId);
		if (i >= 0)
		{
			return $"Side{i + 1}";
		}
		return inputId switch
		{
			// Older exports ("Valorant (1)"/"(2)") number the last three side buttons KEY_10..KEY_12.
			"KEY_10" => "Side10",
			"KEY_11" => "Side11",
			"KEY_12" => "Side12",
			"KEY_HYPHEN" => "Side11",
			"ScrollButton" => "Scroll",
			"DKM_M_01" => "M1",
			"DKM_M_02" => "M2",
			"RepeatScrollLeft" => "TiltR",
			"RepeatScrollRight" => "TiltL",
			_ => null,
		};
	}

	private static JsonNode Payload(JsonNode item)
	{
		return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(item["payload"].GetValue<string>())));
	}

	// The macros in a file for the macro page's IMPORT. Nothing is stored; the page decides what to do with a name
	// that already exists. Handles:
	//   .xml       - a Razer Synapse 3 macro export (one macro).
	//   .synapse4  - a Razer Synapse 4 export, which can hold several macros (and profiles, which are ignored here).
	//   .json      - a LiteSynapse export (MacroEdit.ToJson, one macro).
	// A .synapse4 or Synapse .xml that holds no macro throws, so the page can say so.
	public static List<Macro> ImportMacrosFromFile(string path)
	{
		if (path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
		{
			return new List<Macro> { ImportMacroXml(path) };
		}
		if (path.EndsWith(".synapse4", StringComparison.OrdinalIgnoreCase))
		{
			return MacrosFromSynapse4(path);
		}
		return new List<Macro> { MacroEdit.FromJson(File.ReadAllText(path)) };
	}

	// Every macro inside a Synapse 4 export (its "macros" array; each has a name and a base64 payload).
	private static List<Macro> MacrosFromSynapse4(string path)
	{
		JsonNode root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("The file is empty.");
		List<Macro> macros = new List<Macro>();
		foreach (JsonNode m in root["macros"]?.AsArray() ?? new JsonArray())
		{
			if (m == null)
			{
				continue;
			}
			macros.Add(MacroFromJson(Payload(m), m["name"]?.GetValue<string>()));
		}
		if (macros.Count == 0)
		{
			throw new InvalidDataException("This Synapse 4 file has no macros in it (it may hold only profiles). Export the macro itself from Synapse.");
		}
		return macros;
	}

	public static string Run(string[] files)
	{
		ProfileStore store = Cfg.Load<ProfileStore>(Cfg.Profiles);
		List<string> replaced = new List<string>();
		string result = Merge(store, files, replaced);
		if (replaced.Count > 0)
		{
			string backup = Cfg.BackupFiles(Cfg.Profiles) ?? throw new IOException("Your present profiles could not be backed up first, so nothing was changed.");
			result += "Replaced: " + string.Join(", ", replaced) + ".\nYour profiles as they were are in " + backup + "\n";
		}
		Cfg.Save(Cfg.Profiles, store);
		return result;
	}

	// A profile saved with the menu's Export. A name that is taken gets a number, so it never replaces one.
	private static string AddOwn(ProfileStore store, string file, string text, JsonNode root)
	{
		if (root is JsonObject o && o.ContainsKey("Buttons"))
		{
			MouseProfile p = JsonSerializer.Deserialize<MouseProfile>(text);
			p.Name = MacroEdit.UniqueName(store.Mouse.Select((MouseProfile x) => x.Name), string.IsNullOrWhiteSpace(p.Name) ? Path.GetFileNameWithoutExtension(file) : p.Name);
			p.Buttons ??= new Dictionary<string, KeyTarget>();
			store.Mouse.Add(p);
			return "mouse profile " + p.Name;
		}
		if (root is JsonObject k && k.ContainsKey("MacroKeys"))
		{
			KbProfile p = JsonSerializer.Deserialize<KbProfile>(text);
			p.Name = MacroEdit.UniqueName(store.Keyboard.Select((KbProfile x) => x.Name), string.IsNullOrWhiteSpace(p.Name) ? Path.GetFileNameWithoutExtension(file) : p.Name);
			p.MacroKeys ??= new Dictionary<string, string>();
			store.Keyboard.Add(p);
			return "keyboard profile " + p.Name;
		}
		throw new InvalidDataException(Path.GetFileName(file) + " is not a profile saved by LiteSynapse or Synapse.");
	}

	// Adds what is in the files to the store. replaced: the names of profiles that were there already.
	internal static string Merge(ProfileStore store, string[] files, List<string> replaced)
	{
		StringBuilder sb = new StringBuilder();
		List<string> notes = new List<string>();
		StringBuilder stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler;
		foreach (string f in files)
		{
			if (f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
			{
				Macro m = ImportMacroXml(f);
				m.Name = MacroEdit.UniqueName(store.Macros.Select((Macro x) => x.Name), m.Name);
				store.Macros.Add(m);
				stringBuilder = sb;
				StringBuilder stringBuilder2 = stringBuilder;
				stringBuilder2.AppendLine($"macro {m.Name}: {m.Steps.Count} steps.{m.SkippedNote}");
				continue;
			}
			string text = File.ReadAllText(f);
			JsonNode root = JsonNode.Parse(text) ?? throw new InvalidDataException(Path.GetFileName(f) + " is empty.");
			if (root is not JsonObject whole || (!whole.ContainsKey("profiles") && !whole.ContainsKey("macros")))
			{
				sb.AppendLine(AddOwn(store, f, text, root));
				continue;
			}
			string cat = root["category"]?.GetValue<string>();
			foreach (JsonNode item in root["profiles"]?.AsArray() ?? new JsonArray())
			{
				JsonNode j = Payload(item);
				if (cat == "MOUSE")
				{
					MouseProfile mp = MouseFrom(j, notes);
					if (store.Mouse.RemoveAll((MouseProfile x) => x.Name == mp.Name) > 0)
					{
						replaced.Add(mp.Name);
					}
					store.Mouse.Add(mp);
				}
				else if (cat == "KEYBOARD")
				{
					KbProfile kp = KbFrom(j);
					if (store.Keyboard.RemoveAll((KbProfile x) => x.Name == kp.Name) > 0)
					{
						replaced.Add(kp.Name);
					}
					store.Keyboard.Add(kp);
				}
			}
			foreach (JsonNode m2 in root["macros"]?.AsArray() ?? new JsonArray())
			{
				Macro mm = MacroFromJson(Payload(m2), m2["name"]?.GetValue<string>());
				if (!store.Macros.Any((Macro x) => x.Name == mm.Name))
				{
					store.Macros.Add(mm);
				}
			}
			stringBuilder = sb;
			StringBuilder stringBuilder3 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(2, 2, stringBuilder);
			handler.AppendFormatted(Path.GetFileName(f));
			handler.AppendLiteral(": ");
			handler.AppendFormatted(cat);
			stringBuilder3.AppendLine(ref handler);
		}
		foreach (string note in notes)
		{
			sb.AppendLine("note: " + note);
		}
		stringBuilder = sb;
		StringBuilder stringBuilder4 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(51, 3, stringBuilder);
		handler.AppendLiteral("Total: ");
		handler.AppendFormatted(store.Mouse.Count);
		handler.AppendLiteral(" mouse profiles, ");
		handler.AppendFormatted(store.Keyboard.Count);
		handler.AppendLiteral(" keyboard profiles, ");
		handler.AppendFormatted(store.Macros.Count);
		handler.AppendLiteral(" macros");
		stringBuilder4.AppendLine(ref handler);
		return sb.ToString();
	}

	// One Synapse 4 mouse profile payload. notes (optional) collects mappings that could not be carried over.
	internal static MouseProfile MouseFrom(JsonNode j, List<string> notes = null)
	{
		MouseProfile p = new MouseProfile
		{
			Name = j["name"].GetValue<string>(),
			PollingRate = (j["pollingRate"]?.GetValue<int>() ?? 1000)
		};
		JsonNode dpiStages = j["dpiStages"];
		int active = dpiStages?["active"]?.GetValue<int>() ?? 1;
		JsonArray stages = dpiStages?["stages"]?.AsArray();
		if (stages != null && active >= 1 && active <= stages.Count)
		{
			p.Dpi = stages[active - 1]["x"].GetValue<int>();
		}
		ReadStages(j, p);
		List<JsonNode> all = new List<JsonNode>();
		foreach (JsonNode m in j["mappings"]?.AsArray() ?? new JsonArray())
		{
			all.Add(m);
		}
		foreach (JsonNode m2 in j["sidePanelMappings"]?["12ButtonSide"]?.AsArray() ?? new JsonArray())
		{
			all.Add(m2);
		}
		string leftClick = null;
		string rightClick = null;
		foreach (JsonNode m3 in all)
		{
			string input = Str(m3["inputID"]);
			string output = Str(m3["outputType"]);
			string mouseAssignment = Str(m3["mouseGroup"]?["mouseAssignment"]);
			if (input == "LeftClick" || input == "RightClick")
			{
				if (output == "mouseGroup")
				{
					if (input == "LeftClick")
					{
						leftClick = mouseAssignment;
					}
					else
					{
						rightClick = mouseAssignment;
					}
				}
				else
				{
					notes?.Add($"{p.Name}: {input} -> {output} is not supported");
				}
				continue;
			}
			string id = ButtonId(input);
			if (id == null)
			{
				notes?.Add($"{p.Name}: button {input} is not supported");
				continue;
			}
			if (output == "keyboardGroup")
			{
				JsonNode kg = m3["keyboardGroup"];
				string key = Str(kg?["key"]);
				if (string.IsNullOrEmpty(key))
				{
					// Synapse "keyboard function" with no key: the button sends nothing.
					p.Buttons[id] = new KeyTarget { Key = KeyTarget.Disabled };
					continue;
				}
				KeyTarget t = new KeyTarget
				{
					Key = key
				};
				foreach (JsonNode mod in kg["modifiers"]?.AsArray() ?? new JsonArray())
				{
					t.Mods.Add(mod.GetValue<string>());
				}
				p.Buttons[id] = t;
			}
			else if (output == "macroGroup" && KeyTarget.MacroTrigger(id) != null && !string.IsNullOrEmpty(Str(m3["macroGroup"]?["name"])))
			{
				p.Buttons[id] = new KeyTarget { Key = KeyTarget.MacroPrefix + Str(m3["macroGroup"]["name"]) };
			}
			else if (output == "mouseGroup" && mouseAssignment == "ScrollButton")
			{
				p.Buttons[id] = new KeyTarget { Key = KeyTarget.MouseMiddle };
			}
			else
			{
				notes?.Add($"{p.Name}: {id} -> {output} {mouseAssignment} is not supported");
			}
		}
		// Synapse's left-handed default maps LeftClick to "Menu" (right click) and RightClick to "Click".
		// A profile without these mappings uses the mouse's own, unswapped order.
		p.ClickSwap = leftClick == "Menu" || rightClick == "Click";
		p.Lighting = LightingFrom(j, p.Name, notes);
		return p;
	}

	// quickEffects + brightness -> Lighting. Effect id 1 = static (carries color1), 3 = spectrum cycling.
	internal static MouseLightingSettings LightingFrom(JsonNode j, string profileName = null, List<string> notes = null)
	{
		JsonNode qe = j["quickEffects"];
		if (qe == null)
		{
			return null;
		}
		int? effectId = Int(qe["selectedEffectId"]);
		MouseLightingSettings s = new MouseLightingSettings();
		JsonNode brightness = j["brightness"];
		if (brightness != null)
		{
			bool enabled = Bool(brightness["isEnabled"]) ?? true;
			s.Brightness = enabled ? Math.Clamp(Int(brightness["value"]) ?? 100, 0, 100) : 0;
		}
		switch (effectId)
		{
		case 1:
		{
			s.Effect = "static";
			string color = Str(qe["selectedEffectSetting"]?["color1"]);
			if (MouseLighting.TryParseColor(color, out var r, out var g, out var b))
			{
				s.Color = $"#{r:X2}{g:X2}{b:X2}";
			}
			return s;
		}
		case 3:
			s.Effect = "spectrum";
			return s;
		default:
			notes?.Add($"{profileName}: lighting effect {effectId?.ToString() ?? "?"} is not supported");
			return null;
		}
	}

	private static string Str(JsonNode n)
	{
		if (n is JsonValue v && v.TryGetValue<string>(out var s))
		{
			return s;
		}
		return null;
	}

	private static int? Int(JsonNode n)
	{
		if (n is JsonValue v)
		{
			if (v.TryGetValue<int>(out var i))
			{
				return i;
			}
			if (v.TryGetValue<double>(out var d))
			{
				return (int)Math.Round(d);
			}
		}
		return null;
	}

	private static bool? Bool(JsonNode n)
	{
		if (n is JsonValue v && v.TryGetValue<bool>(out var b))
		{
			return b;
		}
		return null;
	}

	private static void ReadStages(JsonNode j, MouseProfile p)
	{
		JsonNode st = j["dpiStages"];
		JsonArray arr = st?["stages"]?.AsArray();
		p.DpiStages = new List<int>();
		p.DpiActive = 1;
		if (arr == null)
		{
			return;
		}
		int active = st["active"]?.GetValue<int>() ?? 1;
		foreach (JsonNode s in from jsonNode in arr
			where jsonNode["visible"]?.GetValue<bool>() ?? false
			orderby jsonNode["index"]?.GetValue<int>() ?? 0
			select jsonNode)
		{
			p.DpiStages.Add(s["x"].GetValue<int>());
		}
		if (p.DpiStages.Count > 0 && active >= 1 && active <= p.DpiStages.Count)
		{
			p.DpiActive = active;
			p.Dpi = p.DpiStages[active - 1];
		}
		else
		{
			p.DpiStages.Clear();
		}
	}

	public static string UpdateStages(string[] files)
	{
		ProfileStore store = Cfg.Load<ProfileStore>(Cfg.Profiles);
		int n = 0;
		for (int i = 0; i < files.Length; i++)
		{
			JsonNode root = JsonNode.Parse(File.ReadAllText(files[i]));
			if (root["category"]?.GetValue<string>() != "MOUSE")
			{
				continue;
			}
			foreach (JsonNode item in root["profiles"].AsArray())
			{
				JsonNode j = Payload(item);
				MouseProfile tmp = new MouseProfile
				{
					Name = j["name"].GetValue<string>()
				};
				MouseProfile existing = store.Mouse.FirstOrDefault((MouseProfile x) => x.Name == tmp.Name);
				if (existing != null)
				{
					ReadStages(j, tmp);
					if (tmp.DpiStages.Count > 0)
					{
						existing.DpiStages = tmp.DpiStages;
						existing.DpiActive = tmp.DpiActive;
						existing.Dpi = tmp.Dpi;
						n++;
					}
				}
			}
		}
		Cfg.Save(Cfg.Profiles, store);
		return $"{n} profiles now keep their DPI stages";
	}

	private static KbProfile KbFrom(JsonNode j)
	{
		KbProfile p = new KbProfile
		{
			Name = j["name"].GetValue<string>(),
			Brightness = (j["brightness"]?["value"]?.GetValue<int>() ?? 100)
		};
		foreach (JsonNode m in j["mappings"]?.AsArray() ?? new JsonArray())
		{
			if (m["outputType"]?.GetValue<string>() == "macroGroup")
			{
				p.MacroKeys[m["inputID"].GetValue<string>()] = m["macroGroup"]["name"].GetValue<string>();
			}
		}
		return p;
	}

	private static Macro MacroFromJson(JsonNode j, string name)
	{
		Macro m = new Macro
		{
			Name = (name ?? "?")
		};
		foreach (JsonNode e in j["macroEvents"].AsArray())
		{
			JsonNode k = e["KeyEvent"];
			AddEvent(m, e["Type"].ToString(), k?["Makecode"].GetValue<int>() ?? 0, k?["IsExtended"]?.ToString() == "true", k?["State"].GetValue<int>() ?? 0, (e["Number"] != null) ? e["Number"].GetValue<double>() : 0.0);
		}
		return m;
	}

	private static Macro ImportMacroXml(string f)
	{
		XElement x = XDocument.Load(f).Root;
		Macro m = new Macro
		{
			Name = x.Element("Name").Value
		};
		foreach (XElement e in x.Element("MacroEvents").Elements("MacroEvent"))
		{
			XElement k = e.Element("KeyEvent");
			AddEvent(m, e.Element("Type").Value, (k != null) ? int.Parse(k.Element("Makecode").Value) : 0, k?.Element("IsExtended")?.Value == "true", (k != null) ? int.Parse(k.Element("State").Value) : 0, (e.Element("Number") != null) ? double.Parse(e.Element("Number").Value, CultureInfo.InvariantCulture) : 0.0);
		}
		return m;
	}

	private static void AddEvent(Macro m, string type, int make, bool ext, int state, double seconds)
	{
		if (type == "1")
		{
			List<MacroStep> steps = m.Steps;
			MacroStep macroStep = new MacroStep();
			macroStep.Vk = make;
			macroStep.Ext = ext;
			MacroStep macroStep2 = macroStep;
			bool down = ((state == 0 || state == 2) ? true : false);
			macroStep2.Down = down;
			steps.Add(macroStep);
		}
		else if (type == "0")
		{
			m.Steps.Add(new MacroStep
			{
				Vk = 0,
				DelayMs = (int)Math.Round(seconds * 1000.0)
			});
		}
		else
		{
			m.SkippedSteps++;
		}
	}
}
