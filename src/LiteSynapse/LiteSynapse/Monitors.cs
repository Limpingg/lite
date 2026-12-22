using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace LiteSynapse;

// The refresh rate each monitor runs at, the highest one it offers at the same resolution, and the graphics chip its
// cable goes into. Read only: LiteSynapse never changes a display setting.
internal static class Monitors
{
	// A display mode as Windows lists it.
	internal readonly record struct Mode(int Width, int Height, int Bits, int Hz);

	// The highest refresh rate offered at the resolution and color depth in use; never less than the current one.
	internal static int BestHz(Mode current, IEnumerable<Mode> offered)
	{
		return offered.Where((Mode m) => m.Width == current.Width && m.Height == current.Height && m.Bits == current.Bits)
			.Select((Mode m) => m.Hz).Append(current.Hz).Max();
	}

	// The cable is in the motherboard, so the processor's own graphics draws this monitor while an NVIDIA card is there.
	internal static bool OnMotherboard(string adapter, IEnumerable<string> allAdapters)
	{
		return Has(adapter, "AMD") && allAdapters.Any((string a) => Has(a, "NVIDIA"));
	}

	private static bool Has(string text, string word)
	{
		return (text ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);
	}

	public static List<MonitorState> Read()
	{
		List<MonitorState> list = new List<MonitorState>();
		List<string> adapters = new List<string>();
		DISPLAY_DEVICE d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
		for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
		{
			// Listed whether or not a monitor is on it: a graphics card with no cable in it is the case to catch.
			adapters.Add(d.DeviceString);
			if ((d.StateFlags & AttachedToDesktop) == 0 || (d.StateFlags & MirroringDriver) != 0)
			{
				continue;
			}
			DEVMODE m = NewMode();
			if (!EnumDisplaySettings(d.DeviceName, CurrentSettings, ref m))
			{
				continue;
			}
			Mode current = ToMode(m);
			List<Mode> offered = new List<Mode>();
			for (int n = 0; EnumDisplaySettings(d.DeviceName, n, ref m); n++)
			{
				if ((m.dmDisplayFlags & Interlaced) == 0)
				{
					offered.Add(ToMode(m));
				}
			}
			list.Add(new MonitorState
			{
				Id = d.DeviceName,
				Main = (d.StateFlags & PrimaryDevice) != 0,
				Adapter = d.DeviceString,
				Width = current.Width,
				Height = current.Height,
				Hz = current.Hz,
				BestHz = BestHz(current, offered)
			});
		}
		foreach (MonitorState s in list)
		{
			s.OnMotherboard = OnMotherboard(s.Adapter, adapters);
		}
		return list;
	}

	private static Mode ToMode(DEVMODE m)
	{
		return new Mode((int)m.dmPelsWidth, (int)m.dmPelsHeight, (int)m.dmBitsPerPel, (int)m.dmDisplayFrequency);
	}

	private static DEVMODE NewMode()
	{
		return new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
	}

	private const int CurrentSettings = -1;

	private const uint AttachedToDesktop = 1;

	private const uint PrimaryDevice = 4;

	private const uint MirroringDriver = 8;

	private const uint Interlaced = 2;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAY_DEVICE
	{
		public int cb;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DeviceName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceString;

		public uint StateFlags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceID;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string DeviceKey;
	}

	// DEVMODEW with the display half of its unions.
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	internal struct DEVMODE
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string dmDeviceName;

		public ushort dmSpecVersion;

		public ushort dmDriverVersion;

		public ushort dmSize;

		public ushort dmDriverExtra;

		public uint dmFields;

		public int dmPositionX;

		public int dmPositionY;

		public uint dmDisplayOrientation;

		public uint dmDisplayFixedOutput;

		public short dmColor;

		public short dmDuplex;

		public short dmYResolution;

		public short dmTTOption;

		public short dmCollate;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string dmFormName;

		public ushort dmLogPixels;

		public uint dmBitsPerPel;

		public uint dmPelsWidth;

		public uint dmPelsHeight;

		public uint dmDisplayFlags;

		public uint dmDisplayFrequency;

		public uint dmICMMethod;

		public uint dmICMIntent;

		public uint dmMediaType;

		public uint dmDitherType;

		public uint dmReserved1;

		public uint dmReserved2;

		public uint dmPanningWidth;

		public uint dmPanningHeight;
	}

	[DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE info, uint flags);

	[DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE info);
}

// One monitor on the desktop.
public sealed class MonitorState
{
	// Windows' name for its output (\\.\DISPLAY1).
	public string Id { get; set; } = "";

	public bool Main { get; set; }

	// The graphics chip that draws it.
	public string Adapter { get; set; } = "";

	public bool OnMotherboard { get; set; }

	public int Width { get; set; }

	public int Height { get; set; }

	public int Hz { get; set; }

	public int BestHz { get; set; }

	// on: at its highest refresh rate; off: more than 1 Hz below it (a mode list can say 239 for 240). A rate of 0 or 1
	// is Windows' word for "the default", which says nothing.
	public string State => (Hz <= 1) ? "unknown" : ((BestHz - Hz > 1) ? "off" : "on");
}
