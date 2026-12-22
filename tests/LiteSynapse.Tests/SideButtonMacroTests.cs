using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

public class SideButtonMacroTests
{
	private static Macro Mac(string name) => new Macro { Name = name, Steps = new List<MacroStep> { new MacroStep { Vk = 65, Down = true }, new MacroStep { Vk = 65 } } };

	private static MouseProfile Naga(params (string Id, string Key)[] b) =>
		new MouseProfile { Name = "Game", Buttons = b.ToDictionary(x => x.Id, x => new KeyTarget { Key = x.Key }) };

	private static byte[] Written(MouseProfile p, int code) =>
		OnboardMemory.BuildCommands(1, p).Single(c => c.Class == 2 && c.Id == 12 && c.Args[1] == code).Args;

	[Fact]
	public void EachSideButtonHasItsOwnTriggerAndSlot()
	{
		int[] slots = Enumerable.Range(1, 12).Select(n => MacroEdit.MacroSlot(Keys2.Vk(KeyTarget.MacroTrigger("Side" + n)))).ToArray();
		Assert.Equal(Enumerable.Range(4, 12), slots);
		Assert.Equal(new[] { 0, 1, 2, 3 }, new[] { 37, 38, 39, 40 }.Select(MacroEdit.MacroSlot));
		Assert.Equal(-1, MacroEdit.MacroSlot(65));
		Assert.Equal(-1, MacroEdit.MacroSlot(123));
		Assert.Null(KeyTarget.MacroTrigger("Scroll"));
		Assert.Null(KeyTarget.MacroTrigger("Side13"));
	}

	[Fact]
	public void TheMouseIsWrittenWithTheTriggerKey()
	{
		MouseProfile p = Naga(("Side1", "MACRO:Heal"), ("Side12", "MACRO:Heal"));
		Assert.Equal(new byte[] { 1, 64, 0, 2, 2, 0, 0x68 }, Written(p, 64));
		Assert.Equal(new byte[] { 1, 75, 0, 2, 2, 0, 0x73 }, Written(p, 75));
		// Another macro on the same button needs no new write.
		Assert.Equal(OnboardSlots.ContentHash(p), OnboardSlots.ContentHash(Naga(("Side1", "MACRO:Other"), ("Side12", "MACRO:Heal"))));
		Assert.NotEqual(OnboardSlots.ContentHash(p), OnboardSlots.ContentHash(Naga(("Side1", "KEY_1"), ("Side12", "MACRO:Heal"))));
	}

	[Fact]
	public void SideButtonsAndArrowsArmTheirMacros()
	{
		Dictionary<string, Macro> byName = new Dictionary<string, Macro> { ["Heal"] = Mac("Heal"), ["Run"] = Mac("Run"), ["Empty"] = new Macro { Name = "Empty", Steps = new List<MacroStep>() } };
		KbProfile kb = new KbProfile { MacroKeys = new Dictionary<string, string> { ["KEY_UP_ARROW"] = "Run" } };
		Macro[] s = MacroEdit.MacroTriggers(kb, Naga(("Side3", "MACRO:Heal"), ("Side4", "MACRO:Gone"), ("Side5", "MACRO:Empty"), ("Side6", "KEY_F18")), byName);
		Assert.Equal("Run", s[1].Name);
		Assert.Equal("Heal", s[6].Name);
		Assert.Equal(2, s.Count(m => m != null));
		Assert.All(MacroEdit.MacroTriggers(null, null, byName), Assert.Null);
	}

	[Fact]
	public void TheEngineGetsMacroButtonsWhileTheMouseRunsTheProfileItself()
	{
		MouseProfile p = Naga(("Side1", "MACRO:Heal"));
		EngineInputs e = ServicePlan.Engine(p, null, gameInFront: true, mouseOnboard: true, competitiveSafe: false, "Game", suspended: false);
		Assert.Null(e.Mouse);
		Assert.Same(p, e.MacroMouse);
		Assert.False(e.IsOff);
		Assert.True(ServicePlan.Engine(Naga(("Side1", "KEY_1")), null, gameInFront: true, mouseOnboard: true, competitiveSafe: false, "Game", suspended: false).IsOff);
		// Competitive safe still blocks an anti-cheat game in front.
		Assert.True(ServicePlan.Engine(p, null, gameInFront: true, mouseOnboard: true, competitiveSafe: true, "CS2", suspended: false, foregroundExe: "cs2.exe").IsOff);
	}

	[Fact]
	public void RenameAndDeleteFollowTheButtons()
	{
		ProfileStore s = new ProfileStore { Mouse = new List<MouseProfile> { Naga(("Side2", "MACRO:Heal"), ("Side3", "KEY_W")) }, Keyboard = new List<KbProfile>(), Macros = new List<Macro> { Mac("Heal") } };
		Assert.Equal("side button 2 in \"Game\"", Assert.Single(MacroEdit.Bindings(s, "Heal")));
		Assert.Single(MacroEdit.Rename(s, "Heal", "Heal 2"));
		Assert.Equal("MACRO:Heal 2", s.Mouse[0].Buttons["Side2"].Key);
		MacroEdit.Delete(s, "Heal 2");
		Assert.False(s.Mouse[0].Buttons.ContainsKey("Side2"));
		Assert.Equal("KEY_W", s.Mouse[0].Buttons["Side3"].Key);
	}
}
