using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

// Every row on the Performance tab says whether the thing is ON or OFF and whether that is HELPING or HURTING.
// These pin the rules, because getting one backwards is exactly the confusion the layout exists to remove.
public class PerfModelTests
{
	[Theory]
	// "Pointer acceleration" helps when OFF: the setting applied ("on") means acceleration is off.
	[InlineData("on", false, "off")]
	[InlineData("off", false, "on")]
	// "Game Mode" helps when ON: applied means on.
	[InlineData("on", true, "on")]
	[InlineData("off", true, "off")]
	[InlineData("part", false, "part")]
	[InlineData("other", true, "other")]
	[InlineData("unknown", true, "unknown")]
	[InlineData(null, true, "unknown")]
	public void ASettingsStateBecomesTheStateOfTheThing(string tweakState, bool perfOn, string thing)
	{
		Assert.Equal(thing, PerfModel.ThingState(tweakState, perfOn));
	}

	[Theory]
	[InlineData("off", false, Tweaks.Safe, PerfModel.Helping)]
	[InlineData("on", false, Tweaks.Safe, PerfModel.Hurting)]
	[InlineData("on", true, Tweaks.Caution, PerfModel.Helping)]
	[InlineData("off", true, Tweaks.Caution, PerfModel.Hurting)]
	// A security feature left on is a safe default, not "hurting": turning it off is a trade-off, not a fix.
	[InlineData("on", false, Tweaks.Risky, PerfModel.SafeDefault)]
	[InlineData("off", false, Tweaks.Risky, PerfModel.Helping)]
	// One Windows needs on (Event Log): off is the bad side, not a safe default.
	[InlineData("off", true, Tweaks.Risky, PerfModel.Hurting)]
	[InlineData("on", true, Tweaks.Risky, PerfModel.Helping)]
	[InlineData("part", false, Tweaks.Safe, PerfModel.Hurting)]
	[InlineData("unknown", false, Tweaks.Safe, PerfModel.Unknown)]
	[InlineData("other", false, Tweaks.Safe, PerfModel.Unknown)]
	public void TheVerdictFollowsTheSideThatHelps(string state, bool helpsWhenOn, string risk, string verdict)
	{
		Assert.Equal(verdict, PerfModel.Verdict(state, helpsWhenOn, risk));
	}

	[Theory]
	// The user's choice: only the side that costs something is neutral.
	[InlineData("on", Tweaks.Caution, PerfModel.Choice, PerfModel.Choice)]
	[InlineData("part", Tweaks.Caution, PerfModel.Choice, PerfModel.Choice)]
	[InlineData("off", Tweaks.Caution, PerfModel.Choice, PerfModel.Helping)]
	// Either is fine: both sides are.
	[InlineData("on", Tweaks.Safe, PerfModel.Either, PerfModel.Either)]
	[InlineData("off", Tweaks.Safe, PerfModel.Either, PerfModel.Either)]
	// A security feature that is on stays a safe default, and what cannot be read stays unknown.
	[InlineData("on", Tweaks.Risky, PerfModel.Either, PerfModel.SafeDefault)]
	[InlineData("other", Tweaks.Safe, PerfModel.Either, PerfModel.Unknown)]
	[InlineData("unknown", Tweaks.Caution, PerfModel.Choice, PerfModel.Unknown)]
	public void ANeutralRowIsNotCalledHurting(string state, string risk, string neutral, string verdict)
	{
		Assert.Equal(verdict, PerfModel.Verdict(state, helpsWhenOn: false, risk, neutral));
	}

	[Theory]
	[InlineData(false, true, Tweaks.Caution, PerfModel.Choice)]
	[InlineData(false, true, Tweaks.Safe, "")]
	[InlineData(false, true, Tweaks.Risky, "")]
	// It cannot be switched here, so there is no choice to make: it counts as hurting.
	[InlineData(false, false, Tweaks.Caution, "")]
	[InlineData(true, true, Tweaks.Caution, PerfModel.Either)]
	[InlineData(true, false, Tweaks.Safe, PerfModel.Either)]
	public void WhichRowsAreNeutral(bool either, bool can, string risk, string neutral)
	{
		Assert.Equal(neutral, PerfModel.NeutralFor(either, can, risk));
	}

	[Theory]
	[InlineData("manual", false, false, false, false, true)]
	[InlineData("manual", true, false, false, false, false)]
	[InlineData("auto", false, false, false, false, false)]
	[InlineData("disabled", false, false, false, false, false)]
	// Windows would not say what is running.
	[InlineData("manual", null, false, false, false, false)]
	// One that should stay on is judged as usual.
	[InlineData("manual", false, true, false, false, false)]
	// A per-user template: only its instances say whether it runs.
	[InlineData("manual", false, false, true, false, false)]
	[InlineData("manual", false, false, true, true, true)]
	public void AServiceThatOnlyStartsWhenAskedIsIdle(string state, bool? running, bool keepOn, bool perUser, bool hasInstance, bool idle)
	{
		Assert.Equal(idle, PerfModel.IsIdle(state, running, keepOn, perUser, hasInstance));
	}

	[Fact]
	public void TheCountsKeepChoicesApart()
	{
		Assert.Equal("12 hurting  ·  7 your choice  ·  5 helping", PerfModel.Counts(12, 7, 5));
		Assert.Equal("5 helping", PerfModel.Counts(0, 0, 5));
		Assert.Equal("", PerfModel.Counts(0, 0, 0));
	}

	[Fact]
	public void EveryVerdictSaysWhatAFlipToItDoes()
	{
		string[] verdicts = { PerfModel.Helping, PerfModel.Hurting, PerfModel.Choice, PerfModel.Either, PerfModel.SafeDefault };
		Assert.Equal(verdicts.Length, verdicts.Select(PerfModel.Effect).Distinct().Count());
	}

	private static string ServiceEffect(string service, bool on, bool idle = false)
	{
		ServiceCatalog.Row row = ServiceCatalog.Find(service);
		return PerfModel.PendingEffect("svc:" + row.Service, row.KeepOn, row.Risk, PerfModel.NeutralFor(idle, can: true, row.Risk), on);
	}

	[Theory]
	[InlineData("Schedule")]
	[InlineData("EventLog")]
	[InlineData("EventSystem")]
	[InlineData("FontCache")]
	public void AServiceWindowsNeedsAsksBeforeItGoesOffAndNotWhenItComesBack(string service)
	{
		ServiceCatalog.Row row = ServiceCatalog.Find(service);
		Assert.True(PerfModel.GivesUpSafety(row.Risk, false));
		Assert.Equal("Windows needs this on - keep it on.", ServiceEffect(service, on: false));
		Assert.False(PerfModel.GivesUpSafety(row.Risk, true));
		Assert.Equal("that puts the safe default back.", ServiceEffect(service, on: true));
		Assert.Equal(PerfModel.Hurting, PerfModel.Verdict("off", row.KeepOn, row.Risk));
	}

	[Fact]
	public void SecurityFeaturesAskOnlyWhenTurnedOff()
	{
		Assert.True(PerfModel.GivesUpSafety(Tweaks.Risky, false));
		Assert.False(PerfModel.GivesUpSafety(Tweaks.Risky, true));
		Assert.False(PerfModel.GivesUpSafety(Tweaks.Risky, null));
		Assert.False(PerfModel.GivesUpSafety(Tweaks.Caution, false));
		Assert.Equal("that helps performance.", ServiceEffect("mpssvc", on: false));
		Assert.Equal("that puts the safe default back.", ServiceEffect("mpssvc", on: true));
		// "OFF is what gives it up" has to hold for every risky setting.
		Assert.All(Tweaks.Catalog.Where((Tweaks.Tweak t) => t.Risk == Tweaks.Risky), (Tweaks.Tweak t) => Assert.False(t.PerfOn, t.Id));
	}

	[Fact]
	public void TurningAnIdleServiceOffIsNotCalledFine()
	{
		const string feature = "no speed gain right now, and it turns a feature off - read the row first.";
		Assert.Equal(feature, ServiceEffect("WbioSrvc", on: false, idle: true));
		// Windows Update, not running just now.
		Assert.Equal(feature, ServiceEffect("wuauserv", on: false, idle: true));
		Assert.Equal("no speed gain right now.", ServiceEffect("Fax", on: false, idle: true));
		// Only services: other rows where neither side matters keep their wording.
		Assert.Equal("either side is fine.",
			PerfModel.PendingEffect("tweak:powerplan", true, Tweaks.Safe, PerfModel.Either, false));
	}

	[Fact]
	public void AOneWaySwitchIsNeverOfferedTheOtherSide()
	{
		bool? want = PerfModel.NextWant(current: null, want: null, helpsWhenOn: false, oneWay: true);
		Assert.Equal(false, want);
		Assert.Null(PerfModel.NextWant(null, want, false, oneWay: true));
	}

	[Theory]
	[InlineData("disabled", "off")]
	[InlineData("absent", "off")]
	[InlineData("manual", "on")]
	[InlineData("auto", "on")]
	[InlineData("running", "on")]
	[InlineData("ready", "on")]
	[InlineData("on", "on")]
	[InlineData("off", "off")]
	[InlineData("", "unknown")]
	[InlineData(null, "unknown")]
	public void AServiceIsOnUnlessItIsDisabled(string scan, string state)
	{
		Assert.Equal(state, PerfModel.ServiceState(scan));
	}

	[Fact]
	public void ApplyingASettingPutsTheThingOnTheWantedSide()
	{
		// Want acceleration OFF (helps when off): apply the setting.
		Assert.True(PerfModel.TweakOn(wantThingOn: false, perfOn: false));
		// Want acceleration back ON: remove the setting.
		Assert.False(PerfModel.TweakOn(wantThingOn: true, perfOn: false));
		// Want Game Mode ON (helps when on): apply.
		Assert.True(PerfModel.TweakOn(true, true));
		Assert.False(PerfModel.TweakOn(false, true));
	}

	[Fact]
	public void AKnownSwitchFlipsAndFlipsBack()
	{
		bool? want = PerfModel.NextWant(current: true, want: null, helpsWhenOn: false);
		Assert.Equal(false, want);
		Assert.True(PerfModel.IsChange(true, want));
		want = PerfModel.NextWant(true, want, false);
		Assert.Null(want);
		Assert.False(PerfModel.IsChange(true, want));
	}

	[Fact]
	public void AnUnknownSwitchGoesToTheHelpingSideFirst()
	{
		bool? want = PerfModel.NextWant(current: null, want: null, helpsWhenOn: false);
		Assert.Equal(false, want);
		want = PerfModel.NextWant(null, want, false);
		Assert.Equal(true, want);
		want = PerfModel.NextWant(null, want, false);
		Assert.Null(want);
		// Any side is a change when the current one is not known.
		Assert.True(PerfModel.IsChange(null, true));
		Assert.True(PerfModel.IsChange(null, false));
		Assert.False(PerfModel.IsChange(null, null));
	}

	[Theory]
	[InlineData("ProcessLasso", "C:\\Program Files\\Process Lasso\\ProcessLasso.exe", true)]
	[InlineData("ProcessGovernor", "", true)]
	[InlineData("Bitsum something", "", true)]
	[InlineData("LiteSynapse", "C:\\x\\LiteSynapse.exe", true)]
	[InlineData("MSI Afterburner", "C:\\Program Files (x86)\\MSI Afterburner\\MSIAfterburner.exe", true)]
	[InlineData("RTSS", "C:\\Program Files (x86)\\RivaTuner Statistics Server\\RTSS.exe", true)]
	[InlineData("goxlr-launcher.exe - Shortcut", "C:\\Users\\admin\\AppData\\Roaming\\...\\goxlr-launcher.exe", true)]
	[InlineData("Steam", "C:\\Program Files (x86)\\Steam\\steam.exe", false)]
	[InlineData("Discord", "", false)]
	[InlineData(null, null, false)]
	public void ToolsThatHelpGamesAreHelpingWhenOn(string name, string path, bool helps)
	{
		Assert.Equal(helps, PerfModel.HelpsAtSignIn(name, path));
	}

	[Fact]
	public void LabelsSayItPlainly()
	{
		Assert.Equal("ON", PerfModel.StateLabel("on"));
		Assert.Equal("OFF", PerfModel.StateLabel("off"));
		Assert.Equal("HELPING", PerfModel.VerdictLabel(PerfModel.Helping));
		Assert.Equal("HURTING", PerfModel.VerdictLabel(PerfModel.Hurting));
		Assert.Equal("SAFE DEFAULT", PerfModel.VerdictLabel(PerfModel.SafeDefault));
		Assert.Equal("YOUR CHOICE", PerfModel.VerdictLabel(PerfModel.Choice));
		Assert.Equal("EITHER IS FINE", PerfModel.VerdictLabel(PerfModel.Either));
		Assert.Equal("CAN'T TELL", PerfModel.VerdictLabel(PerfModel.Unknown));
	}

	[Fact]
	public void EveryWindowsSettingReadsAsHelpingOnceApplied()
	{
		// Whatever the setting, applying it must land the thing on its helping side - otherwise FIX ALL would
		// flip a row and it would still read HURTING afterwards.
		foreach (Tweaks.Tweak t in Tweaks.Catalog)
		{
			string thing = PerfModel.ThingState("on", t.PerfOn);
			Assert.Equal(PerfModel.Helping, PerfModel.Verdict(thing, t.PerfOn, t.Risk));
			string back = PerfModel.ThingState("off", t.PerfOn);
			Assert.NotEqual(PerfModel.Helping, PerfModel.Verdict(back, t.PerfOn, t.Risk));
			// And the switch to that side applies it.
			Assert.True(PerfModel.TweakOn(PerfModel.AsBool(thing).Value, t.PerfOn), t.Id);
		}
	}

	[Theory]
	// This account's own program: FIX ALL may turn it off.
	[InlineData(false, false, false, false, Tweaks.Safe, PerfModel.Hurting)]
	// One that starts for every account may be a driver's helper: the user's choice.
	[InlineData(false, false, false, true, Tweaks.Caution, PerfModel.Choice)]
	[InlineData(false, false, true, true, Tweaks.Caution, PerfModel.Choice)]
	[InlineData(true, false, false, true, Tweaks.Risky, PerfModel.SafeDefault)]
	public void AProgramForEveryAccountIsTheUsersChoice(bool security, bool helps, bool flagged, bool everyone, string risk, string verdict)
	{
		Assert.Equal(risk, PerfModel.StartupRisk(security, helps, flagged, everyone));
		Assert.Equal(verdict, PerfModel.Verdict("on", helps, risk, everyone ? PerfModel.NeutralFor(false, can: true, risk) : ""));
	}

	[Fact]
	public void AHelpingProgramStaysSafeToTurnBackOn()
	{
		Assert.Equal(Tweaks.Safe, PerfModel.StartupRisk(security: false, helps: true, flagged: false, choice: true));
	}

	[Theory]
	[InlineData("OneDrive", true)]
	[InlineData("GoogleDriveFS", true)]
	[InlineData("Discord", false)]
	public void FileSyncIsTheUsersChoice(string name, bool syncs)
	{
		Assert.Equal(syncs, PerfModel.SyncsFiles(name, ""));
		Assert.Equal(syncs ? Tweaks.Caution : Tweaks.Safe, PerfModel.StartupRisk(false, false, false, choice: syncs));
	}

	[Fact]
	public void FixAllLeavesThePointerAlone()
	{
		Assert.Equal(PerfModel.Choice, PerfModel.NeutralFor(either: false, can: true, Tweaks.Find("accel").Risk));
		Assert.Equal(Tweaks.Caution, Tweaks.Find("pointerspeed").Risk);
	}
}
