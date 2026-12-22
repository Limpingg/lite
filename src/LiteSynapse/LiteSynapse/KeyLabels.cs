using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

// The words the window shows for a key and for what a mouse button sends.
internal static class KeyLabels
{
	// The keys the lists offer, the ones the key box cannot take first. F13-F24 run the macros of the side buttons.
	public static readonly IReadOnlyList<string> Pickable = new string[3] { "KEY_TAB", "KEY_ESCAPE", "KEY_PRINT_SCREEN" }
		.Concat(Keys2.AllNames.Where((string k) => Keys2.Vk(k) is not (>= 124 and <= 135))).Distinct().ToArray();

	public static string Pretty(string key)
	{
		if (key == KeyTarget.Disabled)
		{
			return "Disabled";
		}
		if (key == KeyTarget.MouseMiddle)
		{
			return "Middle click";
		}
		if (KeyTarget.IsMacro(key))
		{
			return "Macro: " + KeyTarget.MacroName(key);
		}
		if (!key.StartsWith("KEY_"))
		{
			return key;
		}
		// HYPEN is an old spelling that some saved profiles still hold.
		return string.Join(" ", from w in key.Substring(4).Split('_')
			select (w.Length <= 1) ? w : (char.ToUpper(w[0]) + w.Substring(1).ToLower())).Replace("Hyphen", "-").Replace("Hypen", "-").Replace("Equal", "=")
			.Replace("Spacebar", "Space")
			.Replace("Open Square Bracket", "[")
			.Replace("Close Square Bracket", "]")
			.Replace("Left Shift", "Shift")
			.Replace("Left Ctrl", "Ctrl")
			.Replace("Left Alt", "Alt")
			.Replace("Left Win", "Win");
	}

	public static string Combo(KeyTarget t)
	{
		return string.Join(" + ", (t.Mods ?? new List<string>()).Append(t.Key).Select(Pretty));
	}

	// What the profile makes this button do, or unmapped when it has nothing for it.
	public static string For(MouseProfile p, string id, string unmapped)
	{
		if (p == null || !p.Buttons.TryGetValue(id, out KeyTarget t))
		{
			return unmapped;
		}
		return ReadyActions.Find(t, ReadyActions.All)?.Name ?? Combo(t);
	}

	// The key a slot write gives a button the profile leaves alone. null for M1, M2 and the tilts: nothing is written for
	// them, so they keep what the slot had.
	public static string Factory(string id)
	{
		string key = OnboardMemory.FactoryButtons.FirstOrDefault(((string Id, string Key) b) => b.Id == id).Key;
		return (key == null) ? null : Pretty(key);
	}
}
