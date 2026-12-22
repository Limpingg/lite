using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

// Per-profile mouse lighting. Effect is one of MouseLighting.Effects; Color is "#RRGGBB"; Brightness is 0..100.
public class MouseLightingSettings
{
	public string Effect { get; set; } = "static";

	public string Color { get; set; } = "#00FF00";

	public int Brightness { get; set; } = 100;

	// The brightness before the lighting was switched off, for switching it on again. 0 = never switched off.
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	public int LastBrightness { get; set; }

	// Zones that light differently from the rest, keyed by MouseLighting zone id ("scroll", "logo", "side").
	// null or a missing zone = the zone uses the settings above. Entries never have zones of their own.
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public Dictionary<string, MouseLightingSettings> Zones { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }

	public void SwitchLight(bool on)
	{
		if (Brightness > 0)
		{
			LastBrightness = Brightness;
		}
		Brightness = !on ? 0 : (LastBrightness > 0) ? LastBrightness : 100;
	}

	// A copy with its own Zones dictionary, for the device-worker snapshot (see MouseProfile.Clone). The per-zone
	// entries are replaced wholesale by the UI, not mutated in place, so sharing their references is safe.
	public MouseLightingSettings Snapshot()
	{
		MouseLightingSettings c = (MouseLightingSettings)MemberwiseClone();
		if (Zones != null)
		{
			c.Zones = new Dictionary<string, MouseLightingSettings>(Zones);
		}
		return c;
	}

	// The settings a zone shows: its own, or the profile's.
	public MouseLightingSettings For(string zone)
	{
		if (Zones != null && zone != null && Zones.TryGetValue(zone, out MouseLightingSettings z) && z != null)
		{
			return z;
		}
		return this;
	}
}
