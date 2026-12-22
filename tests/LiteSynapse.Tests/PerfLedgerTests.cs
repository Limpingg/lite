using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace LiteSynapse.Tests;

// The Performance tab has to say, for every row, whether the change went through. These are the rules for the
// rows Windows will not describe afterwards, and for the ones that wait for a restart.
public class PerfLedgerTests
{
	private static readonly DateTime Boot = new DateTime(2026, 10, 10, 8, 0, 0, DateTimeKind.Utc);

	private static PerfLedger.Entry Set(bool on, int minutesAfterBoot)
	{
		return new PerfLedger.Entry { On = on, At = Boot.AddMinutes(minutesAfterBoot) };
	}

	[Fact]
	public void NothingOfOursOnRecordShowsWhatWindowsSaid()
	{
		Assert.Equal(("on", false, false), PerfLedger.Resolve("on", null, needsReboot: false, probeIsRunning: false, Boot));
		Assert.Equal(("unknown", false, false), PerfLedger.Resolve(null, null, false, false, Boot));
		Assert.Equal(("unknown", false, false), PerfLedger.Resolve("", null, true, true, Boot));
	}

	[Fact]
	public void ASettingWindowsCannotDescribeShowsWhatWeLastSet()
	{
		// TCP auto-tuning: netsh has no registry value to read. Before the ledger this row was blank forever.
		Assert.Equal(("off", true, false), PerfLedger.Resolve("unknown", Set(false, 30), false, false, Boot));
		Assert.Equal(("on", true, false), PerfLedger.Resolve(null, Set(true, -600), false, false, Boot));
	}

	[Fact]
	public void WhatWindowsSaysWinsOverAnOldRecord()
	{
		// Something else changed it since: the registry is the truth.
		Assert.Equal(("off", false, false), PerfLedger.Resolve("off", Set(true, 30), false, false, Boot));
		Assert.Equal(("part", false, false), PerfLedger.Resolve("part", Set(true, 30), false, false, Boot));
	}

	[Fact]
	public void ARestartSettingChangedThisBootWaitsForTheRestart()
	{
		// DEP: Windows reports the running policy, which is still the old one until the restart.
		Assert.Equal(("on", true, true), PerfLedger.Resolve("off", Set(true, 30), needsReboot: true, probeIsRunning: true, Boot));
		// Already running that way (it was set before as well): nothing to wait for.
		Assert.Equal(("on", false, false), PerfLedger.Resolve("on", Set(true, 30), true, true, Boot));
		// A registry setting that needs a restart: the registry already agrees, the effect waits.
		Assert.Equal(("on", false, true), PerfLedger.Resolve("on", Set(true, 30), true, false, Boot));
		// Dynamic tick: nothing can read it, so ours, waiting.
		Assert.Equal(("on", true, true), PerfLedger.Resolve("unknown", Set(true, 30), true, false, Boot));
		// The registry disagrees with what we set this boot: something changed it after us.
		Assert.Equal(("off", false, false), PerfLedger.Resolve("off", Set(true, 30), true, false, Boot));
	}

	[Fact]
	public void ARestartSettingFromAnEarlierBootIsJustReadAgain()
	{
		// Changed before this boot: the restart has happened, so what Windows reports now is the truth.
		Assert.Equal(("off", false, false), PerfLedger.Resolve("off", Set(true, -30), true, true, Boot));
		Assert.Equal(("on", true, false), PerfLedger.Resolve("unknown", Set(true, -30), true, false, Boot));
	}

	[Fact]
	public void TheLedgerSurvivesARoundTripAndAMissingOrBrokenFile()
	{
		string dir = Path.Combine(Path.GetTempPath(), "ls-ledger-" + Guid.NewGuid().ToString("N"));
		string file = Path.Combine(dir, "perf-applied.json");
		try
		{
			PerfLedger empty = PerfLedger.Load(file);
			Assert.Null(empty.Get("nagle"));
			empty.Set("nagle", true, Boot);
			empty.Set("telemetry", true, Boot, new Dictionary<string, string> { ["AllowTelemetry"] = "1", ["Enabled"] = null });
			empty.Set("DEP", false, Boot.AddHours(1));
			empty.Save();
			PerfLedger back = PerfLedger.Load(file);
			Assert.True(back.Get("nagle").On);
			Assert.Equal(Boot, back.Get("nagle").At);
			Assert.Null(back.Get("nagle").Before);
			Assert.Equal("1", back.Get("telemetry").Before["AllowTelemetry"]);
			Assert.Null(back.Get("telemetry").Before["Enabled"]);
			back.Remove("nagle");
			Assert.Null(back.Get("nagle"));
			// A file from before "Before" existed.
			File.WriteAllText(file, "{\"nagle\":{\"On\":true,\"At\":\"2026-10-10T08:00:00Z\"}}");
			Assert.True(PerfLedger.Load(file).Get("nagle").On);
			// Ids are matched without regard to case.
			Assert.False(back.Get("dep").On);
			File.WriteAllText(file, "{ not json");
			Assert.Null(PerfLedger.Load(file).Get("nagle"));
		}
		finally
		{
			try
			{
				Directory.Delete(dir, recursive: true);
			}
			catch
			{
			}
		}
	}

	[Fact]
	public void ABrokenLedgerFallsBackToTheSaveBeforeIt()
	{
		string dir = Path.Combine(Path.GetTempPath(), "ls-ledger-" + Guid.NewGuid().ToString("N"));
		string file = Path.Combine(dir, "perf-applied.json");
		try
		{
			PerfLedger ledger = PerfLedger.Load(file);
			ledger.Set("netthrottle", true, Boot, new Dictionary<string, string> { ["NetworkThrottlingIndex"] = "70" });
			ledger.Save();
			ledger.Set("nagle", true, Boot);
			ledger.Save();
			// What a power cut can leave.
			File.WriteAllBytes(file, new byte[64]);
			PerfLedger back = PerfLedger.Load(file);
			Assert.Equal("70", back.Get("NETTHROTTLE").Before["NetworkThrottlingIndex"]);
			// Read several times per scan: one copy of the bad file, not one per read.
			PerfLedger.Load(file);
			Assert.Single(Directory.GetFiles(dir, "*.corrupt*"));
			// The next save keeps the older values.
			back.Set("dep", true, Boot);
			back.Save();
			Assert.NotNull(PerfLedger.Load(file).Get("netthrottle").Before);
		}
		finally
		{
			if (Directory.Exists(dir))
			{
				Directory.Delete(dir, recursive: true);
			}
		}
	}

	[Fact]
	public void OnlyAChangeThatStillStandsIsMarkedAsOurs()
	{
		Assert.Equal(Boot, PerfLedger.ChangedAt(new PerfLedger.Entry { On = true, At = Boot }, changedTo: true, still: true));
		// Undone by another program, undone by LiteSynapse, never made.
		Assert.Null(PerfLedger.ChangedAt(new PerfLedger.Entry { On = true, At = Boot }, changedTo: true, still: false));
		Assert.Null(PerfLedger.ChangedAt(new PerfLedger.Entry { On = false, At = Boot }, changedTo: true, still: true));
		Assert.Null(PerfLedger.ChangedAt(null, changedTo: true, still: true));
		// A service LiteSynapse turned off.
		Assert.Equal(Boot, PerfLedger.ChangedAt(new PerfLedger.Entry { On = false, At = Boot }, changedTo: false, still: true));
	}

	private static Dictionary<string, string> CaptureOf(string id, Func<Tweaks.Reg, object> value)
	{
		return Tweaks.Capture(Tweaks.Find(id), (Tweaks.Reg r) => (true, value(r)));
	}

	private static string Undo(string id, Dictionary<string, string> was)
	{
		return Tweaks.Script(new[] { (id, false) }, Tweaks.UserScope, before: (string _) => was)
			+ Tweaks.Script(new[] { (id, false) }, Tweaks.MachineScope, before: (string _) => was);
	}

	[Fact]
	public void AnUndoPutsBackWhatThePcHad()
	{
		// Network throttling at a value of the user's own, where Windows' default is 10.
		Dictionary<string, string> was = CaptureOf("netthrottle", (Tweaks.Reg r) => 70);
		Assert.Contains("-Name 'NetworkThrottlingIndex' -PropertyType DWord -Value 70 ", Undo("netthrottle", was));
		Assert.Contains("-Value 10 ", Undo("netthrottle", null));
		// Not there before: removed again, not written with the default.
		was = CaptureOf("bgapps", (Tweaks.Reg r) => null);
		Assert.Contains("Remove-ItemProperty", Undo("bgapps", was));
		Assert.DoesNotContain("New-ItemProperty", Undo("bgapps", was));
		// Turning it on never uses the record.
		Assert.Equal(Tweaks.Script(new[] { ("netthrottle", true) }),
			Tweaks.Script(new[] { ("netthrottle", true) }, before: (string _) => new Dictionary<string, string> { ["NetworkThrottlingIndex"] = "70" }));
	}

	[Fact]
	public void GpuSchedulingIsWrittenOffWhenItHadNoValue()
	{
		// Removing the value would leave it to the driver, which may keep it on.
		string script = Undo("hags", CaptureOf("hags", (Tweaks.Reg r) => null));
		Assert.Contains("-Name 'HwSchMode' -PropertyType DWord -Value 1 ", script);
		Assert.DoesNotContain("Remove-ItemProperty", script);
	}

	[Fact]
	public void OnlyWhatCanBeGoneBackToIsRecorded()
	{
		// Already applied, by the user or another tool: there is nothing of LiteSynapse's to undo.
		Assert.Null(CaptureOf("bgapps", (Tweaks.Reg r) => 1));
		// Off always means the safe default for a security feature; one-way values and key lists are left alone.
		Assert.Null(CaptureOf("uac", (Tweaks.Reg r) => 1));
		Assert.Null(CaptureOf("pointerspeed", (Tweaks.Reg r) => "6"));
		Assert.Null(CaptureOf("windowed", (Tweaks.Reg r) => "SwapEffectUpgradeEnable=0;"));
		// The outline dragging an older version set is repaired, not kept.
		Assert.False(CaptureOf("visualfx", (Tweaks.Reg r) => "0").ContainsKey("DragFullWindows"));
		// A value Windows would not let us read is not recorded as missing.
		Assert.Null(Tweaks.Capture(Tweaks.Find("bgapps"), (Tweaks.Reg r) => (false, null)));
	}

	[Theory]
	// Not a number, too large for the value, or one that would leave the setting applied: the catalog's 10.
	[InlineData("1; Remove-Item C:\\ -Recurse")]
	[InlineData("99999999999")]
	[InlineData("0xFFFFFFFF")]
	[InlineData("")]
	public void AnEditedRecordCannotSteerTheScript(string recorded)
	{
		string script = Undo("netthrottle", new Dictionary<string, string> { ["NetworkThrottlingIndex"] = recorded, ["Evil"] = "1" });
		Assert.Equal(Undo("netthrottle", null), script);
	}

	[Fact]
	public void UndoLeavesOffWhatWasOffBefore()
	{
		Assert.Contains("Animations($false)", Undo("visualfx", new Dictionary<string, string> { ["MinAnimate"] = "0", ["MenuShowDelay"] = "400" }));
		Assert.Contains("Animations($true)", Undo("visualfx", new Dictionary<string, string> { ["MinAnimate"] = "1", ["MenuShowDelay"] = "400" }));
		Assert.Contains("Animations($true)", Undo("visualfx", null));
		Assert.Contains("Acceleration($false)", Undo("accel", new Dictionary<string, string> { ["MouseSpeed"] = "0", ["MouseThreshold1"] = "6", ["MouseThreshold2"] = "10" }));
	}

	[Theory]
	[InlineData("desktop.ini", true)]
	[InlineData("Desktop.INI", true)]
	[InlineData("desktop.lnk", false)]
	public void WindowsOwnFolderFileIsNotAStartupProgram(string file, bool own)
	{
		Assert.Equal(own, SystemScanner.NotAProgram(file));
	}

	[Fact]
	public void ARestoredTextIsQuotedAndASecurityFeatureIgnoresTheRecord()
	{
		string script = Undo("visualfx", new Dictionary<string, string> { ["MenuShowDelay"] = "1'; calc; '" });
		Assert.Contains("-Value '1\u0027\u0027; calc; \u0027\u0027'", script);
		Assert.Contains("-Value '400'", Undo("visualfx", new Dictionary<string, string> { ["MenuShowDelay"] = "1\ncalc" }));
		Assert.Equal(Undo("uac", null), Undo("uac", new Dictionary<string, string> { ["EnableLUA"] = "0" }));
	}

	[Fact]
	public void OnlyCatalogIdsInAResultFileCount()
	{
		HashSet<string> ids = Tweaks.ReadResult("\uFEFFnagle\r\nDEP\n\n  hibernate  \nnot-a-setting\n; rm -rf\n");
		Assert.Equal(new[] { "dep", "hibernate", "nagle" }, ids.OrderBy((string x) => x).ToArray());
		Assert.Empty(Tweaks.ReadResult(null));
		Assert.Empty(Tweaks.ReadResult(""));
	}

	[Fact]
	public void TheScriptReportsEachSettingOnlyWhenEveryStepOfItSucceeded()
	{
		string script = Tweaks.Script(new[] { ("nagle", true), ("hibernate", true) }, Tweaks.MachineScope, "C:\\r.txt");
		Assert.Contains("$okIds = @()", script);
		Assert.Contains("if ($failed -eq $step) { $okIds += 'nagle' }", script);
		Assert.Contains("if ($failed -eq $step) { $okIds += 'hibernate' }", script);
		// The marker comes after the setting's own steps, so a failing step is counted before the check.
		Assert.True(script.IndexOf("powercfg.exe /hibernate off", StringComparison.Ordinal)
			< script.IndexOf("$okIds += 'hibernate'", StringComparison.Ordinal));
		Assert.Contains("Set-Content -LiteralPath 'C:\\r.txt'", script);
		// Without a result file nothing changes from before.
		Assert.DoesNotContain("$okIds", Tweaks.Script(new[] { ("nagle", true) }, Tweaks.MachineScope));
	}

	[Fact]
	public void EverySettingNamesTheThingItSwitchesWithoutADirection()
	{
		foreach (Tweaks.Tweak t in Tweaks.Catalog)
		{
			Assert.False(string.IsNullOrWhiteSpace(t.Thing), t.Id + " has no thing name");
			// "Pointer acceleration off" as a thing would make "ON" read as "off is on".
			Assert.False(t.Thing.EndsWith(" off", StringComparison.OrdinalIgnoreCase), t.Id + ": " + t.Thing);
			Assert.False(t.Thing.EndsWith(" on", StringComparison.OrdinalIgnoreCase), t.Id + ": " + t.Thing);
			Assert.False(t.Thing.StartsWith("No ", StringComparison.Ordinal), t.Id + ": " + t.Thing);
			Assert.False(t.Thing.StartsWith("Stop ", StringComparison.Ordinal), t.Id + ": " + t.Thing);
		}
		// A title that says "off" names a thing that helps when off, and "on" one that helps when on.
		foreach (Tweaks.Tweak t in Tweaks.Catalog)
		{
			if (t.Title.EndsWith(" off", StringComparison.Ordinal))
			{
				Assert.False(t.PerfOn, t.Id);
			}
			if (t.Title.EndsWith(" on", StringComparison.Ordinal))
			{
				Assert.True(t.PerfOn, t.Id);
			}
		}
	}

	[Fact]
	public void TheBiggestElevatedScriptStillStarts()
	{
		// -EncodedCommand carries the script as base64 of UTF-16 on the command line, which Windows caps at
		// 32,767 characters. A selection of everything came to 87,000 and Process.Start refused it, so nothing
		// was applied. A script that big now goes through a file, behind a short loader that checks its hash.
		string script = SystemScanner.Combine(
			ServiceCatalog.Script(ServiceCatalog.All.Select((ServiceCatalog.Row r) => (r.Service, false)).ToList()),
			Tweaks.Script(Tweaks.Catalog.Select((Tweaks.Tweak t) => (t.Id, true)).ToList(), Tweaks.MachineScope,
				"C:\\Users\\someone\\AppData\\Local\\Programs\\LiteSynapse\\data\\perf-result-0123456789abcdef.txt"));
		Assert.True(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)).Length > RazerLeftovers.MaxEncoded);
		(string encoded, string file) = RazerLeftovers.Command(script);
		try
		{
			Assert.NotNull(file);
			Assert.True(encoded.Length < 32000, $"the command line is {encoded.Length} characters");
			// The file holds exactly the script, without a byte-order mark, and the loader carries its hash.
			byte[] bytes = File.ReadAllBytes(file);
			Assert.NotEqual(0xEF, bytes[0]);
			Assert.Equal(script, Encoding.UTF8.GetString(bytes));
			string loader = Encoding.Unicode.GetString(Convert.FromBase64String(encoded));
			Assert.Contains(RazerLeftovers.Sha256(script), loader);
			Assert.Contains("exit " + RazerLeftovers.Tampered, loader);
			// It runs the text it checked, not the file a second time.
			Assert.Contains(". ([scriptblock]::Create($s))", loader);
			Assert.Equal(1, loader.Split("ReadAllText").Length - 1);
		}
		finally
		{
			if (file != null)
			{
				File.Delete(file);
			}
		}
		// Either way progress records are switched off first: they cost time and filled the log as CLIXML.
		Assert.StartsWith(RazerLeftovers.Quiet, Encoding.Unicode.GetString(Convert.FromBase64String(encoded)));
		// A small script stays on the command line and writes nothing.
		(string small, string none) = RazerLeftovers.Command("$failed = 0\nexit $failed\n");
		Assert.Null(none);
		Assert.Equal(RazerLeftovers.Quiet + "$failed = 0\nexit $failed\n", Encoding.Unicode.GetString(Convert.FromBase64String(small)));
	}

	[Fact]
	public void ProgressOnlyStderrIsNotLoggedButErrorsAre()
	{
		const string progress = "#< CLIXML\n<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\"><Obj S=\"progress\" RefId=\"0\"><TN RefId=\"0\"><T>System.Management.Automation.PSCustomObject</T></TN><MS><I64 N=\"SourceId\">1</I64><PR N=\"Record\"><AV>Preparing modules for first use.</AV></PR></MS></Obj></Objs>";
		Assert.True(RazerLeftovers.OnlyProgress(progress));
		Assert.False(RazerLeftovers.OnlyProgress(progress.Replace("</Objs>", "<S S=\"Error\">Access is denied</S></Objs>")));
		Assert.False(RazerLeftovers.OnlyProgress("Get-CimInstance : Access denied"));
		Assert.False(RazerLeftovers.OnlyProgress(""));
	}

	[Fact]
	public void TheLoaderHashMatchesWhatPowerShellComputes()
	{
		// [BitConverter]::ToString(SHA256(UTF8 bytes)).Replace('-','') is upper-case hex, as is Convert.ToHexString.
		Assert.Equal("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855", RazerLeftovers.Sha256(""));
		Assert.Equal(64, RazerLeftovers.Sha256("$failed = 0\n").Length);
	}
}
