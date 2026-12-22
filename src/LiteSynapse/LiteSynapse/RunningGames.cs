using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace LiteSynapse;

// One line of the "Pick the running game" list.
internal sealed record RunningGame(string Title, string Exe)
{
	public override string ToString()
	{
		return $"{Title}   ({Exe})";
	}
}

internal static class RunningGames
{
	// Slow (it asks every process for its window): never on the window's thread.
	public static List<RunningGame> Read(string lastGameExe)
	{
		List<RunningGame> found = new List<RunningGame>();
		foreach (Process p in Process.GetProcesses())
		{
			using (p)
			{
				try
				{
					if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.MainWindowTitle))
					{
						found.Add(new RunningGame(p.MainWindowTitle, p.ProcessName + ".exe"));
					}
				}
				catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception || ex is NotSupportedException)
				{
					// It closed, or Windows does not let us look.
				}
			}
		}
		return Order(found, lastGameExe);
	}

	// Each program once, without LiteSynapse and Windows' own, the game played last first and the rest by title.
	public static List<RunningGame> Order(IEnumerable<RunningGame> found, string lastGameExe)
	{
		return found.Where((RunningGame r) => !ServicePlan.IsShellOrSelf(r.Exe, null))
			.DistinctBy((RunningGame r) => r.Exe, StringComparer.OrdinalIgnoreCase)
			.OrderByDescending((RunningGame r) => string.Equals(r.Exe, lastGameExe, StringComparison.OrdinalIgnoreCase))
			.ThenBy((RunningGame r) => r.Title, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}
}
