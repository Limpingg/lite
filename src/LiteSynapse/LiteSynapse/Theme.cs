using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LiteSynapse;

internal static class Theme
{
	public static readonly Color Top = Color.FromArgb(13, 13, 13);

	public static readonly Color Bg = Color.FromArgb(32, 32, 32);

	public static readonly Color Panel2 = Color.FromArgb(45, 45, 45);

	public static readonly Color Deep = Color.FromArgb(22, 22, 22);

	public static readonly Color Card = Color.FromArgb(22, 22, 22);

	public static readonly Color Line = Color.FromArgb(70, 70, 70);

	// Hairline edge around cards and the window: just enough to separate a surface from the one behind it.
	public static readonly Color Edge = Color.FromArgb(50, 50, 54);

	// Resting fill of a button: one step up from the surface it sits on.
	public static readonly Color Raised = Color.FromArgb(38, 38, 42);

	// Quiet fill for a control under the pointer.
	public static readonly Color Hover = Color.FromArgb(50, 50, 55);

	// Corner radius of a card, in real pixels.
	public static float Radius => Px(10f);

	public static readonly Color Text = Color.FromArgb(240, 240, 240);

	public static readonly Color Dim = Color.FromArgb(150, 150, 150);

	public static readonly Color Green = Color.FromArgb(68, 214, 44);

	// Something that needs attention.
	public static readonly Color Amber = Color.FromArgb(230, 170, 60);

	public static readonly Color GreenDim = Color.FromArgb(46, 112, 36);

	public static readonly Color GreenDark = Color.FromArgb(34, 107, 22);

	public const string Face = "Segoe UI";

	// Windows' display scaling when the app started: 1 at 100 %, 1.5 at 150 %. Every size in the interface is written in
	// 100 % pixels and goes through Px once, where the number is written; what is read back from a control is already
	// in real pixels. Fonts are in points, which Windows scales by itself.
	public static float Scale { get; private set; } = 1f;

	public static void SetScale(int dpi)
	{
		Scale = Math.Clamp(dpi / 96f, 1f, 4f);
	}

	public static int Px(int size)
	{
		return (Scale == 1f) ? size : (int)Math.Round(size * Scale, MidpointRounding.AwayFromZero);
	}

	public static float Px(float size)
	{
		return size * Scale;
	}

	public static Size Px(Size size)
	{
		return new Size(Px(size.Width), Px(size.Height));
	}

	private static TextureBrush dots;

	// A new font the caller owns: for a control's Font property, set once when the control is built.
	public static Font F(float size, FontStyle st = (FontStyle)0)
	{
		return new Font("Segoe UI", size, st, (GraphicsUnit)3);
	}

	// Fonts for Paint handlers. Every handler used to make its own Font each time it painted (per list row, per
	// tab, per tray card) and one of them never gave it back, so every repaint was a GDI allocation and some were
	// a GDI leak. These are made once per size and style and kept for the life of the process: never dispose one.
	// Per thread, because the window and the tray paint on different threads and a GDI+ object is not meant to
	// be used by two at once.
	[ThreadStatic]
	private static Dictionary<(string, float, FontStyle), Font> painted;

	public static Font P(float size, FontStyle st = (FontStyle)0)
	{
		return P("Segoe UI", size, st);
	}

	// The same for a symbol or emoji face.
	public static Font P(string face, float size, FontStyle st = (FontStyle)0)
	{
		Dictionary<(string, float, FontStyle), Font> cache = painted ??= new Dictionary<(string, float, FontStyle), Font>();
		if (!cache.TryGetValue((face, size, st), out Font f))
		{
			f = new Font(face, size, st, (GraphicsUnit)3);
			cache[(face, size, st)] = f;
		}
		return f;
	}

	// Smooth shapes, and smooth text (see Type). Once at the start of a paint.
	//
	// With this pixel offset a whole coordinate is the edge between two pixels, not the middle of one. A filled shape
	// along whole numbers therefore ends exactly on pixels. A line does not: a pen draws half its width to each side, so
	// a 1 px line along whole numbers lies half on one row of pixels and half on the next, two grey rows instead of one
	// clean one. Lines go half a pixel further in: use Inside for an outline and Mid for a single line.
	public static void Quality(Graphics g)
	{
		g.SmoothingMode = (SmoothingMode)4;
		g.PixelOffsetMode = (PixelOffsetMode)2;
		if (clearType)
		{
			g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		}
	}

	// ---- Text ----------------------------------------------------------------------------------------------

	// Windows draws our text (TextRenderer), and smooths it as its setting "Smooth edges of screen fonts" says: with
	// ClearType, with plain grey smoothing, or not at all. "Adjust for best performance" picks not at all, and small
	// text is then jagged. Where the setting is anything but ClearType, every Graphics we draw text on asks for
	// ClearType itself. Where it is ClearType already nothing is asked: the text comes out the same, and Windows keeps
	// one copy of each font instead of one for measuring and one for drawing.
	private static bool clearType;

	// Reads the Windows setting: when a window thread starts, not in a paint.
	public static void ReadTextSetting()
	{
		clearType = !(SystemInformation.IsFontSmoothingEnabled && SystemInformation.FontSmoothingType == 2);
	}

	// For a paint that has text and no shapes. Quality does the same.
	public static void Type(Graphics g)
	{
		if (clearType)
		{
			g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		}
	}

	// True while our text asks for ClearType itself.
	public static bool AsksForClearType => clearType;

	// ---- Lines on whole pixels -----------------------------------------------------------------------------

	// ---- Lines on whole pixels (the arithmetic and the reasons are in Pixels) ---------------------------------

	// The path a pen of this width follows to draw the outline of r inside r: its outer edge on the edge of r and, for
	// a width in whole pixels, every straight part exactly on pixels.
	public static RectangleF Inside(RectangleF r, float pen)
	{
		return new RectangleF(r.X + Pixels.Inset(pen), r.Y + Pixels.Inset(pen), r.Width - pen, r.Height - pen);
	}

	public static RectangleF Inside(Size size, float pen)
	{
		return Inside(new RectangleF(0f, 0f, size.Width, size.Height), pen);
	}

	// A straight frame along the inside of the edge of an area this size.
	public static void Frame(Graphics g, Pen pen, int width, int height)
	{
		RectangleF r = Inside(new RectangleF(0f, 0f, width, height), pen.Width);
		g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
	}

	// Where a 1 px pen draws to fill the row (or the column) of pixels with this number.
	public static float Mid(int pixel)
	{
		return Pixels.Mid(pixel);
	}

	// A pen width in whole pixels, for a line that is `width` wide at 100 %: 1 px stays 1 px up to 125 % and is 2 px
	// from 150 %. A line 1.25 or 1.5 px wide can only be drawn as a blur.
	public static float Whole(float width)
	{
		return Math.Max(1f, (float)Math.Round(width * Scale, MidpointRounding.AwayFromZero));
	}

	// The middle of a line this thick, moved by half a pixel at most so that the line starts on a whole pixel. A line
	// whole pixels thick then covers whole pixels and nothing else.
	public static float Snap(float middle, float width)
	{
		return Pixels.Snap(middle, width);
	}

	// The same for an outline this thick whose middle follows r: moved so that its outer edge lies on whole pixels.
	public static RectangleF Sharp(RectangleF r, float pen)
	{
		float x = (float)Math.Round(r.X - pen / 2f, MidpointRounding.AwayFromZero);
		float y = (float)Math.Round(r.Y - pen / 2f, MidpointRounding.AwayFromZero);
		float w = (float)Math.Round(r.Width + pen, MidpointRounding.AwayFromZero);
		float h = (float)Math.Round(r.Height + pen, MidpointRounding.AwayFromZero);
		return Inside(new RectangleF(x, y, w, h), pen);
	}

	public static GraphicsPath Round(RectangleF r, float rad)
	{
		//IL_0000: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_0037: Unknown result type (might be due to invalid IL or missing references)
		//IL_0059: Unknown result type (might be due to invalid IL or missing references)
		//IL_007d: Unknown result type (might be due to invalid IL or missing references)
		//IL_009f: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a6: Expected Obj, but got Unknown
		GraphicsPath val = new GraphicsPath();
		float d = Math.Max(1f, rad * 2f);
		val.AddArc(r.X, r.Y, d, d, 180f, 90f);
		val.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
		val.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
		val.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
		val.CloseFigure();
		return val;
	}

	// A keyboard-focus ring: a thin accent outline, drawn only when a control has focus. Allocation-light - the
	// pen exists only during the call, i.e. only on a focused repaint.
	public static void FocusRing(Graphics g, GraphicsPath path)
	{
		using Pen rp = new Pen(Green, Px(1.4f));
		g.DrawPath(rp, path);
	}

	// The ring just inside r, whose corners have this radius: its outer edge on the edge of r, the same on all sides.
	public static void FocusRing(Graphics g, RectangleF r, float radius)
	{
		float pen = Px(1.4f);
		RectangleF middle = Inside(r, pen);
		radius = Math.Max(0f, Math.Min(radius - pen / 2f, Math.Min(middle.Width, middle.Height) / 2f));
		using GraphicsPath path = Round(middle, radius);
		FocusRing(g, path);
	}

	public static void DotGrid(Graphics g, Rectangle r)
	{
		//IL_000b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Expected Obj, but got Unknown
		//IL_002e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0034: Expected Obj, but got Unknown
		//IL_0058: Unknown result type (might be due to invalid IL or missing references)
		//IL_0062: Expected Obj, but got Unknown
		if (dots == null)
		{
			Bitmap bmp = new Bitmap(Px(24), Px(24));
			Graphics gg = Graphics.FromImage((Image)(object)bmp);
			try
			{
				gg.Clear(Bg);
				SolidBrush b = new SolidBrush(Color.FromArgb(58, 58, 58));
				try
				{
					gg.FillRectangle((Brush)(object)b, Px(11), Px(11), Px(2), Px(2));
				}
				finally
				{
					((IDisposable)b)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)gg)?.Dispose();
			}
			dots = new TextureBrush((Image)(object)bmp);
		}
		g.FillRectangle((Brush)(object)dots, r);
	}

	public static void StyleGrid(DataGridView g)
	{
		g.EnableHeadersVisualStyles = false;
		g.BorderStyle = (BorderStyle)0;
		g.CellBorderStyle = (DataGridViewCellBorderStyle)8;
		g.BackgroundColor = Bg;
		g.GridColor = Line;
		g.RowHeadersVisible = false;
		g.DefaultCellStyle.BackColor = Bg;
		g.DefaultCellStyle.ForeColor = Text;
		g.DefaultCellStyle.SelectionBackColor = GreenDark;
		g.DefaultCellStyle.SelectionForeColor = Color.White;
		g.DefaultCellStyle.Font = F(10f, (FontStyle)0);
		g.RowTemplate.Height = Px(32);
		g.ColumnHeadersDefaultCellStyle.BackColor = Top;
		g.ColumnHeadersDefaultCellStyle.ForeColor = Dim;
		g.ColumnHeadersDefaultCellStyle.Font = F(9f, (FontStyle)1);
		g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Top;
		g.ColumnHeadersHeight = Px(34);
		g.ColumnHeadersBorderStyle = (DataGridViewHeaderBorderStyle)4;
	}
}
