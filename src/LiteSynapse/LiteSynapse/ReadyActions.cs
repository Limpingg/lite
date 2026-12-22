using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

internal sealed record ReadyAction(string Name, string Key, params string[] Mods)
{
	// A Windows key combination leaves the game.
	public bool LeavesGame => Mods.Contains("KEY_LEFT_WIN");

	public KeyTarget Target()
	{
		return new KeyTarget { Key = Key, Mods = Mods.ToList() };
	}

	public override string ToString()
	{
		return Name;
	}
}

// Common actions offered by name in the button editor. Each is saved as an ordinary key, so the mouse sends it by itself
// and no program has to run.
internal static class ReadyActions
{
	public static readonly IReadOnlyList<ReadyAction> All = new ReadyAction[]
	{
		new ReadyAction("Copy", "KEY_C", "KEY_LEFT_CTRL"),
		new ReadyAction("Paste", "KEY_V", "KEY_LEFT_CTRL"),
		new ReadyAction("Cut", "KEY_X", "KEY_LEFT_CTRL"),
		new ReadyAction("Undo", "KEY_Z", "KEY_LEFT_CTRL"),
		new ReadyAction("Select all", "KEY_A", "KEY_LEFT_CTRL"),
		new ReadyAction("Browser back", "KEY_LEFT_ARROW", "KEY_LEFT_ALT"),
		new ReadyAction("Browser forward", "KEY_RIGHT_ARROW", "KEY_LEFT_ALT"),
		new ReadyAction("Close tab", "KEY_W", "KEY_LEFT_CTRL"),
		new ReadyAction("Screenshot area", "KEY_S", "KEY_LEFT_SHIFT", "KEY_LEFT_WIN"),
		new ReadyAction("Show desktop", "KEY_D", "KEY_LEFT_WIN"),
		new ReadyAction("Task View", "KEY_TAB", "KEY_LEFT_WIN"),
		new ReadyAction("Print Screen", "KEY_PRINT_SCREEN"),
		new ReadyAction("Middle click", KeyTarget.MouseMiddle)
	};

	public static IReadOnlyList<ReadyAction> For(bool protectedGame)
	{
		return protectedGame ? All.Where((ReadyAction a) => !a.LeavesGame).ToArray() : All;
	}

	// The action that sends the same key and modifiers, in any order; null if none does.
	public static ReadyAction Find(KeyTarget t, IReadOnlyList<ReadyAction> actions)
	{
		return actions.FirstOrDefault((ReadyAction a) => string.Equals(a.Key, t?.Key, StringComparison.OrdinalIgnoreCase)
			&& a.Mods.ToHashSet().SetEquals(t.Mods ?? new List<string>()));
	}
}
