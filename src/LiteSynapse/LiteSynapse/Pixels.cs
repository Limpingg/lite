using System;

namespace LiteSynapse;

// The arithmetic of sharp drawing, apart from the drawing itself so that it can be tested.
//
// Theme.Quality() makes a pixel the square from its number to the next: pixel 3 is 3 to 4, and its middle is 3.5. A
// line 1 px wide is sharp only when its middle is the middle of a pixel. Drawn along a whole number, as is natural to
// write, it covers half of two pixels and shows as two pixels of half the colour.
internal static class Pixels
{
	// Every middle is taken this much early. Windows smooths, so there the line still covers 99 % of its pixel and
	// looks the same. A drawing without smoothing has to round a middle to a pixel, and Wine, where this program is
	// tested, rounds a half up to the next pixel: without this, a line on the last pixel of a control would land
	// outside it there.
	public const float Early = 1f / 128f;

	// Where a 1 px pen draws to fill the row (or the column) of pixels with this number.
	public static float Mid(int pixel)
	{
		return pixel + 0.5f - Early;
	}

	// How far inside the edge of a box the middle of its outline lies, for a pen of this width: the outline's outer
	// edge is then the edge of the box.
	public static float Inset(float pen)
	{
		return pen / 2f - Early;
	}

	// The middle of a line this thick, moved by half a pixel at most so that the line starts on a whole pixel. A line
	// whole pixels thick then covers whole pixels and nothing else.
	public static float Snap(float middle, float width)
	{
		return (float)Math.Round(middle - width / 2f, MidpointRounding.AwayFromZero) + width / 2f - Early;
	}

	// The picture to make a logo of s x s pixels from, out of pictures of these sizes (smallest first): the one of
	// exactly that size, or else one at least half as large again, so that it is properly scaled down and never
	// nudged by a few pixels or scaled up.
	public static int Frame(int[] frames, int s)
	{
		foreach (int x in frames)
		{
			if (x == s)
			{
				return x;
			}
		}
		foreach (int x in frames)
		{
			if (2 * x >= 3 * s)
			{
				return x;
			}
		}
		return frames[^1];
	}

	// The four contacts of the memory card icon on a card w pixels wide: how wide each one is, how far it is from the
	// start of one to the start of the next, and where the first one starts. All in whole pixels. They are 1.6 px
	// wide at 100 %: of the two whole widths next to that, the one with which the row sits exactly in the middle.
	public static (float Pin, float Step, float First) Contacts(float scale, float w)
	{
		float step = Math.Max(3f, (float)Math.Round(3.2f * scale, MidpointRounding.AwayFromZero));
		float pin = Math.Max(1f, (float)Math.Floor(1.6f * scale + 0.01f));
		if ((w - 3f * step - pin) % 2f != 0f)
		{
			pin += 1f;
		}
		return (pin, step, (float)Math.Floor((w - 3f * step - pin) / 2f));
	}
}
