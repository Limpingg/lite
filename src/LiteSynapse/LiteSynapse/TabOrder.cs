using System.Collections.Generic;

namespace LiteSynapse;

// The window's top tabs and the order the user dragged them into (data/tabs.json: the tabs' numbers, left to right).
//
// A tab's number never changes and is never given to another tab: tabs.json files written by older versions hold
// these numbers, and so do --page, the tray menu and Goto(). 4 was the BlackWidow keyboard's tab up to 1.2.34;
// it is no tab any more, and its number stays unused.
internal static class TabOrder
{
	// By number. An entry without a caption is a number that is no tab.
	public static readonly (string text, string glyph)[] Tabs = new (string, string)[7]
	{
		("Home", "H"),
		("Macro", "M"),
		("Linked Games", "G"),
		("Naga", "N"),
		(null, null),
		("Settings", "⚙"),
		("Performance", "P")
	};

	public static bool IsTab(int number)
	{
		return IsTab(number, Tabs);
	}

	public static bool IsTab(int number, (string text, string glyph)[] tabs)
	{
		return number >= 0 && number < tabs.Length && tabs[number].text != null;
	}

	// A saved order made good for the tabs there are: a number that is no tab is left out (the keyboard's 4 in a
	// file from an older version, anything out of range), a number named twice counts once, and the tabs the file
	// does not name follow in their usual order. So the order the user chose survives, an empty list (no file, or
	// a damaged one) gives the usual order, and cleaning a clean order changes nothing.
	public static List<int> Clean(IEnumerable<int> saved)
	{
		return Clean(saved, Tabs);
	}

	public static List<int> Clean(IEnumerable<int> saved, (string text, string glyph)[] tabs)
	{
		List<int> order = new List<int>(tabs.Length);
		if (saved != null)
		{
			foreach (int number in saved)
			{
				if (IsTab(number, tabs) && !order.Contains(number))
				{
					order.Add(number);
				}
			}
		}
		for (int i = 0; i < tabs.Length; i++)
		{
			if (tabs[i].text != null && !order.Contains(i))
			{
				order.Add(i);
			}
		}
		return order;
	}
}
