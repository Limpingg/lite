using System;
using Xunit;

namespace LiteSynapse.Tests;

// The rules that keep drawing sharp: lines on whole pixels, and the logo never resized by a few pixels.
public class PixelsTests
{
	// How much of pixel p a line covers whose middle is at `middle` and which is `width` wide, on a drawing where
	// pixel p is the square from p to p + 1 (what Theme.Quality sets).
	private static float Covered(float middle, float width, int p)
	{
		float from = Math.Max(p, middle - width / 2f), to = Math.Min(p + 1, middle + width / 2f);
		return Math.Max(0f, to - from);
	}

	// Where a renderer without smoothing puts the same line: Wine rounds the middle, a half going up.
	private static int Rounded(float middle)
	{
		return (int)Math.Floor(middle + 0.5f);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(42)]
	[InlineData(427)]
	[InlineData(2559)]
	public void AHairlineCoversItsOwnPixelAndNoOther(int pixel)
	{
		float middle = Pixels.Mid(pixel);
		Assert.True(Covered(middle, 1f, pixel) > 0.99f);
		Assert.True(Covered(middle, 1f, pixel - 1) < 0.01f);
		Assert.Equal(0f, Covered(middle, 1f, pixel + 1));
		Assert.Equal(pixel, Rounded(middle));
		// Written the natural way, along the whole number, it is half of two pixels: the blur this replaces.
		Assert.Equal(0.5f, Covered(pixel, 1f, pixel - 1));
		Assert.Equal(0.5f, Covered(pixel, 1f, pixel));
	}

	[Theory]
	[InlineData(1f, 200)]
	[InlineData(1f, 37)]
	[InlineData(2f, 50)]
	[InlineData(3f, 51)]
	public void AnOutlineLiesOnTheOutermostPixelsOfItsBox(float pen, int size)
	{
		// The outline of a box from 0 to size: its middle is Inset in from both edges.
		float near = Pixels.Inset(pen), far = Pixels.Inset(pen) + size - pen;
		for (int i = 0; i < (int)pen; i++)
		{
			Assert.True(Covered(near, pen, i) > 0.99f);
			Assert.True(Covered(far, pen, size - 1 - i) > 0.99f);
		}
		Assert.True(Covered(near, pen, (int)pen) < 0.01f);
		Assert.True(Covered(far, pen, size - 1 - (int)pen) < 0.01f);
		Assert.Equal(0f, Covered(far, pen, size));
		// Without smoothing: both sides inside the box, as far from its edges as each other.
		Assert.Equal(Rounded(near), size - Rounded(far) - (pen % 2f == 0f ? 0 : 1));
		Assert.True(Rounded(far) < size);
	}

	[Theory]
	[InlineData(10.2f, 1f, 10)]
	[InlineData(10.5f, 1f, 10)]
	[InlineData(10.9f, 1f, 10)]
	[InlineData(11.3f, 1f, 11)]
	[InlineData(12f, 4f, 10)]
	[InlineData(12.4f, 4f, 10)]
	[InlineData(13.5f, 5f, 11)]
	[InlineData(170.37f, 2f, 169)]
	public void ALineBetweenPixelsMovesOntoWholeOnes(float middle, float width, int firstPixel)
	{
		float snapped = Pixels.Snap(middle, width);
		Assert.True(Math.Abs(snapped - middle) <= 0.51f);
		for (int i = 0; i < (int)width; i++)
		{
			Assert.True(Covered(snapped, width, firstPixel + i) > 0.99f);
		}
		Assert.True(Covered(snapped, width, firstPixel - 1) < 0.01f);
		Assert.Equal(0f, Covered(snapped, width, firstPixel + (int)width));
	}

	private static readonly int[] Frames = { 16, 20, 24, 32, 36, 40, 45, 48, 50, 54, 60, 64, 128, 256 };

	[Theory]
	// The tray panel's two logos at 100, 125 and 150 %, and the icon sizes Windows asks for: each has its own picture.
	[InlineData(40, 40)]
	[InlineData(36, 36)]
	[InlineData(50, 50)]
	[InlineData(45, 45)]
	[InlineData(60, 60)]
	[InlineData(54, 54)]
	[InlineData(16, 16)]
	[InlineData(24, 24)]
	[InlineData(32, 32)]
	[InlineData(256, 256)]
	// No picture of that size: one that is at least half as large again, never the nearest.
	[InlineData(63, 128)]
	[InlineData(70, 128)]
	[InlineData(80, 128)]
	[InlineData(42, 64)]
	[InlineData(30, 45)]
	[InlineData(90, 256)]
	// Larger than anything there is: the largest.
	[InlineData(300, 256)]
	public void TheLogoComesFromAPictureOfItsSizeOrAMuchLargerOne(int size, int frame)
	{
		Assert.Equal(frame, Pixels.Frame(Frames, size));
	}

	[Fact]
	public void TheLogoIsNeverMadeFromAPictureOnlySlightlyLargerOrSmaller()
	{
		for (int size = 8; size <= 170; size++)
		{
			int frame = Pixels.Frame(Frames, size);
			Assert.True(frame == size || 2 * frame >= 3 * size, $"{size} px from the {frame} px picture");
		}
	}

	[Theory]
	[InlineData(1f, 16, 1, 3, 3)]
	[InlineData(1.25f, 20, 2, 4, 3)]
	[InlineData(1.5f, 24, 3, 5, 3)]
	[InlineData(1.75f, 28, 2, 6, 4)]
	[InlineData(2f, 32, 4, 6, 5)]
	public void TheCardIconsContactsAreEvenAndInTheMiddle(float scale, int card, int pin, int step, int first)
	{
		(float p, float s, float f) = Pixels.Contacts(scale, card);
		Assert.Equal((pin, step, first), ((int)p, (int)s, (int)f));
		// Whole pixels, a gap between the contacts, and the same room on both sides of the row.
		Assert.Equal((p, s, f), ((float)Math.Floor(p), (float)Math.Floor(s), (float)Math.Floor(f)));
		Assert.True(s - p >= 1f);
		Assert.Equal(f, card - (f + 3f * s + p));
	}
}
