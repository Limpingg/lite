using System;
using System.Drawing;

namespace LiteSynapse;

internal static class Icons
{
	// An SD card, 16 x 21 pixels at scale 1, its top left corner at x, y. All of it is put on whole pixels: the card's
	// edges, the four contacts and the label. Drawn at fractions, each contact was a grey smear of a different kind.
	public static void SdCard(Graphics g, float x, float y, float scale, Color body, Color? dot = null)
	{
		x = Pixel(x);
		y = Pixel(y);
		float w = Pixel(16f * scale);
		float h = Pixel(21f * scale);
		float c = Pixel(5f * scale);
		PointF[] pts = new PointF[5]
		{
			new PointF(x, y + c),
			new PointF(x + c, y),
			new PointF(x + w, y),
			new PointF(x + w, y + h),
			new PointF(x, y + h)
		};
		SolidBrush b = new SolidBrush(body);
		try
		{
			g.FillPolygon((Brush)(object)b, pts);
		}
		finally
		{
			((IDisposable)b)?.Dispose();
		}
		SolidBrush lab = new SolidBrush(Color.FromArgb(70, 70, 70));
		try
		{
			// Four contacts, each as wide as the others and as far apart, the row of them in the middle of the card.
			(float pin, float step, float first) = Pixels.Contacts(scale, w);
			first += x;
			float top = y + Pixel(2.5f * scale);
			float bottom = y + Pixel(8f * scale);
			for (int i = 0; i < 4; i++)
			{
				g.FillRectangle((Brush)(object)lab, first + (float)i * step, top, pin, bottom - top);
			}
			float side = Pixel(3f * scale);
			g.FillRectangle((Brush)(object)lab, x + side, y + Pixel(12f * scale), w - 2f * side, Pixel(5.5f * scale));
		}
		finally
		{
			((IDisposable)lab)?.Dispose();
		}
		if (!dot.HasValue)
		{
			return;
		}
		Color d = dot.GetValueOrDefault();
		float r = 4.2f * scale;
		SolidBrush ring = new SolidBrush(Color.FromArgb(24, 24, 24));
		try
		{
			g.FillEllipse((Brush)(object)ring, x + w - r * 1.05f, y - r * 1.3f, r * 2.4f, r * 2.4f);
			SolidBrush db = new SolidBrush(d);
			try
			{
				g.FillEllipse((Brush)(object)db, x + w - r * 0.65f, y - r * 0.9f, r * 1.6f, r * 1.6f);
			}
			finally
			{
				((IDisposable)db)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)ring)?.Dispose();
		}
	}

	private static float Pixel(float v)
	{
		return (float)Math.Round(v, MidpointRounding.AwayFromZero);
	}
}
