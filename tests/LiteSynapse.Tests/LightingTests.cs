using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace LiteSynapse.Tests;

public class MouseLightingTests
{
	private static MouseLightingSettings S(string effect, string color = "#00FF00", int brightness = 100)
	{
		return new MouseLightingSettings { Effect = effect, Color = color, Brightness = brightness };
	}

	[Fact]
	public void A_zone_with_its_own_lighting_gets_its_own_commands()
	{
		MouseLightingSettings s = S("static", "#00FF00");
		s.Zones = new Dictionary<string, MouseLightingSettings> { ["logo"] = S("static", "#FF0000", 50) };
		List<MouseLighting.Cmd> cmds = MouseLighting.Commands(s, 2);
		Assert.Equal(6, cmds.Count);
		// Scroll wheel (0x01) and right side (0x10) keep the profile's green; the logo (0x04) is red at 50 %.
		Assert.Equal("020101000001" + "00FF00", Convert.ToHexString(cmds[0].Args));
		Assert.Equal("020401000001" + "FF0000", Convert.ToHexString(cmds[2].Args));
		Assert.Equal("020480", Convert.ToHexString(cmds[3].Args));
		Assert.Equal("021001000001" + "00FF00", Convert.ToHexString(cmds[4].Args));
		Assert.Equal("0210FF", Convert.ToHexString(cmds[5].Args));
		// Each zone can have its own effect too.
		s.Zones["side"] = S("spectrum");
		Assert.Equal("021003", Convert.ToHexString(MouseLighting.Commands(s, 2)[4].Args));
	}

	[Fact]
	public void Zone_settings_are_validated_and_described()
	{
		MouseLightingSettings s = S("static", "#00FF00");
		Assert.Equal("static #00FF00 100%", MouseLighting.Describe(s));
		s.Zones = new Dictionary<string, MouseLightingSettings> { ["scroll"] = S("breathing", "#0000FF", 80) };
		Assert.Equal("scroll breathing #0000FF 80%, logo static #00FF00 100%, side static #00FF00 100%", MouseLighting.Describe(s));
		Assert.Null(MouseLighting.Validate(s));
		s.Zones["scroll"] = S("static", "blue");
		Assert.Contains("scroll wheel", MouseLighting.Validate(s));
		// Unknown zone ids in saved data are ignored, not written.
		s.Zones = new Dictionary<string, MouseLightingSettings> { ["back"] = S("static", "#FF0000") };
		Assert.Equal("static #00FF00 100%", MouseLighting.Describe(s));
		Assert.All(MouseLighting.Commands(s, 1).Where(c => c.Id == 0x02), c => Assert.EndsWith("00FF00", Convert.ToHexString(c.Args)));
	}

	[Theory]
	[InlineData("off", 6, "010400")]
	[InlineData("static", 9, "010401000001102030")]
	[InlineData("breathing", 9, "010402010001102030")]
	[InlineData("spectrum", 6, "010403")]
	[InlineData("Spectrum", 6, "010403")]
	public void Effect_arguments(string effect, int size, string args)
	{
		var (s, a) = MouseLighting.EffectArgs(S(effect, "#102030"), 0x01, 0x04);
		Assert.Equal(size, s);
		Assert.Equal(args, Convert.ToHexString(a));
	}

	[Fact]
	public void Commands_cover_scroll_logo_and_right_side_with_brightness()
	{
		List<MouseLighting.Cmd> cmds = MouseLighting.Commands(S("static", "#FF8000", 40), 3);
		Assert.Equal(new[]
		{
			"0F/02 9 030101000001FF8000", "0F/04 3 030166",
			"0F/02 9 030401000001FF8000", "0F/04 3 030466",
			"0F/02 9 031001000001FF8000", "0F/04 3 031066"
		}, cmds.Select((MouseLighting.Cmd c) => $"{c.Class:X2}/{c.Id:X2} {c.Size} {Convert.ToHexString(c.Args)}"));
		Assert.Equal(new[] { "scroll wheel", "scroll wheel", "logo", "logo", "right side", "right side" }, cmds.Select((MouseLighting.Cmd c) => c.Zone));
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(7, 18)]
	[InlineData(50, 128)]
	[InlineData(100, 255)]
	[InlineData(-5, 0)]
	[InlineData(120, 255)]
	public void Brightness_percent_to_byte(int percent, int value)
	{
		Assert.Equal(value, MouseLighting.ToByte(percent));
	}

	[Theory]
	[InlineData("#00FF00", true, 0, 255, 0)]
	[InlineData("c06000", true, 0xC0, 0x60, 0)]
	[InlineData("#ffc0c0", true, 0xFF, 0xC0, 0xC0)]
	[InlineData("#FFF", false, 0, 0, 0)]
	[InlineData("#GG0000", false, 0, 0, 0)]
	[InlineData("", false, 0, 0, 0)]
	[InlineData(null, false, 0, 0, 0)]
	public void Colour_parsing(string color, bool ok, int r, int g, int b)
	{
		Assert.Equal(ok, MouseLighting.TryParseColor(color, out byte rr, out byte gg, out byte bb));
		Assert.Equal((r, g, b), (rr, gg, bb));
	}

	[Fact]
	public void Validate_needs_a_known_effect_and_a_colour_only_where_used()
	{
		Assert.Null(MouseLighting.Validate(null));
		Assert.Null(MouseLighting.Validate(S("static")));
		Assert.Null(MouseLighting.Validate(S("spectrum", null)));
		Assert.Null(MouseLighting.Validate(S("off", "nonsense")));
		Assert.NotNull(MouseLighting.Validate(S("static", "red")));
		Assert.NotNull(MouseLighting.Validate(S("wave")));
		Assert.Equal(new[] { "off", "static", "breathing", "spectrum" }, MouseLighting.Effects);
	}

	[Fact]
	public void Apply_writes_every_zone_and_names_the_rejected_ones()
	{
		RazerDevice mouse = new RazerDevice
		{
			CommandReply = (byte cls, byte id, byte[] args) => (args[1] == 0x10) ? null : new byte[80]
		};
		string err = MouseLighting.Apply(mouse, S("breathing", "#0000FF", 100));
		Assert.Equal("mouse rejected lighting for right side", err);
		Assert.Equal(6, mouse.Sent.Count);
		Assert.All(mouse.Sent, s => Assert.Equal(MouseLighting.VarStore, s.Args[0]));
		mouse = new RazerDevice();
		Assert.Null(MouseLighting.Apply(mouse, S("spectrum"), storage: 5));
		Assert.All(mouse.Sent, s => Assert.Equal(5, s.Args[0]));
		Assert.Null(MouseLighting.Apply(mouse, null));
		Assert.Null(MouseLighting.Apply(null, S("static")));
	}

	[Fact]
	public void Apply_sends_nothing_for_invalid_settings()
	{
		RazerDevice mouse = new RazerDevice();
		Assert.NotNull(MouseLighting.Apply(mouse, S("static", "#12")));
		Assert.Empty(mouse.Sent);
	}

	[Fact]
	public void Probe_only_reads_and_lists_the_zones_that_answer()
	{
		RazerDevice mouse = new RazerDevice
		{
			CommandReply = (byte cls, byte id, byte[] args) => (args[1] == 0x11) ? null : new byte[80]
		};
		List<(int Id, string Name)> zones = MouseLighting.Probe(mouse);
		Assert.Equal(new[] { 0x00, 0x01, 0x04, 0x10 }, zones.Select(z => z.Id));
		Assert.Equal("All zones", zones[0].Name);
		Assert.Equal(5, mouse.Sent.Count);
		Assert.All(mouse.Sent, s =>
		{
			Assert.Equal(0x0F, s.Class);
			Assert.Equal(0x84, s.Id);
			Assert.Equal(3, s.Size);
			Assert.Equal(0x01, s.Args[0]);
		});
		Assert.Equal(new byte[] { 0x00, 0x01, 0x04, 0x10, 0x11 }, mouse.Sent.Select(s => s.Args[1]));
		Assert.Empty(MouseLighting.Probe(null));
	}

	[Fact]
	public void SwitchingTheLightOffAndOnKeepsTheBrightness()
	{
		MouseLightingSettings naga = new MouseLightingSettings { Brightness = 70 };
		naga.SwitchLight(false);
		Assert.Equal(0, naga.Brightness);
		// Off twice, and through the file: the level is still there.
		naga.SwitchLight(false);
		naga = ProfileOps.Clone(naga).Snapshot();
		naga.SwitchLight(true);
		Assert.Equal(70, naga.Brightness);
	}

	[Fact]
	public void ALightThatWasNeverOnGetsADefaultBrightness()
	{
		MouseLightingSettings naga = new MouseLightingSettings { Brightness = 0 };
		Assert.DoesNotContain("LastBrightness", System.Text.Json.JsonSerializer.Serialize(naga));
		naga.SwitchLight(true);
		Assert.Equal(100, naga.Brightness);
	}
}
