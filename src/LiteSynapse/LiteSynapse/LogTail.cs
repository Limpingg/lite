using System;

namespace LiteSynapse;

// The log on the Settings page shows the end of a file that keeps growing. Putting the whole text in the box again for every
// new line makes Windows wrap all of it again.
internal static class LogTail
{
	// What to add to shown so that it ends the way now does, or null when it has to be shown from scratch.
	public static string Added(string shown, string now)
	{
		if (string.IsNullOrEmpty(shown))
		{
			return null;
		}
		// The end of what is shown, looked up in the new text; lines that scrolled out at the top do not matter.
		string end = shown.Substring(Math.Max(0, shown.Length - 400));
		int at = now.LastIndexOf(end, StringComparison.Ordinal);
		if (at < 0)
		{
			return null;
		}
		int upTo = at + end.Length;
		return shown.EndsWith(now.Substring(0, upTo), StringComparison.Ordinal) ? now.Substring(upTo) : null;
	}
}
