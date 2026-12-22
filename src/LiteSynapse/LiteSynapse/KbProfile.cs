using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

public class KbProfile
{
	public string Name { get; set; }

	public int Brightness { get; set; } = 100;

	public Dictionary<string, string> MacroKeys { get; set; } = new Dictionary<string, string>();

	// One of KbLighting.Effects.
	public string Effect { get; set; } = "static";

	// 1 (slow) .. 3 (fast). Kept for the bridge contract; none of the BlackWidow Lite's effects uses it.
	public int EffectSpeed { get; set; } = 2;

	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }
}
