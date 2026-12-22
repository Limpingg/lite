using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

// What a mouse button sends: a KEY_* name, "DISABLED" (nothing), "MOUSE_MIDDLE" (middle click) or "MACRO:<name>"
// (runs that macro; side buttons only), plus modifier keys.
public class KeyTarget
{
	public const string Disabled = "DISABLED";

	public const string MouseMiddle = "MOUSE_MIDDLE";

	public const string MacroPrefix = "MACRO:";

	public string Key { get; set; }

	public static bool IsMacro(string key)
	{
		return key != null && key.Length > MacroPrefix.Length && key.StartsWith(MacroPrefix, System.StringComparison.Ordinal);
	}

	// The macro "MACRO:<name>" runs, or null.
	public static string MacroName(string key)
	{
		return IsMacro(key) ? key.Substring(MacroPrefix.Length) : null;
	}

	// The key a side button sends when it runs a macro: F13 for Side1 .. F24 for Side12. No keyboard has these keys,
	// so nothing else reacts to them. LiteSynapse sees the key and runs the macro. null for any other button.
	public static string MacroTrigger(string buttonId)
	{
		if (buttonId != null && buttonId.StartsWith("Side", System.StringComparison.Ordinal)
			&& int.TryParse(buttonId.Substring(4), out int n) && n >= 1 && n <= 12)
		{
			return "KEY_F" + (12 + n);
		}
		return null;
	}

	// What the mouse itself has to send for a button: the target as it is, or the trigger key for a macro.
	public static KeyTarget ForMouse(string buttonId, KeyTarget t)
	{
		return IsMacro(t?.Key) ? new KeyTarget { Key = MacroTrigger(buttonId) } : t;
	}

	public List<string> Mods { get; set; } = new List<string>();

	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }
}
