using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

public class Macro
{
	public string Name { get; set; }

	public List<MacroStep> Steps { get; set; } = new List<MacroStep>();

	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }

	// Steps of an imported file that LiteSynapse does not know (mouse clicks, for one), for the import message.
	[JsonIgnore]
	public int SkippedSteps { get; set; }

	internal string SkippedNote => (SkippedSteps == 0) ? "" : $" {SkippedSteps} step(s) that are not keys or waits were left out; add mouse clicks with ADD MOUSE.";
}
