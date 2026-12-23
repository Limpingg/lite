using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace LiteSynapse.Tests;

public class InputQuietTests
{
	private int now;

	private InputQuiet Quiet(Func<bool> held, Func<int> idle)
	{
		return new InputQuiet(held, idle, (int ms) => now += ms);
	}

	[Fact]
	public void ASwitchWaitsForTheClickToEnd()
	{
		Assert.Equal(120, Quiet(() => now < 120, () => 0).WaitReleased());
	}

	[Fact]
	public void NothingHeldMeansNoWait()
	{
		Assert.Equal(0, Quiet(() => false, () => 0).WaitReleased());
	}

	// Holding W while the game comes to the front must not keep the wrong buttons for long.
	[Fact]
	public void AKeyHeldForLongIsNotWaitedForForever()
	{
		Assert.Equal(InputQuiet.MaxHeldMs, Quiet(() => true, () => 0).WaitReleased());
	}

	[Fact]
	public void AWritePausesWhileTheMouseMovesButStillFinishes()
	{
		Func<bool> ask = Quiet(() => false, () => 0).Paced(null, () => false);
		for (int i = 0; i < 40; i++)
		{
			Assert.False(ask());
		}
		Assert.Equal(InputQuiet.MaxPauseMs, now);
	}

	[Fact]
	public void AWriteAGameWaitsForDoesNotPause()
	{
		Assert.False(Quiet(() => false, () => 0).Paced(null, () => true)());
		Assert.Equal(0, now);
	}

	[Fact]
	public void AGameThatStartsEndsThePauseAndStopsTheWrite()
	{
		Assert.True(Quiet(() => false, () => 0).Paced(() => now >= 50, () => now >= 50)());
		Assert.Equal(50, now);
	}

	[Fact]
	public void GoingBackToTheUsersSlotWaitsToo()
	{
		string table = Path.Combine(Path.GetTempPath(), "litesynapse-quiet-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			RazerDevice dev = new RazerDevice { ActiveSlot = 3 };
			LiveProfile live = new LiveProfile(table);
			Assert.Null(live.Apply(dev, Profile("a")));
			int before = -1;
			live.BeforeSwitch = () => before = dev.SlotSwitches.Count;
			Assert.Null(live.Restore(dev));
			Assert.Equal(1, before);
			Assert.Equal(2, dev.SlotSwitches.Count);
			before = -1;
			Assert.Null(live.Restore(dev));
			Assert.Equal(-1, before);
		}
		finally
		{
			File.Delete(table);
		}
	}

	private static MouseProfile Profile(string name)
	{
		return new MouseProfile { Name = name, Dpi = 800, DpiStages = new List<int> { 800 }, DpiActive = 1 };
	}

	// The wait comes before the switch, not after; and when another profile is wanted by then, nothing is switched.
	[Fact]
	public void TheMouseChangesSlotOnlyAfterTheWait()
	{
		string table = Path.Combine(Path.GetTempPath(), "litesynapse-quiet-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			RazerDevice dev = new RazerDevice { ActiveSlot = 3 };
			int before = -1;
			bool stale = false;
			LiveProfile live = new LiveProfile(table) { BeforeSwitch = () => before = dev.SlotSwitches.Count };
			Assert.Null(live.Apply(dev, Profile("a")));
			Assert.Equal(0, before);
			Assert.Single(dev.SlotSwitches);

			before = -1;
			Assert.Null(live.Apply(dev, Profile("a")));
			Assert.Equal(-1, before);

			live.BeforeSwitch = () => stale = true;
			Assert.NotNull(live.Apply(dev, Profile("b"), abort: () => stale));
			Assert.True(live.Aborted);
			Assert.Single(dev.SlotSwitches);
		}
		finally
		{
			File.Delete(table);
		}
	}
}
