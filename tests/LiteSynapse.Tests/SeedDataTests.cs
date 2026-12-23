using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

// The data a fresh install starts with (installer/seed-data, a copy of LiteSynapse/data) is in the present form:
// the app finds nothing to update in it at its first start, and nothing in it names a keyboard.
public class SeedDataTests : IDisposable
{
	private static readonly string[] Files = new string[6] { "profiles.json", "games.json", "settings.json", "tabs.json", "calibration.json", "onboard.json" };

	private readonly string dir;

	public SeedDataTests()
	{
		dir = Path.Combine(Path.GetTempPath(), "litesynapse-seed-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
		foreach (string file in Files)
		{
			File.Copy(Path.Combine(TestData.SeedDataDir(), file), Path.Combine(dir, file));
		}
	}

	public void Dispose()
	{
		Directory.Delete(dir, recursive: true);
	}

	[Fact]
	public void The_installers_data_is_a_copy_of_the_repos_data()
	{
		foreach (string file in Files)
		{
			Assert.True(File.ReadAllBytes(Path.Combine(TestData.RepoDataDir(), file)).SequenceEqual(File.ReadAllBytes(Path.Combine(TestData.SeedDataDir(), file))),
				file + " differs between LiteSynapse/data and installer/seed-data");
		}
	}

	[Fact]
	public void Nothing_in_it_names_a_keyboard()
	{
		foreach (string file in Files)
		{
			Assert.DoesNotContain("keyboard", File.ReadAllText(Path.Combine(dir, file)), StringComparison.OrdinalIgnoreCase);
		}
	}

	[Fact]
	public void The_first_start_finds_nothing_to_update()
	{
		ProfileStore store = Cfg.Load<ProfileStore>(Path.Combine(dir, "profiles.json"));
		List<GameRule> games = Cfg.Load<List<GameRule>>(Path.Combine(dir, "games.json"));
		AppSettings settings = Cfg.Load<AppSettings>(Path.Combine(dir, "settings.json"));
		Assert.Equal(47, store.Mouse.Count);
		Assert.Equal(47, games.Count);
		Assert.Equal(DataMigrations.CurrentVersion, store.MigrationVersion);
		DataMigrations.Result r = DataMigrations.Run(store, games, settings);
		Assert.False(r.Changed, r.ToString());
		Assert.False(r.SettingsChanged);
		Assert.Empty(r.Notes);
	}

	// The side button that sent the Up arrow to run "W Jumpthrow" runs that macro itself, and the macro is there.
	[Fact]
	public void The_macro_button_names_a_macro_that_exists()
	{
		ProfileStore store = Cfg.Load<ProfileStore>(Path.Combine(dir, "profiles.json"));
		List<(string Profile, string Button, string Macro)> buttons = new List<(string, string, string)>();
		foreach (MouseProfile p in store.Mouse)
		{
			foreach (KeyValuePair<string, KeyTarget> b in p.Buttons)
			{
				if (b.Value?.Key != null && b.Value.Key.StartsWith(KeyTarget.MacroPrefix, StringComparison.Ordinal))
				{
					buttons.Add((p.Name, b.Key, b.Value.Key.Substring(KeyTarget.MacroPrefix.Length)));
				}
			}
		}
		Assert.Contains(("dealer", "Side4", "W Jumpthrow"), buttons);
		Assert.All(buttons, ((string Profile, string Button, string Macro) b) => Assert.Contains(store.Macros, (Macro m) => m.Name == b.Macro && m.Steps.Count > 0));
	}

	[Fact]
	public void The_saved_tab_order_names_only_tabs_there_are()
	{
		List<int> saved = Cfg.Load<List<int>>(Path.Combine(dir, "tabs.json"));
		Assert.Equal(new[] { 0, 3, 1, 2, 5, 6 }, saved);
		Assert.Equal(saved, TabOrder.Clean(saved));
	}
}
