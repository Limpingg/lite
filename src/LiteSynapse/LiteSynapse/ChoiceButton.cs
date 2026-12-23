using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class ChoiceButton : PressControl
{
	private bool selected;

	public bool Selected
	{
		get => selected;
		set
		{
			if (selected != value)
			{
				selected = value;
				base.Invalidate();
			}
		}
	}

	public ChoiceButton()
	{
		base.Size = Theme.Px(new Size(60, 26));
		base.BackColor = Theme.Card;
		base.Font = Theme.F(9.5f, (FontStyle)0);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Behind);
		// Rounded; the chosen one is tinted with the accent as well as outlined in it.
		using GraphicsPath path = Theme.Round(new RectangleF(0.5f, 0.5f, base.Width - 1.5f, base.Height - 1.5f), Theme.Px(6f));
		Color fill = Selected ? Color.FromArgb(30, 58, 26) : (hover && base.Enabled ? Theme.Hover : Theme.Raised);
		using (SolidBrush b = new SolidBrush(fill))
		{
			g.FillPath(b, path);
		}
		using (Pen p = new Pen(Selected ? Theme.Green : Theme.Edge))
		{
			g.DrawPath(p, path);
		}
		Color text = !base.Enabled ? Color.FromArgb(110, 110, 116) : Selected ? Color.White : Theme.Text;
		Tx.Center(g, base.Text, base.Font, text, new RectangleF(0f, 0f, base.Width, base.Height));
		if (base.Focused && base.Enabled)
		{
			Theme.FocusRing(g, new RectangleF(Theme.Px(0.5f), Theme.Px(0.5f), base.Width - Theme.Px(1.5f), base.Height - Theme.Px(1.5f)), Theme.Px(6f));
		}
	}

}
