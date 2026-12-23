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
		Pen pen = new Pen(Selected ? Theme.Green : Color.FromArgb(95, 95, 95), Theme.Px(2f));
		try
		{
			g.DrawRectangle(pen, Theme.Px(1f), Theme.Px(1f), base.Width - Theme.Px(3f), base.Height - Theme.Px(3f));
			// Inset ring (the Selected state already paints the outer border), drawn before the non-Side branch's
			// early return so it shows in both views.
			if (base.Focused && base.Enabled)
			{
				using Pen rp = new Pen(Theme.Green, Theme.Px(1.4f));
				g.DrawRectangle(rp, Theme.Px(4f), Theme.Px(4f), base.Width - Theme.Px(9f), base.Height - Theme.Px(9f));
			}
			SolidBrush body = new SolidBrush(Color.FromArgb(70, 70, 70));
			try
			{
				if (!Side)
				{
					GraphicsPath p = Theme.Round(new RectangleF(Theme.Px(15f), Theme.Px(8f), Theme.Px(20f), Theme.Px(34f)), Theme.Px(9f));
					try
					{
						g.FillPath((Brush)(object)body, p);
						Pen gb = new Pen(Theme.Green, Theme.Px(1.5f));
						try
						{
							g.DrawLine(gb, Theme.Px(25), Theme.Px(13), Theme.Px(25), Theme.Px(22));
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
				GraphicsPath p2 = Theme.Round(new RectangleF(Theme.Px(17f), Theme.Px(7f), Theme.Px(16f), Theme.Px(36f)), Theme.Px(7f));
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
