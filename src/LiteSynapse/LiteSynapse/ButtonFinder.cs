using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

// FIND A BUTTON: which mouse buttons send the keys that were just pressed on the mouse.
internal static class ButtonFinder
{
	// What the mouse sends for a button while it runs p from its own memory; null when that is not known.
	public static KeyTarget Sends(MouseProfile p, string id)
	{
		if (p.Buttons.TryGetValue(id, out KeyTarget t))
		{
			return KeyTarget.ForMouse(id, t);
		}
		string key = OnboardMemory.FactoryButtons.FirstOrDefault(((string Id, string Key) b) => b.Id == id).Key;
		return (key == null) ? null : new KeyTarget { Key = key };
	}

	// down: the keys held when the first one came up. A button sends its modifiers and its key together, so only a button
	// with exactly these is the one. scan: the scan code and extended flag of a KEY_* name.
	public static List<string> Match(IEnumerable<string> ids, Func<string, KeyTarget> sends, Func<string, (int Sc, bool Ext)> scan, IReadOnlySet<(int Sc, bool Ext)> down)
	{
		return ids.Where((string id) =>
		{
			KeyTarget t = sends(id);
			return t?.Key != null && Keys2.Vk(t.Key) != 0
				&& down.SetEquals((t.Mods ?? new List<string>()).Append(t.Key).Select(scan));
		}).ToList();
	}
}
