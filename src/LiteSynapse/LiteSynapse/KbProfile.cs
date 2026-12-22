using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

public class KbProfile
{
	public string Name { get; set; }

	public int Brightness { get; set; } = 100;

	// The brightness before the lighting was switched off, for switching it on again. 0 = never switched off.
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int LastBrightness { get; set; }

	public Dictionary<string, string> MacroKeys { get; set; } = new Dictionary<string, string>();

	// One of KbLighting.Effects.
	public string Effect { get; set; } = "static";

	// 1 (slow) .. 3 (fast). Kept for the bridge contract; none of the BlackWidow Lite's effects uses it.
	public int EffectSpeed { get; set; } = 2;

	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }

	public void SwitchLight(bool on)
	{
		if (Brightness > 0)
		{
			LastBrightness = Brightness;
		}
		Brightness = !on ? 0 : (LastBrightness > 0) ? LastBrightness : 50;
	}
}
