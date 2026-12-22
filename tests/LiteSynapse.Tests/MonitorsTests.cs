using System.Runtime.InteropServices;
using Xunit;

namespace LiteSynapse.Tests;

public class MonitorsTests
{
	[Fact]
	public void OnlyModesAtTheSameResolutionAndColorDepthCount()
	{
		Monitors.Mode now = new Monitors.Mode(2560, 1440, 32, 60);
		Assert.Equal(240, Monitors.BestHz(now, new[]
		{
			now, new Monitors.Mode(2560, 1440, 32, 240), new Monitors.Mode(1920, 1080, 32, 540), new Monitors.Mode(2560, 1440, 16, 360)
		}));
		Assert.Equal(60, Monitors.BestHz(now, new Monitors.Mode[0]));
	}

	[Theory]
	[InlineData(60, 240, "off")]
	[InlineData(240, 240, "on")]
	// 239.76 Hz is listed as 239.
	[InlineData(239, 240, "on")]
	[InlineData(238, 240, "off")]
	[InlineData(0, 240, "unknown")]
	[InlineData(1, 1, "unknown")]
	public void AMonitorBelowItsHighestRateIsOff(int hz, int best, string state)
	{
		Assert.Equal(state, new MonitorState { Hz = hz, BestHz = best }.State);
	}

	[Fact]
	public void AMonitorOnTheMotherboardIsNoticedOnlyNextToAnNvidiaCard()
	{
		const string amd = "AMD Radeon(TM) Graphics";
		const string card = "NVIDIA GeForce RTX 4090";
		Assert.True(Monitors.OnMotherboard(amd, new[] { card, amd }));
		Assert.False(Monitors.OnMotherboard(card, new[] { card, amd }));
		Assert.False(Monitors.OnMotherboard(amd, new[] { amd }));
	}

	[Fact]
	public void TheDisplayModeHasWindowsLayout()
	{
		Assert.Equal(220, Marshal.SizeOf<Monitors.DEVMODE>());
		Assert.Equal(184, (int)Marshal.OffsetOf<Monitors.DEVMODE>("dmDisplayFrequency"));
	}
}
