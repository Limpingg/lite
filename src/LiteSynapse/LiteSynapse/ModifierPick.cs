using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

// The Ctrl, Shift, Alt and Win that go with the key in the button editor: clicked on, or held while the key was pressed.
internal sealed class ModifierPick
{
	private static readonly string[] Holdable = new string[3] { "CTRL", "SHIFT", "ALT" };

	private readonly List<string> names = new List<string>();

	// The last key press brought its own modifiers, so the next one replaces them.
	private bool held;

	public IReadOnlyList<string> Names => names;

	public void Load(IEnumerable<string> mods)
	{
		names.Clear();
		names.AddRange(mods ?? Enumerable.Empty<string>());
		held = false;
	}

	// kind: "CTRL", "SHIFT", "ALT" or "WIN", for the left and the right key.
	public bool Has(string kind)
	{
		return names.Any((string m) => m.EndsWith(kind, StringComparison.Ordinal));
	}

	public void Click(string kind)
	{
		held = false;
		Toggle(kind);
	}

	// Ctrl+C pressed in the box means Ctrl and C. A key pressed alone keeps the modifiers picked with the buttons, which
	// is how one hand sets the same.
	public void Press(ICollection<string> down)
	{
		if (down.Count > 0 || held)
		{
			foreach (string kind in Holdable)
			{
				if (Has(kind) != down.Contains(kind))
				{
					Toggle(kind);
				}
			}
		}
		held = down.Count > 0;
	}

	private void Toggle(string kind)
	{
		if (names.RemoveAll((string m) => m.EndsWith(kind, StringComparison.Ordinal)) == 0)
		{
			names.Add("KEY_LEFT_" + kind);
		}
	}
}
