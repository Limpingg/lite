using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class PillButton : PressControl
{
	public bool Primary;

	public PillButton()
	{
		base.Height = Theme.Px(34);
		base.Font = Theme.F(9.5f, (FontStyle)1);
		base.BackColor = Theme.Bg;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Behind);
		using GraphicsPath path = Theme.Round(new RectangleF(1f, 1f, base.Width - 3, base.Height - 3), (float)(base.Height - 3) / 2f);
		// A filled surface with a hairline edge rather than an empty outline: reads as a button at a glance.
		// The main button is filled with the accent; a bright green edge is only ever the keyboard focus.
		bool hot = hover && base.Enabled;
		bool main = Primary && base.Enabled;
		using (SolidBrush b = new SolidBrush(main ? (hot ? Theme.GreenDim : Theme.GreenDark) : hot ? Theme.Hover : Theme.Raised))
		{
			g.FillPath(b, path);
		}
		using (Pen pen = new Pen(main ? Theme.GreenDim : hot ? Theme.Line : Theme.Edge, 1f))
		{
			g.DrawPath(pen, path);
		}
		Color c = base.Enabled ? Theme.Text : Theme.Dim;
		Tx.Center(g, base.Text, base.Font, c, new RectangleF(0f, 0f, base.Width, base.Height));
		if (base.Focused && base.Enabled)
		{
			Theme.FocusRing(g, new RectangleF(Theme.Px(0.5f), Theme.Px(0.5f), base.Width - Theme.Px(2f), base.Height - Theme.Px(2f)), (base.Height - Theme.Px(2f)) / 2f);
		}
	}

}
