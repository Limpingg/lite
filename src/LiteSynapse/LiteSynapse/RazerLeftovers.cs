using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LiteSynapse;

// Razer software left on the PC that costs performance: the Game Manager service (GMS3), the RzDev kernel filter
// drivers on the Naga and the BlackWidow Lite, the RzCommon driver, Synapse / RazerAppEngine itself, its sign-in
// autostart, and the background services, upgrade task and CPUID driver it installs (docs/razer-analysis.md).
// The properties are what the UI shows (state.razer); the static part checks the PC and runs the fixes.
public class RazerLeftovers
{
	public const string GmsServiceName = "Razer Game Manager Service 3";

	public const string DriverScript = "remove-razer-filter-drivers.ps1";

	// FIX DEAD RAZER DEVICES: for a Naga / BlackWidow Lite that Windows no longer starts after a Razer driver install
	// went wrong (dead at sign-in). Removes Razer's driver packages and the stuck device entries so Windows sets the
	// devices up again on its own drivers. Run from tools\ next to the exe, checked against the built-in copy first.
	public const string FixScript = "fix-razer-input.ps1";

	// Synapse 4 starts itself at sign-in through this HKCU Run value (SysUtilsNative.setApplicationAutoStart).
	public const string SynapseRunValue = "RazerAppEngine";

	// Scheduled task of Razer's updater for its elevation service.
	public const string UpgradeTaskName = "Razer Upgrade Elevation Service";

	// Kernel driver of the CPUID SDK that comes with Synapse ("RazerAppEngine cpuz"). The SDK registers it at runtime
	// and its uninstaller never removes it; it gives ring-0 access to MSRs, PCI and SMBus. CPU-Z and HWMonitor
	// register their driver again when they start, so removing the service is safe.
	public const string CpuzDriver = "cpuz165";

	// Values an interrupted cpuz install or uninstall leaves in HKLM RunOnce: they run at the next sign-in.
	internal static readonly string[] CpuzRunOnce = new string[2] { "RazerAppEngine cpuz-installer", "RazerAppEngine cpuz-uninstaller" };

	// On Razer's RzPowerTool allowlist but not Razer's: never touched, whatever their path.
	internal static readonly string[] ProtectedServices = new string[4] { "Audiosrv", "AudioEndpointBuilder", "VSSrv", "XTU3SERVICE" };

	// The clean-up steps the window can ask for.
	internal static readonly string[] Actions = new string[5] { "disableServices", "enableServices", "disableGameManager", "driverGuide", "fixInput" };

	// Razer services known to open a network or localhost listener: the Chroma SDK server (its REST API on
	// 127.0.0.1), Razer Central and the Synapse service itself (updates and sign-in). Only used to say so in the
	// window; what gets turned off is decided by the program's folder, as for every other Razer service.
	internal static readonly string[] NetworkServiceHints = new string[6]
	{
		"chroma", "central", "synapse", "update", "experience", "game manager"
	};

	// The filter-driver services LiteSynapse looks for, and how the UI names them.
	internal static readonly (string Service, string Label)[] Filters = new (string, string)[2]
	{
		("RzDev_008d", "RzDev_008d (Naga)"),
		("RzDev_0235", "RzDev_0235 (BlackWidow Lite)")
	};

	public bool Checked { get; set; }

	public bool SynapseInstalled { get; set; }

	// Razer Synapse is running now: it can change the lighting and switch the mouse's onboard slots.
	public bool SynapseRunning { get; set; }

	// Processes of Razer Synapse 4 (RazerAppEngine, its engine monitor) and Synapse 3 that drive the devices.
	internal static readonly string[] SynapseProcesses = new string[6]
	{
		"RazerAppEngine", "RzEngineMon", "Razer Synapse 3", "Razer Synapse Service", "Razer Synapse", "RzSynapse"
	};

	// absent | running | stopped | disabled
	public string GmsService { get; set; } = "absent";

	public List<string> FilterDrivers { get; set; } = new List<string>();

	public bool RzCommon { get; set; }

	// Plugged-in Razer devices that Windows could not start (Device Manager shows a problem code). A Razer driver
	// install that went wrong looks like this: dead at sign-in, lit for a moment at boot, then dark.
	public List<DeadDevice> DeadDevices { get; set; } = new List<DeadDevice>();

	// HKCU Run values that start Razer software at sign-in and are on (Task Manager's Startup apps has not turned
	// them off). Usually just "RazerAppEngine".
	public List<string> Autostart { get; set; } = new List<string>();

	// Razer background services other than Game Manager (program in a Razer folder) and the CPUID driver.
	public List<RazerService> Services { get; set; } = new List<RazerService>();

	// absent | ready | disabled
	public string UpgradeTask { get; set; } = "absent";

	// CpuzRunOnce values present in HKLM RunOnce (either registry view).
	public List<string> RunOnce { get; set; } = new List<string>();

	// Scheduled tasks whose name or program is Razer's (the upgrade task is reported on its own above).
	public List<RazerTask> Tasks { get; set; } = new List<RazerTask>();

	// Windows Firewall rules that let a Razer program through. While they exist, anything Razer can talk to the
	// network as soon as it runs again.
	public int FirewallRules { get; set; }

	// The services, the upgrade task and the RunOnce values were looked for (a start-up check skips them).
	public bool Deep { get; set; }

	// ---- Pure helpers (tested) ------------------------------------------------------------------------

	// startType: the service's Start value (2 automatic, 3 manual, 4 disabled); state: SERVICE_STATUS
	// dwCurrentState (1 stopped, 2 start pending, 3 stop pending, 4 running, ...), 0 = unknown.
	internal static string ServiceState(bool exists, int startType, int state)
	{
		if (!exists)
		{
			return "absent";
		}
		if (state >= 2)
		{
			return "running";
		}
		if (startType == 4)
		{
			return "disabled";
		}
		return "stopped";
	}

	// What a background service does now: running | auto (starts with Windows) | manual (starts when a program asks
	// for it) | disabled | removing (deleted; it goes away with the next restart).
	internal static string ServiceMode(int startType, int state, bool deletePending)
	{
		if (deletePending)
		{
			return "removing";
		}
		if (state >= 2)
		{
			return "running";
		}
		switch (startType)
		{
		case 4:
			return "disabled";
		case 3:
			return "manual";
		default:
			return "auto";
		}
	}

	// True for a service mode that still lets the service run.
	internal static bool IsOn(string mode)
	{
		return mode == "running" || mode == "auto" || mode == "manual";
	}

	// The program of a service ImagePath or a Run command: the quoted part, or everything up to ".exe" / ".sys".
	internal static string BinaryPath(string command)
	{
		if (string.IsNullOrWhiteSpace(command))
		{
			return "";
		}
		string s = command.Trim();
		if (s.StartsWith('"'))
		{
			int end = s.IndexOf('"', 1);
			return (end > 0) ? s.Substring(1, end - 1) : s.Substring(1);
		}
		foreach (string ext in new string[2] { ".exe", ".sys" })
		{
			int i = s.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
			if (i > 0)
			{
				return s.Substring(0, i + ext.Length);
			}
		}
		return s;
	}

	// True when the program sits in a folder named "Razer" or "Razer ..." (C:\Program Files (x86)\Razer\...,
	// ...\Razer Chroma SDK\...).
	internal static bool InRazerFolder(string command)
	{
		string[] parts = BinaryPath(command).Split('\\', '/');
		for (int i = 0; i < parts.Length - 1; i++)
		{
			string p = parts[i].Trim();
			if (p.Equals("Razer", StringComparison.OrdinalIgnoreCase) || p.StartsWith("Razer ", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	// A service "Turn off Razer services" may change: a Windows service whose program is in a Razer folder, or the
	// CPUID driver. Never Game Manager (its own row), the filter drivers (the driver guide) or a protected service.
	// type: the service key's Type value (1 kernel driver, 2 file-system driver, 0x10/0x20 own/shared process,
	// 0x50/0x60 per-user template, | 0x80 per-user instance).
	internal static bool IsRazerService(string name, int type, string imagePath)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		string n = name.Trim();
		if (ProtectedServices.Contains(n, StringComparer.OrdinalIgnoreCase) || n.Equals(GmsServiceName, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (n.Equals(CpuzDriver, StringComparison.OrdinalIgnoreCase))
		{
			return (type & 0x03) != 0;
		}
		if ((type & 0x30) == 0 || (type & 0x80) != 0)
		{
			return false;
		}
		// Its program is in a Razer folder, or it is named after Razer (a service called "Razer ..." or "RzFoo"
		// is Razer's wherever its program was installed). "Rz" alone would be too loose, so it needs more.
		return InRazerFolder(imagePath) || n.StartsWith("Razer", StringComparison.OrdinalIgnoreCase)
			|| (n.Length > 3 && n.StartsWith("Rz", StringComparison.OrdinalIgnoreCase) && char.IsUpper(n[2]));
	}

	// True for a Razer service that is known to listen on the network or on localhost.
	internal static bool IsNetworkService(string name, string label)
	{
		string text = ((name ?? "") + " " + (label ?? "")).ToLowerInvariant();
		return NetworkServiceHints.Any(text.Contains);
	}

	// A scheduled task is Razer's when its name says so, or the program it starts is in a Razer folder.
	internal static bool IsRazerTask(string path, string command)
	{
		return (!string.IsNullOrWhiteSpace(path) && path.Contains("razer", StringComparison.OrdinalIgnoreCase)) || InRazerFolder(command);
	}

	// A firewall rule's registry data (App=..., Name=...) belongs to a Razer program.
	internal static bool IsRazerFirewallRule(string rule)
	{
		if (string.IsNullOrWhiteSpace(rule))
		{
			return false;
		}
		foreach (string part in rule.Split('|'))
		{
			if (part.StartsWith("App=", StringComparison.OrdinalIgnoreCase) && InRazerFolder(part.Substring(4)))
			{
				return true;
			}
		}
		return false;
	}

	// A service's display name unless it is a resource reference ("@file.dll,-101").
	internal static string ServiceLabel(string name, string displayName)
	{
		if (string.Equals(name, CpuzDriver, StringComparison.OrdinalIgnoreCase))
		{
			return "CPUID driver (" + name + ")";
		}
		if (!string.IsNullOrWhiteSpace(displayName) && !displayName.TrimStart().StartsWith('@'))
		{
			return displayName.Trim();
		}
		return name;
	}

	// An HKCU Run value that starts Razer software: Synapse 4's own, or any program in a Razer folder.
	internal static bool IsRazerRunEntry(string name, string command)
	{
		if (string.IsNullOrWhiteSpace(name) || name.Trim().Equals("LiteSynapse", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return name.Trim().Equals(SynapseRunValue, StringComparison.OrdinalIgnoreCase) || InRazerFolder(command);
	}

	// schtasks /Query /XML: exit code 0 and the task's XML, otherwise the task is absent. The task's own Enabled
	// element is in <Settings> (triggers have their own).
	internal static string TaskStateFromXml(int exitCode, string xml)
	{
		if (exitCode != 0 || string.IsNullOrWhiteSpace(xml) || xml.IndexOf("<Task", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return "absent";
		}
		int start = xml.IndexOf("<Settings>", StringComparison.OrdinalIgnoreCase);
		int end = (start >= 0) ? xml.IndexOf("</Settings>", start, StringComparison.OrdinalIgnoreCase) : -1;
		if (start < 0 || end < 0)
		{
			return "ready";
		}
		string settings = xml.Substring(start, end - start);
		return settings.Contains("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase) ? "disabled" : "ready";
	}

	// Console output of a tool: UTF-16 when it has a BOM or NUL bytes, otherwise UTF-8 (ASCII-compatible).
	internal static string DecodeOutput(byte[] data, int length)
	{
		if (data == null || length <= 0)
		{
			return "";
		}
		length = Math.Min(length, data.Length);
		if (length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
		{
			return Encoding.Unicode.GetString(data, 2, length - 2);
		}
		int zeros = 0;
		for (int i = 1; i < length; i += 2)
		{
			if (data[i] == 0)
			{
				zeros++;
			}
		}
		return (zeros * 4 > length) ? Encoding.Unicode.GetString(data, 0, length & ~1) : Encoding.UTF8.GetString(data, 0, length);
	}

	// Labels of the Razer filters found in a device's UpperFilters/LowerFilters values.
	internal static IEnumerable<string> FilterLabels(IEnumerable<string> filters)
	{
		foreach (string f in filters ?? Enumerable.Empty<string>())
		{
			foreach (var (service, label) in Filters)
			{
				if (string.Equals(f?.Trim(), service, StringComparison.OrdinalIgnoreCase))
				{
					yield return label;
				}
			}
		}
	}

	// True for a process name (without .exe) that belongs to Razer Synapse.
	internal static bool IsSynapseProcess(string processName)
	{
		return !string.IsNullOrWhiteSpace(processName) && SynapseProcesses.Any((string p) => string.Equals(p, processName.Trim(), StringComparison.OrdinalIgnoreCase));
	}

	// True for the uninstall entries of Razer Synapse (3 or 4) and RazerAppEngine.
	internal static bool IsSynapseEntry(string displayName)
	{
		if (string.IsNullOrWhiteSpace(displayName))
		{
			return false;
		}
		return displayName.Contains("Razer Synapse", StringComparison.OrdinalIgnoreCase) || displayName.Contains("RazerAppEngine", StringComparison.OrdinalIgnoreCase) || displayName.Contains("Razer App Engine", StringComparison.OrdinalIgnoreCase);
	}

	// REG_MULTI_SZ bytes (UTF-16, NUL separated) -> strings.
	internal static List<string> ParseMultiSz(byte[] data, int length)
	{
		List<string> list = new List<string>();
		if (data == null || length <= 0)
		{
			return list;
		}
		string all = Encoding.Unicode.GetString(data, 0, Math.Min(length, data.Length));
		foreach (string s in all.Split('\0'))
		{
			if (s.Length > 0)
			{
				list.Add(s);
			}
		}
		return list;
	}

	public override string ToString()
	{
		if (!Checked)
		{
			return "not checked";
		}
		List<RazerService> found = (Services ?? new List<RazerService>()).Where((RazerService s) => s != null).ToList();
		string services = (found.Count == 0) ? "none" : string.Join(", ", found.Select((RazerService s) => s.Name + " " + s.State));
		return $"Synapse installed: {SynapseInstalled}; Synapse running: {SynapseRunning}; {GmsServiceName}: {GmsService}; filter drivers: {((FilterDrivers.Count == 0) ? "none" : string.Join(", ", FilterDrivers))}; RzCommon: {RzCommon}; " +
			$"autostart: {(((Autostart?.Count ?? 0) == 0) ? "off" : string.Join(", ", Autostart))}; services: {services}; upgrade task: {UpgradeTask}; RunOnce: {(((RunOnce?.Count ?? 0) == 0) ? "none" : string.Join(", ", RunOnce))}; " +
			$"devices not working: {(((DeadDevices?.Count ?? 0) == 0) ? "none" : string.Join(", ", DeadDevices.Select((DeadDevice d) => d.Label)))}";
	}

	// ---- "Turn off Razer services" (planned and worded here, tested; run below) -----------------------------

	// What the step changes, worked out from a check.
	internal sealed class ServicesPlan
	{
		// HKCU Run values to turn off like Task Manager does (in this process, no administrator rights needed).
		public List<string> Autostart { get; } = new List<string>();

		// Services to set to Disabled, then stop.
		public List<string> Disable { get; } = new List<string>();

		// Driver services to stop and delete (the CPUID driver).
		public List<string> Delete { get; } = new List<string>();

		public bool DisableTask { get; set; }

		// Other Razer scheduled tasks to disable (/TN paths).
		public List<string> Tasks { get; } = new List<string>();

		// Razer's Windows Firewall rules are removed, so nothing Razer can reach the network again.
		public bool Firewall { get; set; }

		// HKLM RunOnce values to delete.
		public List<string> RunOnce { get; } = new List<string>();

		// Service name -> label for the message.
		public Dictionary<string, string> Labels { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		public bool NeedsAdmin => Disable.Count > 0 || Delete.Count > 0 || DisableTask || Tasks.Count > 0 || Firewall || RunOnce.Count > 0;

		public bool IsEmpty => Autostart.Count == 0 && !NeedsAdmin;
	}

	internal static ServicesPlan PlanServices(RazerLeftovers r)
	{
		ServicesPlan p = new ServicesPlan();
		if (r == null || !r.Checked)
		{
			return p;
		}
		p.Autostart.AddRange((r.Autostart ?? new List<string>()).Where((string v) => !string.IsNullOrWhiteSpace(v)));
		if (r.GmsService == "running" || r.GmsService == "stopped")
		{
			p.Disable.Add(GmsServiceName);
			p.Labels[GmsServiceName] = GmsServiceName;
		}
		foreach (RazerService s in r.Services ?? new List<RazerService>())
		{
			if (s == null || string.IsNullOrWhiteSpace(s.Name) || !IsOn(s.State) || ProtectedServices.Contains(s.Name.Trim(), StringComparer.OrdinalIgnoreCase) || s.Name.Trim().Equals(GmsServiceName, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			(s.Driver ? p.Delete : p.Disable).Add(s.Name);
			p.Labels[s.Name] = string.IsNullOrWhiteSpace(s.Label) ? s.Name : s.Label;
		}
		// A task the cache proves is there but schtasks would not describe is turned off too: skipping it left the
		// task that reinstalls Synapse in place.
		p.DisableTask = r.UpgradeTask == "ready" || r.UpgradeTask == "unknown";
		p.Tasks.AddRange((r.Tasks ?? new List<RazerTask>())
			// Anything not known to be off: a walked task's state is "unknown" because the task cache cannot
			// tell us, and dropping those was how they came to be missed.
			.Where((RazerTask t) => t != null && !string.IsNullOrWhiteSpace(t.Path) && t.State != "disabled")
			.Select((RazerTask t) => t.Path));
		p.Firewall = r.FirewallRules > 0;
		p.RunOnce.AddRange((r.RunOnce ?? new List<string>()).Where((string v) => CpuzRunOnce.Contains(v, StringComparer.OrdinalIgnoreCase)));
		return p;
	}

	// Which of these services are running right now; null when Windows would not say.
	internal static HashSet<string> RunningServices(IEnumerable<string> names)
	{
		try
		{
			return Win.Running(names);
		}
		catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
		{
			return null;
		}
	}

	// A PowerShell single-quoted string.
	//
	// PowerShell's tokenizer ends a single-quoted string on any of five characters, not just the ASCII
	// apostrophe: U+2018, U+2019, U+201A and U+201B are single quotes to it too, and each is escaped by
	// doubling, exactly like '. Doubling only the ASCII one let a typographic apostrophe close the literal -
	// a user name like O’Brien broke every elevated script that carried a path, and a start-up entry's file
	// name (which any program can choose) carried into the elevated Defender scan could end the string and
	// run the rest as administrator.
	public static string Ps(string s)
	{
		StringBuilder sb = new StringBuilder((s?.Length ?? 0) + 8);
		sb.Append('\'');
		foreach (char c in s ?? "")
		{
			sb.Append(c);
			if (IsSingleQuote(c))
			{
				sb.Append(c);
			}
		}
		sb.Append('\'');
		return sb.ToString();
	}

	internal static bool IsSingleQuote(char c)
	{
		return c == '\'' || c == '\u2018' || c == '\u2019' || c == '\u201A' || c == '\u201B';
	}

	// The administrator part of a plan as a PowerShell script. Exit code: the number of steps that failed.
	internal static string ServicesScript(ServicesPlan p)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append("$failed = 0\n");
		if (p.Disable.Count > 0)
		{
			sb.Append("$names = @(" + string.Join(", ", p.Disable.Select(Ps)) + ")\n");
			// Disabled first, so nothing starts them again while they stop.
			sb.Append("foreach ($n in $names) { sc.exe config $n start= disabled | Out-Null; if ($LASTEXITCODE -ne 0) { $failed++ } }\n");
			// Twice: a service another one depends on stops once that one has stopped.
			sb.Append("foreach ($pass in 1, 2) { foreach ($n in $names) { sc.exe stop $n | Out-Null }; Start-Sleep -Milliseconds 300 }\n");
			sb.Append("$until = (Get-Date).AddSeconds(15)\n");
			sb.Append("foreach ($n in $names) { while ((Get-Date) -lt $until) { $s = Get-Service -Name $n -ErrorAction SilentlyContinue; if (-not $s -or $s.Status -eq 'Stopped') { break }; Start-Sleep -Milliseconds 250 } }\n");
		}
		foreach (string n in p.Delete)
		{
			// 1072: already marked for deletion.
			sb.Append("sc.exe stop " + Ps(n) + " | Out-Null\n");
			sb.Append("sc.exe delete " + Ps(n) + " | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1072) { $failed++ }\n");
		}
		if (p.DisableTask)
		{
			sb.Append("schtasks.exe /Change /TN " + Ps(UpgradeTaskName) + " /DISABLE | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0) { $failed++ }\n");
		}
		foreach (string t in p.Tasks)
		{
			sb.Append("schtasks.exe /Change /TN " + Ps(t.TrimStart('\\')) + " /DISABLE | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0) { $failed++ }\n");
		}
		if (p.Firewall)
		{
			// Every rule that lets a Razer program through, by the program's folder and by the rule's name.
			// Removing a rule does not block anything that was allowed by another rule; Windows simply stops
			// making an exception for Razer.
			sb.Append("$rules = @(Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue | " +
				"Where-Object { ($_.Program -replace '^([A-Za-z]:|%SystemDrive%)\\\\Users\\\\[^\\\\]+','') -match '\\\\Razer( [^\\\\]*)?\\\\' } | Get-NetFirewallRule -ErrorAction SilentlyContinue)\n");
			sb.Append("$rules += @(Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like '*Razer*' })\n");
			sb.Append("$rules | Sort-Object -Property Name -Unique | Remove-NetFirewallRule -ErrorAction SilentlyContinue\n");
		}
		foreach (string v in p.RunOnce)
		{
			sb.Append("foreach ($view in '/reg:64', '/reg:32') { reg.exe delete 'HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\RunOnce' /v " + Ps(v) + " /f $view 2>$null | Out-Null }\n");
		}
		sb.Append("exit $failed\n");
		return sb.ToString();
	}

	// The message once the step ran, from a check made afterwards. adminRan: the administrator part ran (false
	// when there was none or the UAC prompt was declined). exitCode -2: it was still running.
	internal static PerfResult ServicesOutcome(ServicesPlan p, RazerLeftovers before, RazerLeftovers after, int exitCode, bool adminRan)
	{
		List<string> off = new List<string>();
		List<string> on = new List<string>();
		foreach (string v in p.Autostart)
		{
			bool stillOn = (after?.Autostart ?? new List<string>()).Contains(v, StringComparer.OrdinalIgnoreCase);
			(stillOn ? on : off).Add(v.Equals(SynapseRunValue, StringComparison.OrdinalIgnoreCase) ? "Synapse autostart" : v + " autostart");
		}
		if (adminRan)
		{
			foreach (string n in p.Disable.Concat(p.Delete))
			{
				string now;
				if (n.Equals(GmsServiceName, StringComparison.OrdinalIgnoreCase))
				{
					now = (after?.GmsService == "running") ? "running" : (after?.GmsService == "stopped") ? "auto" : null;
				}
				else
				{
					now = (after?.Services ?? new List<RazerService>()).FirstOrDefault((RazerService s) => string.Equals(s?.Name, n, StringComparison.OrdinalIgnoreCase))?.State;
				}
				string label = p.Labels.TryGetValue(n, out string l) ? l : n;
				if (now != null && IsOn(now))
				{
					on.Add(label + " (" + now + ")");
				}
				else
				{
					off.Add(label);
				}
			}
			if (p.DisableTask)
			{
				((after?.UpgradeTask == "ready") ? on : off).Add("upgrade task");
			}
			foreach (string t in p.Tasks)
			{
				// "Still on" only for a task known to be enabled. One whose state cannot be read is reported as
				// turned off but not verified - it used to read "still on" after every successful run.
				RazerTask now = (after?.Tasks ?? new List<RazerTask>()).FirstOrDefault((RazerTask x) => x != null && string.Equals(x.Path, t, StringComparison.OrdinalIgnoreCase));
				if (now?.State == "ready")
				{
					on.Add("task " + t.TrimStart('\\'));
				}
				else
				{
					off.Add("task " + t.TrimStart('\\') + ((now?.State == "unknown") ? " (not verified)" : ""));
				}
			}
			if (p.Firewall)
			{
				int left = after?.FirewallRules ?? 0;
				if (left > 0)
				{
					on.Add(left + " firewall rule" + ((left == 1) ? "" : "s"));
				}
				else
				{
					off.Add("every Razer firewall rule");
				}
			}
			foreach (string v in p.RunOnce)
			{
				((after?.RunOnce ?? new List<string>()).Contains(v, StringComparer.OrdinalIgnoreCase) ? on : off).Add(v + " (next sign-in)");
			}
		}
		List<string> parts = new List<string>();
		if (off.Count > 0)
		{
			parts.Add("Turned off: " + string.Join(", ", off) + ".");
		}
		if (on.Count > 0)
		{
			parts.Add("Still on: " + string.Join(", ", on) + ".");
		}
		if (p.NeedsAdmin && !adminRan)
		{
			parts.Add("The Razer services were not changed: Windows did not get administrator permission.");
		}
		else if (exitCode == -2)
		{
			parts.Add("The step is still running. Check again in a moment.");
		}
		if (before?.SynapseInstalled == true && (off.Count > 0 || on.Count > 0))
		{
			parts.Add("Razer Synapse may turn them back on: uninstall it in Windows Settings › Apps to keep them off.");
		}
		return new PerfResult((parts.Count == 0) ? "Nothing was changed." : string.Join(" ", parts),
			Problem: on.Count > 0 || exitCode != 0 || (p.NeedsAdmin && !adminRan));
	}

	// ---- Checking the PC (Windows) -------------------------------------------------------------------------

	// Registry, SetupAPI and service-manager reads (schtasks only when the task cache can't say whether the upgrade
	// task exists); a few tens of milliseconds. Never throws.
	//
	// deep: also walk every Windows service and look for the upgrade task and the RunOnce values. That part reads
	// a few hundred registry keys and may start schtasks.exe, so it is left out at start-up (Service.RefreshRazer
	// keeps what an earlier deep check found) and done when the window asks for it.
	public static RazerLeftovers Check(bool deep = true)
	{
		RazerLeftovers r = new RazerLeftovers();
		r.Deep = deep;
		try
		{
			r.SynapseInstalled = Win.SynapseInstalled();
		}
		catch (Exception ex)
		{
			Cfg.Log("razer check (apps): " + ex.Message);
		}
		try
		{
			r.SynapseRunning = Win.SynapseRunning();
		}
		catch (Exception exRun)
		{
			Cfg.Log("razer check (processes): " + exRun.Message);
		}
		try
		{
			r.GmsService = Win.GmsState();
		}
		catch (Exception ex2)
		{
			Cfg.Log("razer check (service): " + ex2.Message);
		}
		try
		{
			r.FilterDrivers = Win.FilterDrivers();
		}
		catch (Exception ex3)
		{
			Cfg.Log("razer check (drivers): " + ex3.Message);
		}
		try
		{
			r.RzCommon = Win.ServiceExists("RzCommon");
		}
		catch (Exception ex4)
		{
			Cfg.Log("razer check (RzCommon): " + ex4.Message);
		}
		try
		{
			r.DeadDevices = Win.DeadDevices();
		}
		catch (Exception exDead)
		{
			Cfg.Log("razer check (devices): " + exDead.Message);
		}
		try
		{
			r.Autostart = Win.RazerAutostart();
		}
		catch (Exception ex5)
		{
			Cfg.Log("razer check (autostart): " + ex5.Message);
		}
		if (deep)
		{
			try
			{
				r.Services = Win.RazerServices();
			}
			catch (Exception ex6)
			{
				Cfg.Log("razer check (services): " + ex6.Message);
			}
			try
			{
				r.UpgradeTask = Win.TaskState(UpgradeTaskName);
			}
			catch (Exception ex7)
			{
				Cfg.Log("razer check (task): " + ex7.Message);
			}
			try
			{
				r.RunOnce = Win.RunOnceLeftovers();
			}
			catch (Exception ex8)
			{
				Cfg.Log("razer check (RunOnce): " + ex8.Message);
			}
			try
			{
				r.Tasks = Win.RazerTasks();
			}
			catch (Exception ex9)
			{
				Cfg.Log("razer check (tasks): " + ex9.Message);
			}
			try
			{
				r.FirewallRules = Win.RazerFirewallRules();
			}
			catch (Exception ex10)
			{
				Cfg.Log("razer check (firewall): " + ex10.Message);
			}
		}
		r.Checked = true;
		return r;
	}

	// Full path of the driver helper script shipped with LiteSynapse, or null.
	public static string FindDriverScript()
	{
		return FindTool(DriverScript);
	}

	// Full path of the FIX DEAD RAZER DEVICES script shipped with LiteSynapse, or null.
	public static string FindFixScript()
	{
		return FindTool(FixScript);
	}

	private static string FindTool(string name)
	{
		string baseDir = AppContext.BaseDirectory;
		string[] candidates = new string[2]
		{
			Path.Combine(baseDir, "tools", name),
			Path.Combine(baseDir, name)
		};
		return candidates.FirstOrDefault(File.Exists);
	}

	// Runs one elevated fix (the user sees a UAC prompt) and returns a message for the UI. Blocks until the UAC
	// prompt is answered and the step finished (at most ~30 s): call it off the UI thread.
	public static PerfResult Cleanup(string action, RazerLeftovers current)
	{
		try
		{
			switch (action)
			{
			case "disableServices":
				return DisableServices();
			case "enableServices":
				return EnableServices();
			case "disableGameManager":
				return DisableGameManager(current);
			case "driverGuide":
				return DriverGuide(current);
			case "fixInput":
				return FixInput(current);
			default:
				return new PerfResult("Unknown action \"" + action + "\".", Problem: true);
			}
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return new PerfResult("Cancelled: Windows did not get administrator permission, so nothing was changed.", Problem: true);
		}
		catch (Exception ex2)
		{
			Cfg.Log("razer cleanup " + action + ": " + ex2.Message);
			return new PerfResult("Could not run the step: " + ex2.Message, Problem: true);
		}
	}

	private static PerfResult DisableGameManager(RazerLeftovers current)
	{
		// Asked now, not from the last check: Synapse can turn it back on in between, and the button then said
		// "already disabled" while the page showed it on.
		string state = Win.GmsState();
		if (state == "absent")
		{
			return GmsServiceName + " is not installed. Nothing to do.";
		}
		if (state == "disabled")
		{
			return GmsServiceName + " is already stopped and disabled.";
		}
		ServicesPlan plan = new ServicesPlan();
		plan.Disable.Add(GmsServiceName);
		int code = RunElevatedPowerShell(ServicesScript(plan), hidden: true, waitMs: 30000);
		Cfg.Log($"razer cleanup: disable {GmsServiceName} -> exit code {code}");
		string after = Win.GmsState();
		if (after == "disabled")
		{
			return GmsServiceName + " is stopped and disabled. It no longer starts with Windows." + (current?.SynapseInstalled == true ? " Razer Synapse may turn it back on; uninstall Synapse to keep it off." : "");
		}
		if (code == -2)
		{
			return new PerfResult("The step is still running. Check again in a moment.", Problem: true);
		}
		return new PerfResult($"{GmsServiceName} could not be disabled (now: {after}, exit code {code}).", Problem: true);
	}

	// Turns off Razer's sign-in autostart (no UAC), then with one UAC prompt: Game Manager and the other Razer
	// services (Disabled, stopped), the CPUID driver (deleted), the upgrade task (disabled) and the cpuz RunOnce
	// values (deleted). Works from a fresh check, not from what the window showed.
	private static PerfResult DisableServices()
	{
		RazerLeftovers before = Check(deep: true);
		ServicesPlan plan = PlanServices(before);
		if (plan.IsEmpty)
		{
			return "No Razer service, task or sign-in autostart is on. Nothing to do.";
		}
		foreach (string v in plan.Autostart)
		{
			StartupApproved.Disable(v);
			Cfg.Log("razer cleanup: autostart \"" + v + "\" turned off (Task Manager's Startup apps can turn it back on)");
		}
		int code = 0;
		bool adminRan = false;
		if (plan.NeedsAdmin)
		{
			try
			{
				code = RunElevatedPowerShell(ServicesScript(plan), hidden: true, waitMs: 60000);
				adminRan = true;
				Cfg.Log("razer cleanup: disable " + string.Join(", ", plan.Disable) + "; delete " + string.Join(", ", plan.Delete) + (plan.DisableTask ? "; upgrade task" : "") + ((plan.RunOnce.Count > 0) ? "; RunOnce " + string.Join(", ", plan.RunOnce) : "") + " -> exit code " + code);
			}
			catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
			{
				Cfg.Log("razer cleanup: services not changed (UAC prompt declined)");
			}
		}
		return ServicesOutcome(plan, before, Check(deep: true), code, adminRan);
	}

	// The reverse of TURN OFF RAZER SERVICES: re-enables Razer's sign-in autostart (no UAC), then the Razer
	// services LiteSynapse set to disabled and the upgrade task (one UAC prompt). It only restores what LiteSynapse
	// turned off - it installs nothing and touches no drivers - so Razer Synapse has to be installed for the
	// services to exist. Game Manager goes back to automatic, the rest to demand-start.
	private static PerfResult EnableServices()
	{
		RazerLeftovers before = Check(deep: true);
		string refusal = EnableRefusal(before);
		if (refusal != null)
		{
			Cfg.Log("razer restore: refused: " + refusal);
			return new PerfResult(refusal, Problem: true);
		}
		List<string> autostart = new List<string>();
		foreach (string v in Win.RazerAutostart(includeDisabled: true))
		{
			try
			{
				if (StartupApproved.State(v) == "disabled")
				{
					StartupApproved.Enable(v);
					autostart.Add(v);
					Cfg.Log("razer restore: autostart \"" + v + "\" turned back on");
				}
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
			}
		}
		List<string> services = new List<string>();
		if (before.GmsService == "disabled")
		{
			services.Add(GmsServiceName);
		}
		foreach (RazerService s in before.Services ?? new List<RazerService>())
		{
			if (s != null && !string.IsNullOrWhiteSpace(s.Name) && s.State == "disabled" && !s.Driver
				&& !ProtectedServices.Contains(s.Name.Trim(), StringComparer.OrdinalIgnoreCase)
				&& !s.Name.Trim().Equals(GmsServiceName, StringComparison.OrdinalIgnoreCase))
			{
				services.Add(s.Name.Trim());
			}
		}
		bool task = before.UpgradeTask == "disabled";
		List<string> tasks = (before.Tasks ?? new List<RazerTask>()).Where((RazerTask t) => t?.State == "disabled" && !string.IsNullOrWhiteSpace(t.Path)
			&& !(task && t.Path.TrimStart('\\') == UpgradeTaskName)).Select((RazerTask t) => t.Path).ToList();
		if (services.Count == 0 && !task && tasks.Count == 0 && autostart.Count == 0)
		{
			return "Nothing of Razer's was turned off. Nothing to turn back on." +
				(before.SynapseInstalled ? "" : " (Razer Synapse is not installed, so there are no Razer services here.)");
		}
		int code = 0;
		bool adminRan = false;
		if (services.Count > 0 || task || tasks.Count > 0)
		{
			try
			{
				code = RunElevatedPowerShell(EnableScript(services, task, tasks), hidden: true, waitMs: 60000);
				adminRan = true;
				Cfg.Log("razer restore: enable " + (services.Count > 0 ? string.Join(", ", services) : "(no services)") +
					(task ? "; upgrade task" : "") + " -> exit code " + code);
			}
			catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
			{
				Cfg.Log("razer restore: services not changed (UAC prompt declined)");
				return new PerfResult("Cancelled: Windows did not get administrator permission" +
					((autostart.Count > 0) ? ", so only the sign-in autostart was turned back on." : ", so nothing was changed."), Problem: true);
			}
		}
		RazerLeftovers after = Check(deep: true);
		List<string> parts = new List<string>();
		if (autostart.Count > 0)
		{
			parts.Add("sign-in autostart");
		}
		if (services.Count > 0)
		{
			parts.Add(services.Count + " service(s)");
		}
		if (task)
		{
			parts.Add("the upgrade task");
		}
		if (tasks.Count > 0)
		{
			parts.Add(tasks.Count + " scheduled task(s)");
		}
		string done = "Turned back on: " + string.Join(", ", parts) + ".";
		if (adminRan && code != 0)
		{
			done += " Some of it did not take (exit code " + code + "); a Razer Synapse reinstall restores everything exactly.";
		}
		if (!before.SynapseInstalled)
		{
			done += " Razer Synapse is not installed, so you will not see Synapse itself until you reinstall it.";
		}
		return new PerfResult(done, Problem: adminRan && code != 0);
	}

	// sc.exe to put each Razer service back to running (Game Manager automatic, the rest demand-start) and start
	// it, and schtasks to re-enable the upgrade task. Only counts a config failure; a service that will not start
	// (a missing dependency) is not treated as a failure of the restore.
	// Why TURN ON RAZER SERVICES must not run now, or null. Razer's services install Razer's filter drivers the
	// moment they start. With the drivers removed (the driver guide) that install happens on the fly, and on a PC
	// where it went wrong it left the mouse and keyboard dead at sign-in until the driver was removed again. So the
	// services only go back on while Razer's drivers are still in place; otherwise the supported way to run Synapse
	// again is a Synapse reinstall. A device that is already wedged needs the fix first.
	internal static string EnableRefusal(RazerLeftovers before)
	{
		if (before == null)
		{
			return null;
		}
		List<DeadDevice> dead = before.DeadDevices ?? new List<DeadDevice>();
		if (dead.Count > 0)
		{
			return "Not turned on: Windows cannot start " + string.Join(" and ", dead.Select((DeadDevice d) => d.Label)) +
				". Press FIX DEAD RAZER DEVICES first.";
		}
		if (before.SynapseInstalled && (before.FilterDrivers?.Count ?? 0) == 0 && !before.RzCommon)
		{
			return "Not turned on: Razer's filter drivers are not installed, and Razer's services install them the moment they start. " +
				"On this PC that left the mouse and keyboard dead at sign-in until the driver was removed again. " +
				"To run Razer Synapse again: exit LiteSynapse, then reinstall Synapse from razer.com. " +
				"If the devices stop working after that, press FIX DEAD RAZER DEVICES.";
		}
		return null;
	}

	// Device Manager's problem code in words (the same table as fix-razer-input.ps1).
	internal static string ProblemText(int code)
	{
		switch (code)
		{
		case 0: return "OK";
		case 1: return "not configured";
		case 3: return "driver corrupt";
		case 10: return "cannot start";
		case 14: return "needs restart";
		case 18: return "reinstall driver";
		case 19: return "registry damaged";
		case 22: return "disabled";
		case 24: return "not present";
		case 28: return "no driver";
		case 31: return "cannot load driver";
		case 32: return "driver service disabled";
		case 37: return "driver failed to start";
		case 38: return "old driver still loaded";
		case 39: return "driver missing or corrupt";
		case 43: return "device reported failure";
		case 45: return "not connected";
		case 47: return "needs restart";
		case 48: return "driver blocked";
		case 52: return "driver not signed";
		default: return "code " + code;
		}
	}

	// The device behind a hardware id list, for a device Windows could not name.
	internal static string DeviceName(IEnumerable<string> hardwareIds)
	{
		foreach (string id in hardwareIds ?? Enumerable.Empty<string>())
		{
			if (id != null && id.Contains("PID_008D", StringComparison.OrdinalIgnoreCase))
			{
				return "Razer Naga";
			}
			if (id != null && id.Contains("PID_0235", StringComparison.OrdinalIgnoreCase))
			{
				return "Razer BlackWidow Lite";
			}
		}
		return "Razer device";
	}

	internal static string EnableScript(IEnumerable<string> services, bool task, IEnumerable<string> tasks = null)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append("$failed = 0\n");
		foreach (string n in services ?? Enumerable.Empty<string>())
		{
			string start = n.Equals(GmsServiceName, StringComparison.OrdinalIgnoreCase) ? "auto" : "demand";
			sb.Append("sc.exe config " + Ps(n) + " start= " + start + " | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0) { $failed++ }\n");
			sb.Append("sc.exe start " + Ps(n) + " | Out-Null\n");
		}
		if (task)
		{
			sb.Append("schtasks.exe /Change /TN " + Ps(UpgradeTaskName) + " /ENABLE | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0) { $failed++ }\n");
		}
		foreach (string t in tasks ?? Enumerable.Empty<string>())
		{
			sb.Append("schtasks.exe /Change /TN " + Ps(t.TrimStart('\\')) + " /ENABLE | Out-Null\n");
			sb.Append("if ($LASTEXITCODE -ne 0) { $failed++ }\n");
		}
		sb.Append("exit $failed\n");
		return sb.ToString();
	}

	private static PerfResult DriverGuide(RazerLeftovers current)
	{
		string path = FindDriverScript();
		if (path == null)
		{
			return new PerfResult(DriverScript + " was not found next to LiteSynapse.exe. Reinstall LiteSynapse to get it back.", Problem: true);
		}
		// It runs with administrator rights, now without a UAC prompt (LiteSynapse is elevated), from a folder this
		// account can write to: only the copy built into LiteSynapse.exe is trusted.
		if (!MatchesBuiltIn(path, DriverScript))
		{
			Cfg.Log("razer cleanup: " + path + " differs from the copy built into LiteSynapse.exe; not run");
			return new PerfResult(DriverScript + " has been changed since LiteSynapse was installed, so it was not run. Reinstall LiteSynapse to get the original back.", Problem: true);
		}
		ProcessStartInfo psi = new ProcessStartInfo(PowerShellPath, "-NoProfile -ExecutionPolicy Bypass -NoExit -File \"" + path + "\"")
		{
			UseShellExecute = true,
			Verb = "runas",
			WindowStyle = ProcessWindowStyle.Normal
		};
		using (Process.Start(psi))
		{
		}
		Cfg.Log("razer cleanup: opened the driver guide (" + path + ")");
		string msg = "An administrator PowerShell window now lists the Razer filter-driver packages. It does not change anything; follow the steps it shows to back them up and remove them.";
		if (current?.SynapseInstalled == true)
		{
			msg += " Uninstall Razer Synapse first: while it is installed it puts the drivers back, and the script refuses to remove them.";
		}
		return msg;
	}

	// What FIX DEAD RAZER DEVICES says once the script is on its way; Service exits the app when it sees it.
	public const string FixStarted = "The fix is running in the PowerShell window. LiteSynapse closes in a few seconds so the devices are free. " +
		"When the window says it is done: unplug both Razer devices, wait 10 seconds, plug them back in, and start LiteSynapse again.";

	// FIX DEAD RAZER DEVICES: runs the recovery script in a visible administrator PowerShell window (LiteSynapse is
	// elevated, so no prompt). The script closes LiteSynapse itself - it holds the devices open - so Service leaves
	// cleanly a few seconds after this returns FixStarted.
	private static PerfResult FixInput(RazerLeftovers current)
	{
		string path = FindFixScript();
		if (path == null)
		{
			return new PerfResult(FixScript + " was not found next to LiteSynapse.exe. Reinstall LiteSynapse to get it back, or run tools\\FixRazer2.bat from the repository.", Problem: true);
		}
		if (!MatchesBuiltIn(path, FixScript))
		{
			Cfg.Log("razer fix: " + path + " differs from the copy built into LiteSynapse.exe; not run");
			return new PerfResult(FixScript + " has been changed since LiteSynapse was installed, so it was not run. Reinstall LiteSynapse to get the original back.", Problem: true);
		}
		ProcessStartInfo psi = new ProcessStartInfo(PowerShellPath, FixInputArguments(path))
		{
			UseShellExecute = true,
			Verb = "runas",
			WindowStyle = ProcessWindowStyle.Normal
		};
		using (Process.Start(psi))
		{
		}
		List<DeadDevice> dead = current?.DeadDevices ?? new List<DeadDevice>();
		Cfg.Log("razer fix: started " + path + ((dead.Count > 0) ? " for " + string.Join(", ", dead.Select((DeadDevice d) => d.Label)) : ""));
		return FixStarted;
	}

	// The script by its full path; nothing else, so a folder name cannot add an argument.
	internal static string FixInputArguments(string path)
	{
		return "-NoProfile -ExecutionPolicy Bypass -File \"" + path + "\"";
	}

	private static bool MatchesBuiltIn(string path, string resource)
	{
		try
		{
			using Stream built = typeof(RazerLeftovers).Assembly.GetManifestResourceStream(resource);
			if (built == null)
			{
				return false;
			}
			using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
			byte[] want = sha.ComputeHash(built);
			using FileStream f = File.OpenRead(path);
			return want.AsSpan().SequenceEqual(sha.ComputeHash(f));
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return false;
		}
	}

	// Settings' RESYNC MOUSE: Synapse closed and its autostart off (Win.CloseSynapse). What it did, "" for nothing.
	public static string CloseSynapse()
	{
		return Win.CloseSynapse();
	}

	// Windows PowerShell by its full path: a bare name would also find a powershell.exe in the working directory
	// (LiteSynapse's own, user-writable folder), and that copy would get the administrator rights.
	private static string PowerShellPath => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

	// Runs an elevated PowerShell script (one UAC prompt) and returns its exit code; -2 when it did not finish
	// within waitMs. Shared with DeviceTuning.
	internal static int RunElevated(string script, int waitMs)
	{
		return RunElevatedPowerShell(script, hidden: true, waitMs);
	}

	// PowerShell without elevation, with its output captured. Used for reading (the device power-management
	// query) and for the settings that belong to this Windows account, so toggling those costs no UAC prompt.
	// exitCode is -2 when the script did not finish in time.
	public static string RunPowerShell(string script, int waitMs, out int exitCode)
	{
		exitCode = -1;
		(string encoded, string file) = Command(script);
		using FileCleanup cleanup = new FileCleanup(file);
		ProcessStartInfo psi = new ProcessStartInfo(PowerShellPath,
			"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		using Process p = Process.Start(psi);
		if (p == null)
		{
			return "";
		}
		// The reads (a WMI query, a settings script) run below normal, out of a starting game's way.
		try
		{
			p.PriorityClass = ProcessPriorityClass.BelowNormal;
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
		{
		}
		// Read both pipes before waiting: a script that fills one would otherwise block on the write.
		Task<string> stdout = p.StandardOutput.ReadToEndAsync();
		Task<string> stderr = p.StandardError.ReadToEndAsync();
		if (!p.WaitForExit(waitMs))
		{
			try
			{
				p.Kill(entireProcessTree: true);
			}
			catch
			{
			}
			exitCode = -2;
			return "";
		}
		exitCode = p.ExitCode;
		string output = stdout.Wait(2000) ? stdout.Result : "";
		if (stderr.Wait(500) && !string.IsNullOrWhiteSpace(stderr.Result) && !OnlyProgress(stderr.Result))
		{
			Cfg.Log("powershell: " + stderr.Result.Trim());
		}
		return output;
	}

	// The error stream carried nothing but serialized progress records (an older PowerShell, or a module that
	// ignores the preference): not an error, and not worth a screen of XML in the log.
	internal static bool OnlyProgress(string stderr)
	{
		string s = (stderr ?? "").Trim();
		return s.StartsWith("#< CLIXML", StringComparison.Ordinal)
			&& s.IndexOf("S=\"progress\"", StringComparison.Ordinal) >= 0
			&& s.IndexOf("S=\"Error\"", StringComparison.OrdinalIgnoreCase) < 0
			&& s.IndexOf("S=\"warning\"", StringComparison.OrdinalIgnoreCase) < 0;
	}

	// Exit code of the script; -2 when it did not finish within waitMs.
	private static int RunElevatedPowerShell(string script, bool hidden, int waitMs)
	{
		(string command, string file) = Command(script);
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo(PowerShellPath, "-NoProfile -NonInteractive -ExecutionPolicy Bypass " + (hidden ? "-WindowStyle Hidden " : "") + "-EncodedCommand " + command)
			{
				UseShellExecute = true,
				Verb = "runas",
				WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
			};
			using Process p = Process.Start(psi);
			if (p == null)
			{
				return -1;
			}
			if (!p.WaitForExit(waitMs))
			{
				return -2;
			}
			return p.ExitCode;
		}
		finally
		{
			DeleteQuietly(file);
		}
	}

	// Windows caps a command line at 32,767 characters, and -EncodedCommand carries the script as base64 of
	// UTF-16 - four characters per character of script. A selection of every service and every setting came
	// to 87,000, so Process.Start failed and nothing was applied at all.
	//
	// A script that fits goes on the command line as before. One that does not is written to a file in the
	// app's own folder, and what goes on the command line is a short loader that reads it, checks its SHA-256
	// against the hash this process computed, and runs the text it checked - never the file again - so a file
	// swapped between the write and the elevated read is refused rather than run with administrator rights.
	internal const int MaxEncoded = 30000;

	// Exit code of the loader when the file is not the one this process wrote.
	internal const int Tampered = 97;

	// First line of everything this app runs: no progress records. PowerShell otherwise draws a progress bar for
	// module loading and each CIM call ("Preparing modules for first use"), which costs time in a hidden window
	// and comes back on the error stream as CLIXML that filled the log.
	internal const string Quiet = "$ProgressPreference = 'SilentlyContinue'\n";

	internal static (string Encoded, string File) Command(string script)
	{
		string text = script ?? "";
		string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Quiet + text));
		if (encoded.Length <= MaxEncoded)
		{
			return (encoded, null);
		}
		string file = Path.Combine(Cfg.Dir, "run-" + Guid.NewGuid().ToString("N") + ".ps1");
		File.WriteAllText(file, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		// The loader dot-sources the script, so the preference set here holds for it too.
		return (Convert.ToBase64String(Encoding.Unicode.GetBytes(Quiet + Loader(file, Sha256(text)))), file);
	}

	internal static string Loader(string file, string sha256)
	{
		return "$p = " + Ps(file) + "\n" +
			"$s = [IO.File]::ReadAllText($p, (New-Object Text.UTF8Encoding $false))\n" +
			"Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue\n" +
			"$h = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($s))).Replace('-', '')\n" +
			"if ($h -ne " + Ps(sha256) + ") { exit " + Tampered + " }\n" +
			// Dot-sourced so the script's own "exit $failed" ends this process with its count.
			". ([scriptblock]::Create($s))\n";
	}

	internal static string Sha256(string text)
	{
		using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
		return Convert.ToHexString(sha.ComputeHash(new UTF8Encoding(false).GetBytes(text ?? "")));
	}

	private static void DeleteQuietly(string file)
	{
		if (file == null)
		{
			return;
		}
		try
		{
			File.Delete(file);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
		}
	}

	private sealed class FileCleanup : IDisposable
	{
		private readonly string file;

		public FileCleanup(string file)
		{
			this.file = file;
		}

		public void Dispose()
		{
			DeleteQuietly(file);
		}
	}

	// Windows-only probing.
	private static class Win
	{
		private struct SERVICE_STATUS
		{
			public int ServiceType;

			public int CurrentState;

			public int ControlsAccepted;

			public int Win32ExitCode;

			public int ServiceSpecificExitCode;

			public int CheckPoint;

			public int WaitHint;
		}

		private struct SP_DEVINFO_DATA
		{
			public int cbSize;

			public Guid ClassGuid;

			public int DevInst;

			public nint Reserved;
		}

		private const uint SC_MANAGER_CONNECT = 0x0001;

		private const uint SERVICE_QUERY_STATUS = 0x0004;

		private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;

		private const uint DIGCF_ALLCLASSES = 0x0004;

		private const int SPDRP_HARDWAREID = 0x01;

		private const int SPDRP_UPPERFILTERS = 0x11;

		private const int SPDRP_LOWERFILTERS = 0x12;

		[DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern nint OpenSCManager(string machine, string database, uint access);

		[DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern nint OpenService(nint scm, string name, uint access);

		[DllImport("advapi32", SetLastError = true)]
		private static extern bool QueryServiceStatus(nint service, out SERVICE_STATUS status);

		[DllImport("advapi32")]
		private static extern bool CloseServiceHandle(nint h);

		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern nint SetupDiGetClassDevs(nint classGuid, string enumerator, nint hwnd, uint flags);

		[DllImport("setupapi.dll", SetLastError = true)]
		private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref SP_DEVINFO_DATA data);

		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern bool SetupDiGetDeviceRegistryProperty(nint set, ref SP_DEVINFO_DATA data, int property, out int regType, byte[] buffer, int size, out int required);

		[DllImport("setupapi.dll")]
		private static extern bool SetupDiDestroyDeviceInfoList(nint set);

		private const uint DIGCF_PRESENT = 0x0002;

		private const int SPDRP_DEVICEDESC = 0x00;

		private const int SPDRP_SERVICE = 0x04;

		private const int SPDRP_FRIENDLYNAME = 0x0C;

		// CM_Get_DevNode_Status: the device has a problem (its number is in the second out value).
		private const uint DN_HAS_PROBLEM = 0x0400;

		[DllImport("cfgmgr32.dll")]
		private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, int devInst, uint flags);

		[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern bool SetupDiGetDeviceInstanceId(nint set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int required);

		public static bool ServiceExists(string name)
		{
			using RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\" + name);
			return k != null;
		}

		// Which of these services are running now (SERVICE_RUNNING), one service-manager connection for all; null
		// when there is no connection.
		public static HashSet<string> Running(IEnumerable<string> names)
		{
			HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			nint scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
			if (scm == IntPtr.Zero)
			{
				return null;
			}
			try
			{
				foreach (string n in names ?? Enumerable.Empty<string>())
				{
					if (!string.IsNullOrEmpty(n) && RunState(scm, n) == 4)
					{
						running.Add(n);
					}
				}
			}
			finally
			{
				CloseServiceHandle(scm);
			}
			return running;
		}

		// dwCurrentState of a service (1 stopped ... 4 running), 0 when it cannot be read.
		private static int RunState(nint scm, string name)
		{
			if (scm == IntPtr.Zero)
			{
				return 0;
			}
			nint svc = OpenService(scm, name, SERVICE_QUERY_STATUS);
			if (svc == IntPtr.Zero)
			{
				return 0;
			}
			try
			{
				return QueryServiceStatus(svc, out var st) ? st.CurrentState : 0;
			}
			finally
			{
				CloseServiceHandle(svc);
			}
		}

		// Razer services besides Game Manager, and the CPUID driver: one pass over the services key.
		public static List<RazerService> RazerServices()
		{
			List<RazerService> list = new List<RazerService>();
			using RegistryKey services = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services");
			if (services == null)
			{
				return list;
			}
			nint scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
			try
			{
				foreach (string name in services.GetSubKeyNames())
				{
					try
					{
						using RegistryKey k = services.OpenSubKey(name);
						if (k == null)
						{
							continue;
						}
						int type = (k.GetValue("Type") is int t) ? t : 0;
						string image = k.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
						if (!IsRazerService(name, type, image))
						{
							continue;
						}
						int start = (k.GetValue("Start") is int st) ? st : 3;
						bool deleting = k.GetValue("DeleteFlag") is int d && d != 0;
						string label = ServiceLabel(name, k.GetValue("DisplayName") as string);
						list.Add(new RazerService
						{
							Name = name,
							Label = label,
							State = ServiceMode(start, RunState(scm, name), deleting),
							Driver = (type & 0x03) != 0,
							Network = IsNetworkService(name, label)
						});
					}
					catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
					{
					}
				}
			}
			finally
			{
				if (scm != IntPtr.Zero)
				{
					CloseServiceHandle(scm);
				}
			}
			list.Sort((RazerService a, RazerService b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
			return list;
		}

		// HKCU Run values that start Razer software; without the ones Task Manager's Startup apps has turned off, unless asked.
		public static List<string> RazerAutostart(bool includeDisabled = false)
		{
			List<string> on = new List<string>();
			using RegistryKey run = Registry.CurrentUser.OpenSubKey(StartupApproved.RunKey);
			if (run == null)
			{
				return on;
			}
			using RegistryKey approved = Registry.CurrentUser.OpenSubKey(StartupApproved.Key);
			foreach (string name in run.GetValueNames())
			{
				string command = run.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
				if (IsRazerRunEntry(name, command) && (includeDisabled || !StartupApproved.IsDisabled(approved?.GetValue(name) as byte[])))
				{
					on.Add(name);
				}
			}
			on.Sort(StringComparer.OrdinalIgnoreCase);
			return on;
		}

		// absent | ready | disabled. The task cache says "absent" without starting a program; schtasks reads the
		// task's XML for its enabled flag.
		public static string TaskState(string name)
		{
			try
			{
				using RegistryKey tree = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Schedule\\TaskCache\\Tree");
				if (tree != null)
				{
					using RegistryKey task = tree.OpenSubKey(name);
					if (task == null)
					{
						return "absent";
					}
				}
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
			{
			}
			return Query(name, cacheSaysThere: CacheHas(name));
		}

		// The task cache has an entry for this task (null when the cache could not be read).
		private static bool? CacheHas(string name)
		{
			try
			{
				using RegistryKey tree = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Schedule\\TaskCache\\Tree");
				if (tree == null)
				{
					return null;
				}
				using RegistryKey task = tree.OpenSubKey(name.TrimStart('\\'));
				return task != null;
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
			{
				return null;
			}
		}

		// ready | disabled from schtasks. A task the cache proves exists but that schtasks would not describe
		// (refused, timed out) is "unknown", never "absent".
		private static string Query(string name, bool? cacheSaysThere)
		{
			string xml = RunTool(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/Query /TN \"" + name + "\" /XML", 5000, out int code);
			string state = TaskStateFromXml(code, xml);
			return (state == "absent" && cacheSaysThere == true) ? "unknown" : state;
		}

		// Razer's scheduled tasks, from the task cache in the registry: no process is started and the task's own
		// program is read from its Actions blob, so a task in a Razer folder is found whatever it is called.
		public static List<RazerTask> RazerTasks()
		{
			List<RazerTask> found = new List<RazerTask>();
			using RegistryKey tree = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Schedule\\TaskCache\\Tree");
			if (tree != null)
			{
				WalkTasks(tree, "", found, 0);
				found.Sort((RazerTask a, RazerTask b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
			}
			return found;
		}

		private static void WalkTasks(RegistryKey key, string path, List<RazerTask> found, int depth)
		{
			if (depth > 6 || found.Count > 64)
			{
				return;
			}
			// Parts of the task cache are readable only by SYSTEM. Listing one of those branches throws, and
			// it used to unwind the whole walk: every check logged an access error and found no tasks at all.
			// An unreadable branch is skipped instead, so the branches that can be read are still reported.
			string[] names;
			try
			{
				names = key.GetSubKeyNames();
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
				return;
			}
			foreach (string name in names)
			{
				try
				{
					using RegistryKey sub = key.OpenSubKey(name);
					if (sub == null)
					{
						continue;
					}
					string full = path + "\\" + name;
					string id = sub.GetValue("Id") as string;
					if (id == null)
					{
						WalkTasks(sub, full, found, depth + 1);
						continue;
					}
					// A leaf: the task itself. Its program is in the Actions blob under TaskCache\Tasks\{Id}.
					string command = TaskCommand(id);
					if (IsRazerTask(full, command) && !full.Equals("\\" + UpgradeTaskName, StringComparison.OrdinalIgnoreCase))
					{
						found.Add(new RazerTask
						{
							Path = full,
							// The task cache does not carry an enabled flag, so schtasks /XML is asked (there are
							// only ever a few of these, and this runs only in the deep check). Guessing from the
							// "Index" value - which is not that flag - once dropped tasks from the clean-up; always
							// saying "unknown" made the clean-up ask for permission on every press and report
							// "still on" after it had worked. What schtasks will not describe stays "unknown",
							// and the plan includes anything not known to be off.
							State = Query(full, cacheSaysThere: true)
						});
					}
				}
				catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
				{
				}
			}
		}

		// The program a task starts, read from its Actions value (UTF-16 with binary around it).
		private static string TaskCommand(string id)
		{
			try
			{
				using RegistryKey task = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Schedule\\TaskCache\\Tasks\\" + id);
				if (task?.GetValue("Actions") is byte[] blob)
				{
					return Encoding.Unicode.GetString(blob);
				}
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
			}
			return "";
		}

		// Windows Firewall rules that let a Razer program through, counted from the registry (no netsh run).
		public static int RazerFirewallRules()
		{
			int n = 0;
			using RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\SharedAccess\\Parameters\\FirewallPolicy\\FirewallRules");
			if (k == null)
			{
				return 0;
			}
			foreach (string name in k.GetValueNames())
			{
				if (IsRazerFirewallRule(k.GetValue(name) as string))
				{
					n++;
				}
			}
			return n;
		}

		// CpuzRunOnce values in HKLM RunOnce, 64- or 32-bit view (the cpuz installer is 32-bit NSIS).
		public static List<string> RunOnceLeftovers()
		{
			SortedSet<string> found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (RegistryView view in new RegistryView[2]
			{
				RegistryView.Registry64,
				RegistryView.Registry32
			})
			{
				using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
				using RegistryKey k = root.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\RunOnce");
				foreach (string v in CpuzRunOnce)
				{
					if (k?.GetValue(v) != null)
					{
						found.Add(v);
					}
				}
			}
			return found.ToList();
		}

		// Runs a console tool without a window and returns what it printed ("" when it did not finish in time).
		private static string RunTool(string exe, string args, int timeoutMs, out int exitCode)
		{
			exitCode = -1;
			ProcessStartInfo psi = new ProcessStartInfo(exe, args)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			using Process p = Process.Start(psi);
			if (p == null)
			{
				return "";
			}
			using MemoryStream ms = new MemoryStream();
			Task copy = p.StandardOutput.BaseStream.CopyToAsync(ms);
			Task drain = p.StandardError.BaseStream.CopyToAsync(Stream.Null);
			if (!p.WaitForExit(timeoutMs))
			{
				try
				{
					p.Kill();
				}
				catch
				{
				}
				return "";
			}
			Task.WaitAll(new Task[2] { copy, drain }, 1000);
			exitCode = p.ExitCode;
			return DecodeOutput(ms.GetBuffer(), (int)ms.Length);
		}

		public static string GmsState()
		{
			nint scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
			if (scm == IntPtr.Zero)
			{
				// No access to the service manager: fall back to the registry (no running state).
				bool exists = ServiceExists(GmsServiceName);
				return ServiceState(exists, StartType(GmsServiceName), 0);
			}
			try
			{
				nint svc = OpenService(scm, GmsServiceName, SERVICE_QUERY_STATUS);
				if (svc == IntPtr.Zero)
				{
					if (Marshal.GetLastWin32Error() == ERROR_SERVICE_DOES_NOT_EXIST)
					{
						return "absent";
					}
					return ServiceState(ServiceExists(GmsServiceName), StartType(GmsServiceName), 0);
				}
				try
				{
					int state = QueryServiceStatus(svc, out var st) ? st.CurrentState : 0;
					return ServiceState(exists: true, StartType(GmsServiceName), state);
				}
				finally
				{
					CloseServiceHandle(svc);
				}
			}
			finally
			{
				CloseServiceHandle(scm);
			}
		}

		private static int StartType(string name)
		{
			using RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Services\\" + name);
			return (k?.GetValue("Start") is int v) ? v : 0;
		}

		// Closes Razer Synapse (RazerAppEngine and the rest of SynapseProcesses) and turns its sign-in autostart off:
		// while it runs it remaps the mouse through Razer's filter driver, whatever the mouse's own memory says.
		// LiteSynapse runs as administrator, so neither asks for permission. Returns what it did, "" when nothing ran.
		public static string CloseSynapse()
		{
			List<string> closed = new List<string>();
			foreach (string name in SynapseProcesses)
			{
				foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName(name))
				{
					using (p)
					{
						try
						{
							p.Kill(entireProcessTree: true);
							p.WaitForExit(3000);
							if (!closed.Contains(name))
							{
								closed.Add(name);
							}
						}
						catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception
							|| ex is NotSupportedException)
						{
							Cfg.Log("close Synapse: " + name + ": " + ex.Message);
						}
					}
				}
			}
			List<string> autostart = new List<string>();
			try
			{
				foreach (string v in RazerAutostart())
				{
					if (StartupApproved.State(v) == "enabled")
					{
						StartupApproved.Disable(v);
						autostart.Add(v);
					}
				}
			}
			catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
			{
				Cfg.Log("close Synapse (autostart): " + ex.Message);
			}
			string done = "";
			if (closed.Count > 0)
			{
				done += "Closed Razer Synapse (" + string.Join(", ", closed) + "). ";
			}
			if (autostart.Count > 0)
			{
				done += "Turned its start with Windows off (" + string.Join(", ", autostart) + "). ";
			}
			if (done.Length > 0)
			{
				Cfg.Log("resync: " + done.Trim());
			}
			return done;
		}

		public static bool SynapseRunning()
		{
			bool found = false;
			foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
			{
				using (p)
				{
					if (!found && IsSynapseProcess(p.ProcessName))
					{
						found = true;
					}
				}
			}
			return found;
		}

		public static bool SynapseInstalled()
		{
			foreach (RegistryHive hive in new RegistryHive[2]
			{
				RegistryHive.LocalMachine,
				RegistryHive.CurrentUser
			})
			{
				foreach (RegistryView view in new RegistryView[2]
				{
					RegistryView.Registry64,
					RegistryView.Registry32
				})
				{
					using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
					using RegistryKey uninstall = root.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall");
					if (uninstall == null)
					{
						continue;
					}
					foreach (string sub in uninstall.GetSubKeyNames())
					{
						using RegistryKey app = uninstall.OpenSubKey(sub);
						if (IsSynapseEntry(app?.GetValue("DisplayName") as string))
						{
							return true;
						}
					}
				}
			}
			return false;
		}

		// Razer filters attached to the Naga's and the BlackWidow Lite's device nodes (also unplugged ones).
		public static List<string> FilterDrivers()
		{
			SortedSet<string> found = new SortedSet<string>(StringComparer.Ordinal);
			bool enumerated = false;
			foreach (string enumerator in new string[2] { "USB", "HID" })
			{
				nint set = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_ALLCLASSES);
				if (set == new IntPtr(-1))
				{
					continue;
				}
				enumerated = true;
				try
				{
					SP_DEVINFO_DATA data = new SP_DEVINFO_DATA
					{
						cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>()
					};
					for (uint i = 0u; SetupDiEnumDeviceInfo(set, i, ref data); i++)
					{
						List<string> ids = Property(set, ref data, SPDRP_HARDWAREID);
						if (!ids.Any((string id) => id.Contains("VID_1532", StringComparison.OrdinalIgnoreCase)))
						{
							continue;
						}
						foreach (string label in FilterLabels(Property(set, ref data, SPDRP_UPPERFILTERS).Concat(Property(set, ref data, SPDRP_LOWERFILTERS))))
						{
							found.Add(label);
						}
					}
				}
				finally
				{
					SetupDiDestroyDeviceInfoList(set);
				}
			}
			if (!enumerated)
			{
				// SetupAPI unavailable: report the installed filter services instead.
				foreach (var (service, label) in Filters)
				{
					if (ServiceExists(service))
					{
						found.Add(label);
					}
				}
			}
			return found.ToList();
		}

		// Plugged-in Razer devices (USB id 1532) that Windows has a problem with: a Device Manager problem code other
		// than 0. The composite device and each of its interfaces count separately. A few milliseconds.
		public static List<DeadDevice> DeadDevices()
		{
			List<DeadDevice> list = new List<DeadDevice>();
			foreach (string enumerator in new string[2] { "USB", "HID" })
			{
				nint set = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
				if (set == new IntPtr(-1))
				{
					continue;
				}
				try
				{
					SP_DEVINFO_DATA data = new SP_DEVINFO_DATA
					{
						cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>()
					};
					for (uint i = 0u; SetupDiEnumDeviceInfo(set, i, ref data); i++)
					{
						List<string> ids = Property(set, ref data, SPDRP_HARDWAREID);
						if (!ids.Any((string id) => id.Contains("VID_1532", StringComparison.OrdinalIgnoreCase)))
						{
							continue;
						}
						if (CM_Get_DevNode_Status(out uint status, out uint problem, data.DevInst, 0u) != 0)
						{
							continue;
						}
						if ((status & DN_HAS_PROBLEM) == 0 && problem == 0)
						{
							continue;
						}
						StringBuilder sb = new StringBuilder(512);
						string instance = SetupDiGetDeviceInstanceId(set, ref data, sb, sb.Capacity, out _) ? sb.ToString() : (ids.FirstOrDefault() ?? "");
						string name = Property(set, ref data, SPDRP_FRIENDLYNAME).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
							?? Property(set, ref data, SPDRP_DEVICEDESC).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
							?? DeviceName(ids);
						list.Add(new DeadDevice
						{
							Name = name,
							Id = instance,
							Problem = (int)problem,
							Service = Property(set, ref data, SPDRP_SERVICE).FirstOrDefault() ?? ""
						});
					}
				}
				finally
				{
					SetupDiDestroyDeviceInfoList(set);
				}
			}
			return list;
		}

		private static List<string> Property(nint set, ref SP_DEVINFO_DATA data, int property)
		{
			byte[] buf = new byte[1024];
			if (!SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, buf, buf.Length, out var need))
			{
				if (need <= buf.Length)
				{
					return new List<string>();
				}
				buf = new byte[need];
				if (!SetupDiGetDeviceRegistryProperty(set, ref data, property, out _, buf, buf.Length, out need))
				{
					return new List<string>();
				}
			}
			return ParseMultiSz(buf, need);
		}
	}
}

// One Razer scheduled task. Path is what schtasks calls /TN, e.g. "\\Razer\\Razer Update".
public sealed class RazerTask
{
	public string Path { get; set; }

	// ready | disabled
	public string State { get; set; }
}

// One Razer background service. State: running | auto (starts with Windows) | manual (starts when a program asks for
// it) | disabled | removing (deleted; gone after the next restart).
public sealed class RazerService
{
	public string Name { get; set; }

	public string Label { get; set; }

	public string State { get; set; }

	// A kernel driver (the CPUID driver): deleted rather than disabled.
	public bool Driver { get; set; }

	// It is known to listen on the network or on localhost.
	public bool Network { get; set; }
}

// One plugged-in Razer device that Windows could not start: its Device Manager problem code, and the driver it is
// bound to. The same device shows more than once when several of its interfaces (mouse, keyboard, ...) fail.
public sealed class DeadDevice
{
	public string Name { get; set; }

	// The device instance id (USB\VID_1532&PID_008D\...).
	public string Id { get; set; }

	// Device Manager's problem code (39: driver missing or corrupt, 10: cannot start, ...).
	public int Problem { get; set; }

	// The driver service bound to it ("RzDev_008d", "HidUsb", ...), "" for none.
	public string Service { get; set; }

	public string Label => (string.IsNullOrWhiteSpace(Name) ? "Razer device" : Name.Trim()) + ": Windows error " + Problem + " (" + RazerLeftovers.ProblemText(Problem) + ")";
}
