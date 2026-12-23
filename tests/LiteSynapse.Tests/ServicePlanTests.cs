using System.Collections.Generic;
using Xunit;

namespace LiteSynapse.Tests;

public class ServicePlanTests
{
	private static readonly MouseProfile Cs2 = new MouseProfile { Name = "CS2" };

	private static readonly MouseProfile Peak = new MouseProfile { Name = "PEAK" };

	// Profiles with a side button that runs a macro: the one thing that needs the hook while the mouse runs the
	// profile from its own memory.
	private static readonly MouseProfile Cs2Macro = WithMacroButton("CS2");

	private static readonly MouseProfile PeakMacro = WithMacroButton("PEAK");

	private static MouseProfile WithMacroButton(string name)
	{
		return new MouseProfile { Name = name, Buttons = new Dictionary<string, KeyTarget> { ["Side4"] = new KeyTarget { Key = "MACRO:W Jumpthrow" } } };
	}

	[Fact]
	public void NothingRunsWithoutALinkedGameInFront()
	{
		// Automatic switching on the desktop: macros/remaps wait for a game (P1-9).
		EngineInputs e = ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: false, null, suspended: false);
		Assert.Equal(EngineInputs.Off, e);
		Assert.True(e.IsOff);
	}

	[Fact]
	public void AProfilePickedByHandRunsEverywhere()
	{
		// "Use whatever profile I click": its macros work without a linked game in front.
		EngineInputs e = ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true);
		Assert.Same(Cs2Macro, e.MacroMouse);
		Assert.Null(e.Mouse);
		Assert.True(e.InGame);
		Assert.False(e.IsOff);
		// Sleep and lock still remove the hook.
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: true, null, suspended: true, pickedByHand: true));
	}

	[Fact]
	public void WithoutAMacroButtonTheHookIsOnlyNeededForSoftwareRemaps()
	{
		// The mouse runs the profile itself and no button runs a macro: nothing is left for the hook to do,
		// in a game, with a profile picked by hand, or with macros allowed everywhere.
		Assert.True(ServicePlan.Engine(Peak, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false).IsOff);
		Assert.True(ServicePlan.Engine(Peak, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true).IsOff);
		Assert.True(ServicePlan.Engine(Peak, gameInFront: false, mouseOnboard: true, null, suspended: false, macrosEverywhere: true).IsOff);
		Assert.Null(ServicePlan.Engine(Peak, gameInFront: true, mouseOnboard: false, "PEAK", suspended: false).MacroMouse);
		// A button that sends an arrow key is a plain key: no macro hangs on arrow keys any more.
		MouseProfile arrows = new MouseProfile { Name = "PEAK", Buttons = new Dictionary<string, KeyTarget> { ["Side4"] = new KeyTarget { Key = "KEY_UP_ARROW" } } };
		Assert.True(ServicePlan.Engine(arrows, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false).IsOff);
		// A macro on a button that cannot run one (only the 12 side buttons can) does not count either.
		MouseProfile wheel = new MouseProfile { Name = "PEAK", Buttons = new Dictionary<string, KeyTarget> { ["Scroll"] = new KeyTarget { Key = "MACRO:W Jumpthrow" } } };
		Assert.True(ServicePlan.Engine(wheel, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false).IsOff);
		// One macro button and the hook is needed again.
		Assert.False(ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false).IsOff);
	}

	[Fact]
	public void AntiCheatOnlyBlocksAnAntiCheatGameInFront()
	{
		// On the desktop a profile picked by hand is not blocked, even if it is named after an anti-cheat game.
		Assert.Same(Cs2Macro, ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true).MacroMouse);
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: true, "CS2", suspended: false, pickedByHand: true));
	}

	[Fact]
	public void InAGameTheMacroButtonsAndSoftwareRemapsApply()
	{
		EngineInputs e = ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: false, "PEAK", suspended: false);
		Assert.Same(PeakMacro, e.Mouse);
		Assert.Same(PeakMacro, e.MacroMouse);
		Assert.True(e.InGame);
	}

	[Fact]
	public void TheMouseRunningTheProfileOnboardNeedsNoSoftwareRemap()
	{
		EngineInputs e = ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false);
		Assert.Null(e.Mouse);
		Assert.Same(PeakMacro, e.MacroMouse);
	}

	[Fact]
	public void AntiCheatTurnsEverythingOffInAntiCheatGames()
	{
		EngineInputs e = ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: false, "CS2", suspended: false);
		Assert.Equal(EngineInputs.Off, e);
		// An anti-cheat game's profile used in a game without anti-cheat is that game's business.
		Assert.False(ServicePlan.Engine(Cs2, gameInFront: true, mouseOnboard: false, "PEAK", suspended: false, foregroundExe: "PEAK.exe").IsOff);
		Assert.False(ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false, foregroundExe: "PEAK.exe").IsOff);
		// No hook at all, even with macros allowed everywhere and a profile picked by hand.
		Assert.True(ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: true, "CS2", suspended: false, pickedByHand: true, foregroundExe: "cs2.exe", macrosEverywhere: true).IsOff);
		Assert.True(ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: false, "CS2", suspended: false, pickedByHand: true, foregroundExe: "cs2.exe", macrosEverywhere: true).IsOff);
	}

	[Fact]
	public void AGameMarkedAsAntiCheatIsBlockedWhileItIsInFront()
	{
		Assert.True(ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: false, "PEAK", suspended: false,
			pickedByHand: true, foregroundExe: "PEAK.exe", macrosEverywhere: true, ruleHasAntiCheat: true).IsOff);
		Assert.False(ServicePlan.BlockedByAntiCheat(gameInFront: false, "PEAK", "chrome.exe", ruleHasAntiCheat: true));
		// Not marked never lifts the protection of a game LiteSynapse knows.
		Assert.True(ServicePlan.BlockedByAntiCheat(gameInFront: true, "CS2", "cs2.exe", ruleHasAntiCheat: false));
	}

	[Fact]
	public void TheLastGameIsReadFromTheLiveSlots()
	{
		List<GameRule> games = new List<GameRule>
		{
			new GameRule { Profile = "CS2", Exes = new List<string> { "cs2.exe" } },
			new GameRule { Profile = "PEAK" }
		};
		Dictionary<string, string> Slots(string one, string two) => new Dictionary<string, string> { ["1"] = one, ["2"] = two, ["3"] = "CS2" };
		Assert.Equal("CS2", ServicePlan.LastLiveGame(Slots("CS2", "desktop"), games, "desktop"));
		Assert.Equal("CS2", ServicePlan.LastLiveGame(Slots("desktop", "CS2"), games, "desktop"));
		// The desktop profile itself, a profile whose game has no program, and the user's own slots do not count.
		Assert.Null(ServicePlan.LastLiveGame(Slots("CS2", "PEAK"), games, "CS2"));
		Assert.Null(ServicePlan.LastLiveGame(new Dictionary<string, string> { ["3"] = "CS2" }, games, "desktop"));
	}

	[Fact]
	public void AntiCheatLeavesOtherGamesAlone()
	{
		EngineInputs e = ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: false, "PEAK", suspended: false);
		Assert.Same(PeakMacro, e.MacroMouse);
		Assert.True(e.InGame);
	}

	[Fact]
	public void SleepOrLockRemovesTheHook()
	{
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: false, "CS2", suspended: true));
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: false, "PEAK", suspended: true));
	}

	[Fact]
	public void AntiCheatFollowsTheAntiCheatProgramWhateverItsProfile()
	{
		MouseProfile renamed = WithMacroButton("CS2 Premier");
		// The CS2 profile was renamed: cs2.exe in front is still protected.
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(renamed, gameInFront: true, mouseOnboard: true, "CS2 Premier", suspended: false, foregroundExe: "cs2.exe"));
		// cs2.exe is not linked at all and a profile with a macro button was picked by hand.
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(PeakMacro, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true, foregroundExe: "CS2.EXE"));
		Assert.True(ServicePlan.BlockedByAntiCheat(gameInFront: false, null, "VALORANT-Win64-Shipping.exe"));
		// Another program in front: nothing changes.
		Assert.Same(PeakMacro, ServicePlan.Engine(PeakMacro, gameInFront: false, mouseOnboard: true, null, suspended: false, pickedByHand: true, foregroundExe: "SomeIndieGame.exe").MacroMouse);
		Assert.Same(PeakMacro, ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: true, "PEAK", suspended: false, foregroundExe: "PEAK.exe").MacroMouse);
	}

	[Fact]
	public void APickedProfileKeepsItsButtonsInTheDesktopsOwnPrograms()
	{
		// Picked by hand, a browser or a text editor in front: the mouse's buttons keep the profile, macro
		// buttons included, as they always did. Nothing a keyboard sends can run a macro there any more.
		foreach (string exe in new[] { "chrome.exe", "C:\\Windows\\explorer.exe", "Discord.exe", "NOTEPAD.EXE", "LiteSynapse.exe" })
		{
			EngineInputs e = ServicePlan.Engine(PeakMacro, gameInFront: false, mouseOnboard: false, null,
				suspended: false, pickedByHand: true, foregroundExe: exe);
			Assert.Same(PeakMacro, e.Mouse);
			Assert.Same(PeakMacro, e.MacroMouse);
			Assert.False(e.LinkedGame);
		}
		// A linked game in front is a game whatever its name, and it is the only time the GC is held.
		EngineInputs game = ServicePlan.Engine(PeakMacro, gameInFront: true, mouseOnboard: false, "PEAK",
			suspended: false, foregroundExe: "PEAK.exe");
		Assert.Same(PeakMacro, game.MacroMouse);
		Assert.True(game.LinkedGame);
	}

	[Fact]
	public void RunMacrosAnywhereArmsOnTheDesktopAndInWorkApps()
	{
		// Off (default): on the desktop with nothing picked, the engine is off.
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(PeakMacro, gameInFront: false, mouseOnboard: false, null,
			suspended: false, pickedByHand: false, foregroundExe: "EXCEL.EXE", macrosEverywhere: false));
		// On: the profile's macro buttons are armed in a work app, even in auto mode with no game.
		EngineInputs work = ServicePlan.Engine(PeakMacro, gameInFront: false, mouseOnboard: false, null,
			suspended: false, pickedByHand: false, foregroundExe: "EXCEL.EXE", macrosEverywhere: true);
		Assert.Same(PeakMacro, work.MacroMouse);
		Assert.False(work.LinkedGame);
	}

	[Fact]
	public void RunMacrosAnywhereStillLetsAntiCheatBlockAForegroundGame()
	{
		// CS2 is the FRONT window: blocked even with "run macros anywhere".
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(Cs2Macro, gameInFront: true, mouseOnboard: false, "CS2",
			suspended: false, foregroundExe: "cs2.exe", macrosEverywhere: true));
		// CS2 only in the BACKGROUND (a work app is front): not blocked, so the macros arm.
		EngineInputs bg = ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: false, null,
			suspended: false, foregroundExe: "WINWORD.EXE", macrosEverywhere: true);
		Assert.Same(Cs2Macro, bg.MacroMouse);
		// Sleeping/locked still wins over everything.
		Assert.Equal(EngineInputs.Off, ServicePlan.Engine(Cs2Macro, gameInFront: false, mouseOnboard: false, null,
			suspended: true, foregroundExe: "WINWORD.EXE", macrosEverywhere: true));
	}

	[Fact]
	public void BlockedOnlyWhenAnAntiCheatGameIsInFront()
	{
		Assert.True(ServicePlan.BlockedByAntiCheat(gameInFront: true, "Valorant", null));
		Assert.False(ServicePlan.BlockedByAntiCheat(gameInFront: false, "Valorant", null));
		Assert.False(ServicePlan.BlockedByAntiCheat(gameInFront: true, "PEAK", "PEAK.exe"));
	}

	[Fact]
	public void OnlyLeavingAGameWaitsBeforeTheMouseFollows()
	{
		Assert.Equal(ServicePlan.RestoreDelayMs, ServicePlan.MouseDelay(wasGame: true, nowGame: false, debounce: true));
		Assert.Equal(0, ServicePlan.MouseDelay(wasGame: false, nowGame: true, debounce: true));
		Assert.Equal(0, ServicePlan.MouseDelay(wasGame: true, nowGame: true, debounce: true));
		Assert.Equal(0, ServicePlan.MouseDelay(wasGame: false, nowGame: false, debounce: true));
		// A choice made in the UI is applied right away.
		Assert.Equal(0, ServicePlan.MouseDelay(wasGame: true, nowGame: false, debounce: false));
		Assert.InRange(ServicePlan.RestoreDelayMs, 2500, 3500);
	}

	[Theory]
	[InlineData("explorer.exe", true)]
	[InlineData("EXPLORER.EXE", true)]
	[InlineData("ShellExperienceHost.exe", true)]
	[InlineData("SearchHost.exe", true)]
	[InlineData("LiteSynapse.exe", true)]
	[InlineData("MyLiteSynapse.exe", true)]
	[InlineData("cs2.exe", false)]
	[InlineData("FireProject.exe", false)]
	[InlineData("", true)]
	[InlineData(null, true)]
	public void ShellHostsAndLiteSynapseAreNeverTheRunningGame(string exe, bool expected)
	{
		Assert.Equal(expected, ServicePlan.IsShellOrSelf(exe, "MyLiteSynapse.exe"));
	}

	[Fact]
	public void AntiCheatProfilesMatchTheContract()
	{
		string[] expected = new string[16]
		{
			"APEXLEGENDS", "BF", "Call of Duty", "CS2", "fortnite", "h1z1", "Halo", "MarvelRivals", "new world", "PUBG",
			"rogue", "rust", "splitgate", "SIEGE", "Tarky", "Valorant"
		};
		foreach (string p in expected)
		{
			Assert.True(AntiCheat.IsProtected(p), p);
		}
		Assert.False(AntiCheat.IsProtected("PEAK"));
		Assert.False(AntiCheat.IsProtected("Valorant (1)"));
	}
}
