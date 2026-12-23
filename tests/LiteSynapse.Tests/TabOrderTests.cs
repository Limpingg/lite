using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

// The window's top tabs by number, and data/tabs.json: the order the user dragged them into. The numbers in that
// file never change their meaning, so a file of any version reads right. 4 was the BlackWidow keyboard's tab.
public class TabOrderTests : IDisposable
{
	private readonly string dir;

	public TabOrderTests()
	{
		dir = Path.Combine(Path.GetTempPath(), "litesynapse-tabs-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(dir);
	}

	public void Dispose()
	{
		Directory.Delete(dir, recursive: true);
	}

	private static string[] Names(IEnumerable<int> order)
	{
		return order.Select((int n) => TabOrder.Tabs[n].text).ToArray();
	}

	// tabs.json with this text, read the way the window reads it.
	private List<int> Read(string json)
	{
		string path = Path.Combine(dir, "tabs.json");
		File.WriteAllText(path, json);
		return TabOrder.Clean(Cfg.Load<List<int>>(path));
	}

	[Fact]
	public void Every_tab_keeps_the_number_it_always_had()
	{
		// What 1.2.34 and every version before it called them, in this order: Home, Macro, Linked Games, Naga,
		// BlackWidow, Settings, Performance. The fifth is gone and its number is not handed to another tab.
		Assert.Equal(new[] { "Home", "Macro", "Linked Games", "Naga", null, "Settings", "Performance" }, TabOrder.Tabs.Select(((string text, string glyph) t) => t.text));
		Assert.Null(TabOrder.Tabs[4].glyph);
		Assert.Equal(new[] { true, true, true, true, false, true, true }, Enumerable.Range(0, 7).Select(TabOrder.IsTab));
		Assert.False(TabOrder.IsTab(-1));
		Assert.False(TabOrder.IsTab(7));
		Assert.False(TabOrder.IsTab(int.MaxValue));
		Assert.False(TabOrder.IsTab(int.MinValue));
		// Every tab has its own letter in the round badge.
		string[] glyphs = TabOrder.Tabs.Where(((string text, string glyph) t) => t.text != null).Select(((string text, string glyph) t) => t.glyph).ToArray();
		Assert.Equal(6, glyphs.Distinct().Count());
		Assert.All(glyphs, (string g) => Assert.False(string.IsNullOrEmpty(g)));
	}

	// The user's own file, written by 1.2.34: Home, Naga, Macro, Linked Games, BlackWidow, Settings. Performance was
	// added after the file was saved and so came last.
	[Fact]
	public void The_users_saved_order_survives_without_the_keyboard_tab()
	{
		List<int> order = Read("[\r\n  0,\r\n  3,\r\n  1,\r\n  2,\r\n  4,\r\n  5\r\n]");
		Assert.Equal(new[] { 0, 3, 1, 2, 5, 6 }, order);
		Assert.Equal(new[] { "Home", "Naga", "Macro", "Linked Games", "Settings", "Performance" }, Names(order));
	}

	[Fact]
	public void The_file_in_the_repo_written_by_the_old_version_reads_the_same()
	{
		string old = Path.Combine(TestData.OldDataDir(), "tabs.json");
		Assert.Equal(new[] { 0, 3, 1, 2, 4, 5 }, Cfg.Load<List<int>>(old));
		Assert.Equal(new[] { "Home", "Naga", "Macro", "Linked Games", "Settings", "Performance" }, Names(TabOrder.Clean(Cfg.Load<List<int>>(old))));
	}

	[Theory]
	// An old file with all seven tabs, Performance dragged to the front and the keyboard's tab in the middle.
	[InlineData("[6,0,4,3,1,2,5]", new[] { 6, 0, 3, 1, 2, 5 })]
	// The keyboard's tab first, or last.
	[InlineData("[4,0,1,2,3,5,6]", new[] { 0, 1, 2, 3, 5, 6 })]
	[InlineData("[5,6,3,2,1,0,4]", new[] { 5, 6, 3, 2, 1, 0 })]
	// A file that never had the keyboard's tab in it (written by this version, or an old one cut short).
	[InlineData("[0,3,1,2,5,6]", new[] { 0, 3, 1, 2, 5, 6 })]
	[InlineData("[6,5,3,2,1,0]", new[] { 6, 5, 3, 2, 1, 0 })]
	[InlineData("[3,0]", new[] { 3, 0, 1, 2, 5, 6 })]
	[InlineData("[5]", new[] { 5, 0, 1, 2, 3, 6 })]
	// Only the keyboard's tab.
	[InlineData("[4]", new[] { 0, 1, 2, 3, 5, 6 })]
	// A tab named twice counts where it is named first.
	[InlineData("[3,3,0,3,1,0,2,5,5,6,4,4]", new[] { 3, 0, 1, 2, 5, 6 })]
	[InlineData("[6,6,6,6]", new[] { 6, 0, 1, 2, 3, 5 })]
	// Numbers that are no tab.
	[InlineData("[7,0,-1,3,99,1,2,-2147483648,5,2147483647,6]", new[] { 0, 3, 1, 2, 5, 6 })]
	[InlineData("[100,200,-5]", new[] { 0, 1, 2, 3, 5, 6 })]
	// Nothing saved.
	[InlineData("[]", new[] { 0, 1, 2, 3, 5, 6 })]
	public void A_saved_order_is_made_good_for_the_tabs_there_are(string json, int[] expected)
	{
		List<int> order = Read(json);
		Assert.Equal(expected, order);
		// Always each tab once, and never the number that is no tab.
		Assert.Equal(new[] { 0, 1, 2, 3, 5, 6 }, order.OrderBy((int n) => n));
		// Reading what was read changes nothing, however often.
		Assert.Equal(expected, TabOrder.Clean(order));
		Assert.Equal(expected, TabOrder.Clean(TabOrder.Clean(TabOrder.Clean(order))));
		// Saved and read again (the window saves the order when a tab is dragged).
		string path = Path.Combine(dir, "tabs.json");
		Cfg.Save(path, order);
		Assert.Equal(expected, TabOrder.Clean(Cfg.Load<List<int>>(path)));
		Assert.Equal(expected, Cfg.Load<List<int>>(path));
	}

	// A file that is damaged, empty, or holds something that is no list of numbers: the usual order, no error.
	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("null")]
	[InlineData("[0,3,1")]
	[InlineData("[0,,1]")]
	[InlineData("{}")]
	[InlineData("{\"Order\":[0,3,1,2,4,5]}")]
	[InlineData("5")]
	[InlineData("\"0,3,1,2,4,5\"")]
	[InlineData("[\"Home\",\"Naga\"]")]
	[InlineData("[0.5,1.5]")]
	[InlineData("[0,3,null,1]")]
	[InlineData("[[0,3],[1,2]]")]
	[InlineData("[99999999999999999999]")]
	[InlineData("not json at all")]
	[InlineData("\u0000\u0000\u0000\u0000")]
	public void A_damaged_or_odd_file_gives_the_usual_order(string text)
	{
		Assert.Equal(new[] { 0, 1, 2, 3, 5, 6 }, Read(text));
		// The file that could not be read is kept aside, not thrown away (Cfg.Load), unless it only said "nothing".
		bool unreadable = text.Trim() != "null";
		Assert.Equal(unreadable, Directory.GetFiles(dir, "tabs.json.corrupt-*").Length == 1);
	}

	[Fact]
	public void No_file_and_no_list_give_the_usual_order()
	{
		Assert.Equal(new[] { 0, 1, 2, 3, 5, 6 }, TabOrder.Clean(Cfg.Load<List<int>>(Path.Combine(dir, "never-saved.json"))));
		Assert.Equal(new[] { 0, 1, 2, 3, 5, 6 }, TabOrder.Clean(null));
		Assert.Equal(new[] { "Home", "Macro", "Linked Games", "Naga", "Settings", "Performance" }, Names(TabOrder.Clean(null)));
		// The list given is not the list returned: the saved one is never changed behind the caller's back.
		List<int> saved = new List<int> { 0, 3, 1, 2, 4, 5 };
		Assert.NotSame(saved, TabOrder.Clean(saved));
		Assert.Equal(new[] { 0, 3, 1, 2, 4, 5 }, saved);
	}

	// A version that adds a tab later (number 7) reads this version's file the same way: the new tab comes last and
	// the order chosen stays. And this version reads that version's file without its tab.
	[Fact]
	public void A_tab_added_later_comes_last_and_one_this_version_lacks_is_left_out()
	{
		(string, string)[] later = TabOrder.Tabs.Concat(new (string, string)[] { ("New", "X") }).ToArray();
		Assert.Equal(new[] { 0, 3, 1, 2, 5, 6, 7 }, TabOrder.Clean(new[] { 0, 3, 1, 2, 5, 6 }, later));
		Assert.Equal(new[] { 0, 3, 1, 2, 5, 6, 7 }, TabOrder.Clean(new[] { 0, 3, 1, 2, 4, 5 }, later));
		Assert.Equal(new[] { 7, 0, 3, 1, 2, 5, 6 }, TabOrder.Clean(new[] { 7, 0, 3, 1, 2, 5, 6 }, later));
		Assert.Equal(new[] { 0, 3, 1, 2, 5, 6 }, TabOrder.Clean(new[] { 7, 0, 3, 1, 2, 5, 6 }));
		Assert.True(TabOrder.IsTab(7, later));
		Assert.False(TabOrder.IsTab(4, later));
	}
}
