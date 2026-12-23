using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

internal class IconBtn : PressControl
{
	public string Glyph = "";

	public bool Sd;

	public Color? SdDot;

	// One tooltip per button, disposed with it. A new ToolTip per set left a tooltip window (and the row it
	// pointed at) alive until the main window closed, and the games list rebuilds its rows on every keystroke
	// in the search box.
	private ToolTip tip;

	public string Tip
	{
		set
		{
			tip ??= new ToolTip();
			tip.SetToolTip(this, value);
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			tip?.Dispose();
			tip = null;
		}
		base.Dispose(disposing);
	}

	public IconBtn()
	{
		base.Size = Theme.Px(new Size(34, 34));
		base.BackColor = Color.FromArgb(24, 24, 24);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Behind);
		if (hover)
		{
			SolidBrush b = new SolidBrush(Color.FromArgb(48, 48, 48));
			try
			{
				// Centred on the button, like its glyph: one pixel (at 100 %) in from every side.
				g.FillEllipse((Brush)(object)b, Theme.Px(1f), Theme.Px(1f), base.Width - Theme.Px(2f), base.Height - Theme.Px(2f));
			}
			finally
			{
				((IDisposable)b)?.Dispose();
			}
		}
		// Drawn before the Sd early-return so both the SD-card and glyph buttons show the ring. Ellipse, not a
		// rounded rect, to match the round button; IconBtn does not import Drawing2D, so draw it directly.
		if (base.Focused && base.Enabled)
		{
			using Pen rp = new Pen(Theme.Green, Theme.Px(1.4f));
			g.DrawEllipse(rp, Theme.Inside(base.Size, rp.Width));
		}
		if (Sd)
		{
			Icons.SdCard(g, (float)base.Width / 2f - Theme.Px(8f), (float)base.Height / 2f - Theme.Px(9f), Theme.Scale, hover ? Color.White : Color.FromArgb(215, 215, 215), SdDot);
			return;
		}
		Tx.Center(g, Glyph, Theme.P("Segoe UI Symbol", 11f), (hover) ? Theme.Green : Color.FromArgb(190, 190, 190), new RectangleF(0f, 0f, base.Width, base.Height));
	}

}
