using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteSynapse;

// Mouse profiles whose game uses kernel or server-side anti-cheat: the anti-cheat flag in Razer's game list, plus
// games it misses or that added anti-cheat since (DEADLOCK: VAC, LeagueOfLegends: Vanguard, gta and Marathon: BattlEye,
// Arc Raiders, Deceit and SeaOfthieves: Easy Anti-Cheat, Overwatch and WorldofWarcraft: Warden, roblox: Hyperion).
internal static class AntiCheat
{
	public static readonly string[] Profiles = new string[]
	{
		"APEXLEGENDS", "Arc Raiders", "BF", "Call of Duty", "CS2", "Deceit", "DEADLOCK", "fortnite", "gta", "h1z1", "Halo",
		"LeagueOfLegends", "Marathon", "MarvelRivals", "new world", "Overwatch", "PUBG", "roblox", "rogue", "rust",
		"SeaOfthieves", "splitgate", "SIEGE", "Tarky", "Valorant", "WorldofWarcraft"
	};

	private static readonly HashSet<string> Set = new HashSet<string>(Profiles, StringComparer.OrdinalIgnoreCase);

	// Those games' programs (cs2.exe, VALORANT-Win64-Shipping.exe, ...), so the protection also holds when the game's
	// profile was renamed, its exe linked to another profile, or the game not linked at all.
	private static readonly HashSet<string> Exes = new HashSet<string>(Profiles.SelectMany(DefaultGames.ExesFor), StringComparer.OrdinalIgnoreCase);

	public static bool IsProtected(string profileName)
	{
		return !string.IsNullOrWhiteSpace(profileName) && Set.Contains(profileName.Trim());
	}

	public static bool IsProtectedExe(string exe)
	{
		return !string.IsNullOrWhiteSpace(exe) && Exes.Contains(exe.Trim());
	}

	// True when the mouse profile belongs to an anti-cheat game: by its name, or through a game linked to it.
	public static bool ProtectsProfile(string profileName, IEnumerable<GameRule> games)
	{
		return IsProtected(profileName) || (!string.IsNullOrEmpty(profileName) && games.Any((GameRule g) =>
			g?.Profile == profileName && (g.HasAntiCheat || g.Exes?.Any(IsProtectedExe) == true)));
	}
}
