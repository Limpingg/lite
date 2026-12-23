using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

// The same rules as the other tests, held through long random histories. Each seed is one repeatable run.
public class RandomizedTests
{
	public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 100).Select((int i) => new object[] { i });

	private static MouseProfile Profile(string name, int side, int dpi, string color)
	{
		return new MouseProfile
		{
			Name = name,
			Dpi = dpi,
			DpiStages = new List<int> { dpi },
			DpiActive = 1,
			Buttons = new Dictionary<string, KeyTarget> { ["Side1"] = new KeyTarget { Key = "KEY_" + side } },
			Lighting = new MouseLightingSettings { Effect = "static", Color = color, Brightness = 100 }
		};
	}

	// Game starts and ends, alt-tabs that stop a write, a mouse that stops answering, replugs, slots changed on the mouse:
	// the user's slots are never written, nor the slot in use, and what runs is always the profile that was asked for.
	[Theory]
	[MemberData(nameof(Seeds))]
	public void TheMouseAlwaysRunsTheProfileThatWasAskedFor(int seed)
	{
		Random rnd = new Random(seed);
		string table = Path.Combine(Path.GetTempPath(), "litesynapse-random-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			RazerDevice dev = new RazerDevice { ActiveSlot = rnd.Next(1, 6) };
			int failing = 0;
			dev.CommandReply = (byte cls, byte id, byte[] args) => (failing > 0 && rnd.Next(100) < failing) ? null : new byte[80];
			dev.RawStatus = (byte cls, byte id, byte[] args) => (failing > 0 && rnd.Next(100) < failing) ? 3 : 2;
			List<MouseProfile> profiles = Enumerable.Range(1, 4)
				.Select((int i) => Profile("P" + i, i, 400 * i, i % 2 == 0 ? "#FF0000" : "#00FF00")).ToList();
			// The mouse is in use all the time: buttons go down and up, the hand moves.
			bool held = false;
			InputQuiet quiet = new InputQuiet(() => held = rnd.Next(4) != 0, () => rnd.Next(300), (int _) => { });
			LiveProfile Start()
			{
				return new LiveProfile(table) { BeforeSwitch = () => quiet.WaitReleased(), PaceWrite = (Func<bool> a) => quiet.Paced(a, () => false) };
			}
			LiveProfile live = Start();
			string[] holds = new string[6];
			int seen = 0;
			// What the slot writes since the last call did. ok: the write was finished.
			void Track(int active, bool ok, MouseProfile p)
			{
				List<int> slots = dev.Sent.Skip(seen).Where(s => s.Class == 5 && s.Id == 2).Select(s => (int)s.Args[0]).Distinct().ToList();
				seen = dev.Sent.Count;
				foreach (int slot in slots)
				{
					Assert.True(slot <= 2, $"wrote the user's slot {slot}");
					Assert.NotEqual(active, slot);
					holds[slot] = ok ? OnboardSlots.ContentHash(p) : null;
				}
			}
			for (int step = 0; step < 150; step++)
			{
				failing = rnd.Next(5) == 0 ? 3 : 0;
				dev.SlotSwitchFails = rnd.Next(12) == 0;
				MouseProfile p = profiles[rnd.Next(profiles.Count)];
				int active = dev.ActiveSlot.Value;
				switch (rnd.Next(10))
				{
				case 0:
					// The mouse's own profile button.
					dev.ActiveSlot = rnd.Next(1, 6);
					break;
				case 1:
					live.Forget();
					break;
				case 2:
					// The app was restarted.
					live = Start();
					break;
				case 3:
					live.Restore(dev);
					Track(active, false, p);
					break;
				case 4:
					string done = live.Prewrite(dev, p, rnd.Next(3) == 0 ? () => rnd.Next(40) == 0 : null);
					Track(active, done == null, p);
					break;
				case 5:
					// The user edits a profile.
					p.Dpi = 100 * rnd.Next(1, 100);
					p.DpiStages = new List<int> { p.Dpi };
					break;
				default:
					string err = live.Apply(dev, p, abort: rnd.Next(4) == 0 ? () => rnd.Next(40) == 0 : null);
					Track(active, live.Wrote, p);
					if (err == null)
					{
						Assert.InRange(dev.ActiveSlot.Value, 1, 2);
						Assert.Equal(OnboardSlots.ContentHash(p), holds[dev.ActiveSlot.Value]);
						Assert.Equal(dev.ActiveSlot.Value, live.LiveSlot);
					}
					else
					{
						Assert.Equal(active, dev.ActiveSlot.Value);
					}
					break;
				}
			}
		}
		finally
		{
			foreach (string f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(table) + "*"))
			{
				File.Delete(f);
			}
		}
	}

	// Whatever else is set: with an anti-cheat game in front there is no hook, no remap and no macro.
	[Fact]
	public void NoSettingTurnsAnythingOnInAnAntiCheatGame()
	{
		MouseProfile macro = Profile("x", 1, 800, "#00FF00");
		macro.Buttons["Side1"] = new KeyTarget { Key = "MACRO:Jumpthrow" };
		List<string> exes = AntiCheat.Profiles.SelectMany(DefaultGames.ExesFor).Distinct().ToList();
		Assert.Contains("cs2.exe", exes);
		bool[] both = { false, true };
		foreach (string exe in exes.Concat(exes.Select((string e) => e.ToUpperInvariant())))
		{
			foreach (string profile in new[] { null, "", "x", "CS2" })
			{
				for (int bits = 0; bits < 64; bits++)
				{
					EngineInputs e = ServicePlan.Engine(macro, (bits & 1) != 0, (bits & 2) != 0, profile, (bits & 4) != 0,
						pickedByHand: (bits & 8) != 0, foregroundExe: exe, macrosEverywhere: (bits & 16) != 0, ruleHasAntiCheat: (bits & 32) != 0);
					Assert.True(e.IsOff, exe + " " + profile + " " + bits);
				}
			}
		}
	}

	// Adding, copying, renaming, deleting and linking in any order never leaves a link to something that is gone (a game
	// rule to a profile, a side button to a macro), and a game that was protected stays protected for as long as it is
	// linked.
	[Theory]
	[MemberData(nameof(Seeds))]
	public void ProfilesAndGamesStayConsistent(int seed)
	{
		Random rnd = new Random(seed);
		ProfileStore s = new ProfileStore
		{
			Mouse = new List<MouseProfile> { Profile("CS2", 1, 800, "#00FF00"), Profile("desktop", 2, 800, "#00FF00") },
			Macros = new List<Macro> { new Macro { Name = "m", Steps = new List<MacroStep>() } }
		};
		string[] sideButtons = Enumerable.Range(1, 12).Select((int n) => "Side" + n).ToArray();
		List<GameRule> games = new List<GameRule> { new GameRule { Profile = "CS2", Exes = new List<string> { "cs2.exe" } } };
		GameRule cs2 = games[0];
		string[] names = { "CS2", "cs2 ", "a", "A", "Valorant", "", "  ", "con", "x/y", new string('n', 80), "é ü" };
		string Any(IEnumerable<string> l) => l.OrderBy((string _) => rnd.Next()).FirstOrDefault() ?? "none";
		for (int step = 0; step < 200; step++)
		{
			string mouse = Any(s.Mouse.Select((MouseProfile p) => p.Name));
			string macro = Any(s.Macros.Select((Macro m) => m.Name));
			string name = names[rnd.Next(names.Length)];
			try
			{
				switch (rnd.Next(12))
				{
				case 0: ProfileOps.AddMouse(s, name, s.Mouse[0]); break;
				case 1: ProfileOps.DuplicateMouse(s, mouse); break;
				case 2: ProfileOps.RenameMouse(s, games, mouse, name); break;
				case 3: if (s.Mouse.Count > 1) { ProfileOps.DeleteMouse(s, games, mouse); } break;
				case 4: ProfileOps.SaveMacro(s, null, ProfileOps.CleanMacro(name, new List<MacroStep>())); break;
				case 5: ProfileOps.SaveMacro(s, macro, ProfileOps.CleanMacro(name, new List<MacroStep>())); break;
				case 6: if (s.Macros.Count > 1) { ProfileOps.DeleteMacro(s, macro); } break;
				case 7: ProfileOps.AddGameWithProfile(s, games, s.Mouse[0], "Some Game.exe"); break;
				case 8: ProfileOps.SetGameExes(s, games, mouse, new[] { "some.exe", name }); break;
				case 9: ProfileOps.SetButton(ProfileOps.FindMouse(s, mouse), sideButtons, sideButtons[rnd.Next(12)], KeyTarget.MacroPrefix + macro, null); break;
				case 10: ProfileOps.RemoveGame(games, mouse); break;
				case 11: ProfileOps.AddGame(s, games, mouse); break;
				}
			}
			catch (OpError)
			{
				// Refused with a message, which is an answer too. Nothing may be half done, checked below.
			}
			Assert.All(s.Mouse, (MouseProfile p) => Assert.Equal(p.Name.Trim(), p.Name));
			Assert.Equal(s.Mouse.Count, s.Mouse.Select((MouseProfile p) => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
			Assert.Equal(s.Macros.Count, s.Macros.Select((Macro m) => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
			Assert.All(games, (GameRule g) => Assert.Contains(s.Mouse, (MouseProfile p) => p.Name == g.Profile));
			Assert.All(s.Mouse.SelectMany((MouseProfile p) => p.Buttons.Values).Where((KeyTarget t) => KeyTarget.IsMacro(t.Key)),
				(KeyTarget t) => Assert.Contains(s.Macros, (Macro m) => m.Name == KeyTarget.MacroName(t.Key)));
			if (games.Contains(cs2))
			{
				Assert.True(ServicePlan.BlockedByAntiCheat(true, cs2.Profile, "renamed.exe", cs2.HasAntiCheat), "CS2 lost its protection as " + cs2.Profile);
			}
		}
	}

	// Any file name typed or stored gives a name Windows accepts.
	[Theory]
	[MemberData(nameof(Seeds))]
	public void ExportNamesAreAlwaysValid(int seed)
	{
		Random rnd = new Random(seed);
		string n = ProfileOps.SafeFileName(new string(Enumerable.Range(0, rnd.Next(0, 40)).Select((int _) => (char)rnd.Next(1, 200)).ToArray()));
		Assert.NotEmpty(n);
		Assert.DoesNotContain(n, (char c) => c < ' ' || "<>:\"/\\|?*".Contains(c));
		Assert.Equal(n.Trim().TrimEnd('.'), n);
	}
}
