using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

internal class IconBtn : PressControl
{
	public string Glyph = "";

	// Shown as the chosen one of a group.
	public bool Active;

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
		base.Size = new Size(34, 34);
		base.BackColor = Color.FromArgb(24, 24, 24);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		//IL_002c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0032: Expected Obj, but got Unknown
		//IL_00c4: Unknown result type (might be due to invalid IL or missing references)
		//IL_00ca: Expected Obj, but got Unknown
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Behind);
		if (hover || Active)
		{
			SolidBrush b = new SolidBrush(Color.FromArgb(48, 48, 48));
			try
			{
				g.FillEllipse((Brush)(object)b, 1, 1, base.Width - 3, base.Height - 3);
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
			using Pen rp = new Pen(Theme.Green, 1.4f);
			g.DrawEllipse(rp, 1, 1, base.Width - 3, base.Height - 3);
		}
		if (Sd)
		{
			Icons.SdCard(g, (float)base.Width / 2f - 8f, (float)base.Height / 2f - 9f, 1f, hover ? Color.White : Color.FromArgb(215, 215, 215), SdDot);
			return;
		}
		Tx.Center(g, Glyph, Theme.P("Segoe UI Symbol", 11f), (hover || Active) ? Theme.Green : Color.FromArgb(190, 190, 190), new RectangleF(0f, 0f, base.Width, base.Height));
	}

}
