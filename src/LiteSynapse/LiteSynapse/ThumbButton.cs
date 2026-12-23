using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class ThumbButton : PressControl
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

	public bool Side;

	public ThumbButton()
	{
		base.Size = new Size(Theme.Px(50), Theme.Px(50));
		base.BackColor = Theme.Bg;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(base.BackColor);
		// The frame, a whole number of pixels thick, on the outermost pixels of all four sides (it used to stop one
		// pixel short on the right and at the bottom).
		Pen pen = new Pen(Selected ? Theme.Green : Color.FromArgb(95, 95, 95), Theme.Whole(2f));
		try
		{
			Theme.Frame(g, pen, base.Width, base.Height);
			// Inset ring (the Selected state already paints the outer border), drawn before the non-Side branch's
			// early return so it shows in both views.
			if (base.Focused && base.Enabled)
			{
				using Pen rp = new Pen(Theme.Green, Theme.Px(1.4f));
				RectangleF ring = Theme.Inside(new RectangleF(Theme.Px(3), Theme.Px(3), base.Width - 2 * Theme.Px(3), base.Height - 2 * Theme.Px(3)), rp.Width);
				g.DrawRectangle(rp, ring.X, ring.Y, ring.Width, ring.Height);
			}
			SolidBrush body = new SolidBrush(Color.FromArgb(70, 70, 70));
			try
			{
				if (!Side)
				{
					RectangleF mouse = new RectangleF(Theme.Px(15), Theme.Px(8), Theme.Px(20), Theme.Px(34));
					GraphicsPath p = Theme.Round(mouse, Theme.Px(9f));
					try
					{
						g.FillPath((Brush)(object)body, p);
						// The wheel: a whole number of pixels wide, on whole columns in the middle of the body.
						Pen gb = new Pen(Theme.Green, Theme.Whole(1.5f));
						try
						{
							float wheel = Theme.Snap(mouse.X + mouse.Width / 2f, gb.Width);
							g.DrawLine(gb, wheel, Theme.Px(13), wheel, Theme.Px(22));
							return;
						}
						finally
						{
							((IDisposable)gb)?.Dispose();
						}
					}
					finally
					{
						((IDisposable)p)?.Dispose();
					}
				}
				GraphicsPath p2 = Theme.Round(new RectangleF(Theme.Px(17), Theme.Px(7), Theme.Px(16), Theme.Px(36)), Theme.Px(7f));
				try
				{
					g.FillPath((Brush)(object)body, p2);
					SolidBrush gb2 = new SolidBrush(Theme.Green);
					try
					{
						for (int r = 0; r < 4; r++)
						{
							g.FillRectangle((Brush)(object)gb2, Theme.Px(20), Theme.Px(15 + r * 6), Theme.Px(10), Theme.Px(3));
						}
					}
					finally
					{
						((IDisposable)gb2)?.Dispose();
					}
				}
				finally
				{
					((IDisposable)p2)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)body)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)pen)?.Dispose();
		}
	}
}
