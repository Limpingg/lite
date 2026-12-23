using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

public class LogTailTests
{
	[Fact]
	public void Nothing_new_adds_nothing()
	{
		Assert.Equal("", LogTail.Added("one\r\ntwo", "one\r\ntwo"));
	}

	[Fact]
	public void Only_the_new_lines_are_added()
	{
		Assert.Equal("\r\nthree", LogTail.Added("one\r\ntwo", "one\r\ntwo\r\nthree"));
	}

	[Theory]
	[InlineData(null, "one")]
	[InlineData("", "one")]
	[InlineData("one\r\ntwo", "something else")]
	[InlineData("one\r\ntwo", "")]
	public void Shown_from_scratch_when_it_does_not_go_on_from_what_is_shown(string shown, string now)
	{
		Assert.Null(LogTail.Added(shown, now));
	}

	// Lines leave at the top as new ones arrive, many of them alike: the box must always end with exactly the log's last lines.
	[Fact]
	public void Whatever_is_written_the_box_ends_with_the_log()
	{
		Random rnd = new Random(7);
		List<string> log = new List<string>();
		string shown = null;
		int added = 0;
		for (int i = 0; i < 3000; i++)
		{
			for (int n = rnd.Next(4); n > 0; n--)
			{
				log.Add(rnd.Next(3) == 0 ? "the same line again" : "line " + rnd.Next(50) + new string('x', rnd.Next(200)));
			}
			string now = string.Join("\r\n", log.TakeLast(40));
			string more = LogTail.Added(shown, now);
			added += more != null ? 1 : 0;
			shown = more == null ? now : shown + more;
			Assert.EndsWith(now, shown);
		}
		Assert.True(added > 2500, "added " + added);
	}
}
