using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

// What the button page and its editor say a button sends, the ready-made actions and FIND A BUTTON.
public class ButtonEditorTests
{
	private static readonly string[] Ids = new string[] { "Side1", "Side2", "Side3", "Scroll", "M1", "TiltL" };

	private static MouseProfile Profile(params (string Id, string Key, string[] Mods)[] buttons)
	{
		MouseProfile p = new MouseProfile { Name = "Game" };
		foreach ((string id, string key, string[] mods) in buttons)
		{
			p.Buttons[id] = new KeyTarget { Key = key, Mods = mods.ToList() };
		}
		return p;
	}

	// The action bytes a slot write sends for a button.
	private static byte[] Written(MouseProfile p, string id)
	{
		byte code = (byte)OnboardMemory.ButtonCode(id);
		return OnboardMemory.BuildCommands(1, p, out _)
			.Where(c => c.Class == 2 && c.Id == 12 && c.Args[1] == code).Select(c => c.Args.Skip(3).ToArray()).SingleOrDefault();
	}

	[Fact]
	public void AnUnmappedButtonIsLabelledWithTheKeyTheMouseIsGiven()
	{
		MouseProfile empty = Profile();
		foreach ((string id, string key) in OnboardMemory.FactoryButtons)
		{
			Assert.Equal(KeyLabels.Pretty(key), KeyLabels.Factory(id));
			Assert.Equal(OnboardMemory.Action(new KeyTarget { Key = key }, out _, out _), Written(empty, id));
			Assert.Equal(key, ButtonFinder.Sends(empty, id).Key);
		}
		Assert.Equal("1", KeyLabels.Factory("Side1"));
		Assert.Equal("-", KeyLabels.Factory("Side11"));
		Assert.Equal("=", KeyLabels.Factory("Side12"));
		Assert.Equal("Middle click", KeyLabels.Factory("Scroll"));
	}

	[Theory]
	[InlineData("M1")]
	[InlineData("M2")]
	[InlineData("TiltL")]
	[InlineData("TiltR")]
	public void AButtonNothingIsWrittenForHasNoLabel(string id)
	{
		Assert.Null(Written(Profile(), id));
		Assert.Null(KeyLabels.Factory(id));
		Assert.Null(ButtonFinder.Sends(Profile(), id));
	}

	[Theory]
	[InlineData("KEY_HYPHEN", "-")]
	[InlineData("KEY_HYPEN", "-")]
	[InlineData("KEY_LEFT_WIN", "Win")]
	[InlineData("KEY_PRINT_SCREEN", "Print Screen")]
	[InlineData("MOUSE_MIDDLE", "Middle click")]
	[InlineData("DISABLED", "Disabled")]
	[InlineData("MACRO:Heal", "Macro: Heal")]
	public void KeysHavePlainNames(string key, string shown)
	{
		Assert.Equal(shown, KeyLabels.Pretty(key));
	}

	[Fact]
	public void EveryReadyMadeActionIsAKeyTheMouseStoresItself()
	{
		foreach (ReadyAction a in ReadyActions.All)
		{
			KeyTarget t = a.Target();
			Assert.True(OnboardMemory.CanWrite(t), a.Name);
			KeyTarget clean = ProfileOps.ButtonTarget(t.Key, t.Mods);
			Assert.Equal(t.Key, clean.Key);
			Assert.Equal(t.Mods, clean.Mods);
			Assert.Same(a, ReadyActions.Find(t, ReadyActions.All));
		}
	}

	[Fact]
	public void AReadyMadeActionIsFoundWhateverTheModifierOrder()
	{
		KeyTarget t = new KeyTarget { Key = "KEY_S", Mods = new List<string> { "KEY_LEFT_WIN", "KEY_LEFT_SHIFT" } };
		Assert.Equal("Screenshot area", ReadyActions.Find(t, ReadyActions.All).Name);
		Assert.Null(ReadyActions.Find(new KeyTarget { Key = "KEY_S", Mods = new List<string> { "KEY_LEFT_WIN" } }, ReadyActions.All));
		Assert.Null(ReadyActions.Find(new KeyTarget { Key = "KEY_C", Mods = null }, ReadyActions.All));
		Assert.Null(ReadyActions.Find(null, ReadyActions.All));
	}

	[Fact]
	public void AProtectedGameGetsNoActionThatLeavesIt()
	{
		IReadOnlyList<ReadyAction> actions = ReadyActions.For(protectedGame: true);
		Assert.Contains(actions, a => a.Name == "Copy");
		Assert.DoesNotContain(actions, a => a.Mods.Any(m => m.EndsWith("WIN")));
		Assert.Same(ReadyActions.All, ReadyActions.For(protectedGame: false));
	}

	[Fact]
	public void LabelsNameTheActionOrTheKeys()
	{
		MouseProfile p = Profile(("Side1", "KEY_C", new[] { "KEY_LEFT_CTRL" }), ("Side2", "KEY_T", new[] { "KEY_LEFT_ALT" }));
		Assert.Equal("Copy", KeyLabels.For(p, "Side1", "1"));
		Assert.Equal("Alt + T", KeyLabels.For(p, "Side2", "2"));
		Assert.Equal("3", KeyLabels.For(p, "Side3", "3"));
		Assert.Equal("3", KeyLabels.For(null, "Side3", "3"));
	}

	private static List<string> Find(MouseProfile p, params string[] down)
	{
		static (int, bool) Scan(string key) => (Keys2.Vk(key), Keys2.IsExt(Keys2.Vk(key)));
		return ButtonFinder.Match(Ids, id => ButtonFinder.Sends(p, id), Scan, down.Select(Scan).ToHashSet());
	}

	[Fact]
	public void APressFindsTheButtonThatSendsExactlyThoseKeys()
	{
		MouseProfile p = Profile(("Side1", "KEY_C", new[] { "KEY_LEFT_CTRL" }), ("Side2", "KEY_C", new string[0]), ("M1", "MACRO:x", new string[0]), ("TiltL", "KEY_LEFT_CTRL", new string[0]));
		Assert.Equal(new[] { "Side1" }, Find(p, "KEY_LEFT_CTRL", "KEY_C"));
		Assert.Equal(new[] { "Side2" }, Find(p, "KEY_C"));
		Assert.Equal(new[] { "TiltL" }, Find(p, "KEY_LEFT_CTRL"));
		Assert.Equal(new[] { "Side3" }, Find(p, "KEY_3"));
		Assert.Empty(Find(p, "KEY_1"));
	}

	[Fact]
	public void TwoButtonsWithTheSameKeyAreBothFoundAndAMacroButtonByItsTrigger()
	{
		MouseProfile p = Profile(("Side1", "KEY_3", new string[0]), ("Side2", "MACRO:Heal", new string[0]));
		Assert.Equal(new[] { "Side1", "Side3" }, Find(p, "KEY_3"));
		Assert.Equal(new[] { "Side2" }, Find(p, "KEY_F14"));
	}

	[Fact]
	public void TheRunningGameListStartsWithTheLastGame()
	{
		List<RunningGame> list = RunningGames.Order(new[]
		{
			new RunningGame("Notes", "notepad.exe"),
			new RunningGame("Settings", "SystemSettings.exe"),
			new RunningGame("Arma", "arma3.exe"),
			new RunningGame("LiteSynapse", "LiteSynapse.exe"),
			new RunningGame("Zelda", "Zelda.exe"),
			new RunningGame("Zelda launcher", "zelda.EXE")
		}, "ZELDA.exe");
		Assert.Equal(new[] { "Zelda.exe", "arma3.exe", "notepad.exe" }, list.Select(r => r.Exe));
		Assert.Equal("Zelda   (Zelda.exe)", list[0].ToString());
	}

	[Fact]
	public void TheSmallestWindowFitsTheWidestPage()
	{
		UiPrefs p = new UiPrefs { Width = 1000, Height = 720 };
		p.Normalize();
		Assert.Equal(UiPrefs.DefaultWidth, p.Width);
		Assert.Equal(720, p.Height);
		Assert.True(UiPrefs.MinWidth <= UiPrefs.DefaultWidth);
	}

	private static readonly string[] None = new string[0];

	[Fact]
	public void AKeyPressedAloneDropsTheModifiersOfTheLastPress()
	{
		ModifierPick mods = new ModifierPick();
		mods.Load(null);
		mods.Press(new[] { "CTRL" });
		Assert.Equal(new[] { "KEY_LEFT_CTRL" }, mods.Names);
		mods.Press(None);
		Assert.Empty(mods.Names);
	}

	[Fact]
	public void AClickedModifierStaysForAKeyPressedAlone()
	{
		ModifierPick mods = new ModifierPick();
		mods.Load(null);
		mods.Click("CTRL");
		mods.Press(None);
		mods.Press(None);
		Assert.Equal(new[] { "KEY_LEFT_CTRL" }, mods.Names);
		mods.Click("CTRL");
		Assert.Empty(mods.Names);
	}

	[Fact]
	public void AClickedWinStaysWhenTheHeldModifiersGo()
	{
		ModifierPick mods = new ModifierPick();
		mods.Load(null);
		mods.Click("WIN");
		mods.Press(new[] { "CTRL", "SHIFT" });
		Assert.Equal(new[] { "KEY_LEFT_WIN", "KEY_LEFT_CTRL", "KEY_LEFT_SHIFT" }, mods.Names);
		mods.Press(None);
		Assert.Equal(new[] { "KEY_LEFT_WIN" }, mods.Names);
	}

	[Fact]
	public void OpeningAnotherButtonForgetsTheLastPress()
	{
		ModifierPick mods = new ModifierPick();
		mods.Press(new[] { "ALT" });
		mods.Load(new[] { "KEY_RIGHT_CTRL" });
		mods.Press(None);
		Assert.Equal(new[] { "KEY_RIGHT_CTRL" }, mods.Names);
		Assert.True(mods.Has("CTRL"));
		mods.Press(new[] { "CTRL" });
		Assert.Equal(new[] { "KEY_RIGHT_CTRL" }, mods.Names);
	}

	[Fact]
	public void TheKeyListOffersEveryKeyOnceExceptTheMacroTriggers()
	{
		Assert.Equal(new[] { "KEY_TAB", "KEY_ESCAPE", "KEY_PRINT_SCREEN", "KEY_A" }, KeyLabels.Pickable.Take(4));
		Assert.Equal(Keys2.AllNames.Count - 12, KeyLabels.Pickable.Count);
		Assert.Contains("KEY_F12", KeyLabels.Pickable);
		Assert.DoesNotContain("KEY_F13", KeyLabels.Pickable);
		Assert.All(KeyLabels.Pickable, k => Assert.True(OnboardMemory.CanWrite(new KeyTarget { Key = k }), k));
		Assert.Equal(KeyLabels.Pickable.Count, KeyLabels.Pickable.Select(KeyLabels.Pretty).Distinct().Count());
	}
}
