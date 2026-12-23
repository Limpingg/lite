using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace LiteSynapse.Tests;

// LiteSynapse does not open, read or write the BlackWidow keyboard (USB 1532:0235) any more, and does nothing when
// it is plugged in or out. The one part that still knows it is the rescue code for Razer devices that Windows no
// longer starts (RazerLeftovers.cs and the two scripts it runs), which is kept as it was.
public class NoKeyboardDeviceTests
{
	private static string SourceDir => Path.Combine(TestData.RepoRoot(), "src", "LiteSynapse", "LiteSynapse");

	// Every source file of the app and of the UI stress test, without the rescue code.
	private static IEnumerable<string> Sources()
	{
		string[] app = Directory.GetFiles(SourceDir, "*.cs", SearchOption.AllDirectories);
		string[] stress = Directory.GetFiles(Path.Combine(TestData.RepoRoot(), "tests", "UiStress"), "*.cs", SearchOption.AllDirectories);
		// More than a handful, or the folder is the wrong one and the checks below would pass on nothing.
		Assert.True(app.Length > 60, app.Length + " source files");
		Assert.Contains(app, (string f) => Path.GetFileName(f) == "RazerLeftovers.cs");
		Assert.Contains(app, (string f) => Path.GetFileName(f) == "Service.cs");
		return app.Concat(stress).Where((string f) => Path.GetFileName(f) != "RazerLeftovers.cs" &&
			!f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));
	}

	private static List<string> Hits(string pattern)
	{
		Regex re = new Regex(pattern, RegexOptions.IgnoreCase);
		List<string> hits = new List<string>();
		foreach (string file in Sources())
		{
			string[] lines = File.ReadAllLines(file);
			for (int i = 0; i < lines.Length; i++)
			{
				if (re.IsMatch(lines[i]))
				{
					hits.Add(Path.GetFileName(file) + ":" + (i + 1) + ": " + lines[i].Trim());
				}
			}
		}
		return hits;
	}

	[Fact]
	public void Nothing_outside_the_rescue_code_names_the_keyboards_usb_id()
	{
		// PID_0235 in a device path, 0x0235 or 0x235 as a number, RzDev_0235 as a driver, or the digits alone.
		Assert.Empty(Hits(@"0235|0x0*235\b"));
		// The rescue code does, as before.
		Assert.Contains("PID_0235", File.ReadAllText(Path.Combine(SourceDir, "RazerLeftovers.cs")));
	}

	[Fact]
	public void The_keyboards_name_is_left_in_the_rescue_text_and_two_notes_on_old_data_only()
	{
		List<string> hits = Hits("blackwidow");
		// The text of FIX DEAD RAZER DEVICES on the Performance page (kept word for word), the note on what data
		// version 3 removes, and the note on the tab number that is not used any more.
		Assert.Equal(new[] { "DataMigrations.cs", "PerfPage.cs", "TabOrder.cs" }, hits.Select((string h) => h.Split(':')[0]).Distinct().OrderBy((string f) => f, StringComparer.Ordinal));
		Assert.Equal(3, hits.Count);
		Assert.Contains(hits, (string h) => h.StartsWith("PerfPage.cs:") && h.Contains("For a Naga or BlackWidow Lite that Windows no longer starts"));
	}

	[Fact]
	public void The_keyboards_classes_and_settings_are_gone_from_the_code()
	{
		Assert.False(File.Exists(Path.Combine(SourceDir, "KbProfile.cs")));
		Assert.False(File.Exists(Path.Combine(SourceDir, "KbLighting.cs")));
		Assert.Empty(Hits(@"\b(KbProfile|KbLighting|KeyboardPid|ActiveKeyboard|SelectKeyboard|SyncKeyboard|RequestKeyboard|ApplyKbLighting|ApplyKbBrightness|SetGameKeyboard\w*|SnapTap|BindKeys|RazerDevices\.(Keyboard|Both))\b"));
		// The old field names appear only where the data migration reads them out of old files, as text, where the
		// importer tells a keyboard profile exported by an older version from a mouse profile, and where the app's own
		// test checks that the loaded data has none left.
		List<string> fields = Hits(@"\b(DefaultKeyboard|GameKeyboardDefault|KeyboardProfile|MacroKeys)\b");
		Assert.Contains(fields, (string h) => h.StartsWith("DataMigrations.cs:"));
		Assert.All(fields, (string h) => Assert.True(h.StartsWith("DataMigrations.cs:") || (h.StartsWith("Importer.cs:") && h.Contains("ContainsKey(\"MacroKeys\")"))
			|| (h.StartsWith("UiTests.cs:") && h.Contains("no keyboard profile is left")), h));
		// None of the stored classes has a keyboard field: nothing can write one into a file again.
		foreach (Type t in new[] { typeof(ProfileStore), typeof(MouseProfile), typeof(GameRule), typeof(AppSettings), typeof(KeyTarget), typeof(Macro), typeof(MacroStep), typeof(UiPrefs) })
		{
			Assert.DoesNotContain(t.GetProperties(), (System.Reflection.PropertyInfo p) => p.Name.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Kb", StringComparison.Ordinal));
		}
	}

	// Plugging the keyboard in or out, or restarting the devices, concerns the Naga alone.
	[Fact]
	public void Device_events_and_the_device_restart_are_for_the_mouse_only()
	{
		Assert.Equal(RazerDevices.Mouse, DeviceTuning.WhichDevice(@"\\?\HID#VID_1532&PID_008D&MI_00#8&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
		Assert.Equal(RazerDevices.None, DeviceTuning.WhichDevice(@"\\?\HID#VID_1532&PID_0235&MI_00#8&1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
		Assert.Equal(RazerDevices.None, DeviceTuning.WhichDevice(@"\\?\USB#VID_1532&PID_0235#5&1&0&1#{a5dcbf10-6530-11d2-901f-00c04fb951ed}"));
		Assert.False(DeviceTuning.IsOurDevice("USB\\VID_1532&PID_0235\\5&b&0&1_0"));
		string restart = DeviceTuning.RestartScript("C:\\Windows\\System32\\pnputil.exe");
		Assert.Contains("'^USB\\\\VID_1532&PID_008D\\\\'", restart);
		Assert.DoesNotContain("0235", restart);
		Assert.DoesNotContain("|", restart.Split('\n').Single((string l) => l.Contains("InstanceId -match")).Split("-match")[1].Split('}')[0]);
		// Keeping a device awake or letting it wake the PC is not written for the keyboard either.
		const string keyboard = "USB\\VID_1532&PID_0235\\5&b&0&1_0";
		Assert.DoesNotContain("0235", DeviceTuning.Script(new[] { keyboard }, allowPowerSaving: false));
		Assert.DoesNotContain("Set-CimInstance", DeviceTuning.Script(new[] { keyboard }, allowPowerSaving: false));
		Assert.DoesNotContain("Set-CimInstance", DeviceTuning.MixedScript(new[] { keyboard }, new[] { keyboard }, "C:\\x.txt", new[] { keyboard }, new[] { keyboard }));
		Assert.Equal("$failed = 0\nexit $failed\n", DeviceTuning.WakeScript(new[] { keyboard }, wake: false));
	}
}
