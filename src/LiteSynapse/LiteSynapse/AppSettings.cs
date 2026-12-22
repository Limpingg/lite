using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteSynapse;

// data/settings.json. New fields default to the old behaviour, so an existing file changes nothing.
public class AppSettings
{
	// "Run selected profiles on the mouse itself" (live onboard slots).
	public bool LiveWrite { get; set; } = true;

	public string DefaultMouse { get; set; } = "CS2";

	public string DefaultKeyboard { get; set; } = "gamer - S3";

	// "Switch profiles automatically when a game starts". Picking a profile by hand turns it off for the session
	// only; the Settings switch is what is remembered.
	public bool Auto { get; set; } = true;

	// Keyboard profile for game rules that have none ("" = none, as before).
	public string GameKeyboardDefault { get; set; } = "";

	// "Run macros anywhere": when on, the active keyboard profile's macros (the arrow-key triggers) work on the
	// desktop and in other apps too, not only in a linked game - so a macro fires even with a game running in the
	// background. They never run while an anti-cheat game is the FOREGROUND window. Off unless turned on.
	public bool MacrosEverywhere { get; set; }

	// The mouse profile of the last linked game, put ready in the mouse's spare live slot after the next start.
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string LastGameProfile { get; set; }

	// Fields written by other versions survive a load/save round trip.
	[JsonExtensionData]
	public Dictionary<string, JsonElement> ExtraData { get; set; }
}
