using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal class MouseTopView : MouseView
{
	public static readonly Callout[] Items = new Callout[10]
	{
		new Callout("LeftClick", "Left Click", Left: true, 0, new PointF(-34f, -98f), Editable: false),
		new Callout("ScrollUp", "Scroll Up", Left: true, 1, new PointF(0f, -99f), Editable: false),
		new Callout("TiltL", "Tilt Left", Left: true, 2, new PointF(-8f, -73f), Editable: true),
		new Callout("ScrollDown", "Scroll Down", Left: true, 3, new PointF(0f, -47f), Editable: false),
		new Callout("M1", "Button M1", Left: true, 4, new PointF(0f, -34f), Editable: true),
		new Callout("M2", "Button M2", Left: true, 5, new PointF(0f, -17f), Editable: true),
		new Callout("Cycle", "Cycle Up Profile", Left: true, 6, new PointF(-44f, 104f), Editable: false),
		new Callout("RightClick", "Right Click", Left: false, 0, new PointF(36f, -98f), Editable: false),
		new Callout("Scroll", "Scroll Click", Left: false, 1, new PointF(0f, -73f), Editable: true),
		new Callout("TiltR", "Tilt Right", Left: false, 2, new PointF(8f, -73f), Editable: true)
	};

	private string TextFor(Callout c)
	{
		if (!c.Editable)
		{
			return c.Default;
		}
		return KeyLabels.For(Profile, c.Id, BaseLabel?.Invoke(c.Id) ?? c.Default);
	}

	private bool Mapped(Callout c)
	{
		return c.Editable && Profile != null && Profile.Buttons.ContainsKey(c.Id);
	}

	protected override string Describe()
	{
		return string.Join("\n", Items.Select((Callout c) => TextFor(c) + "\t" + Mapped(c)));
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		Graphics g = e.Graphics;
		Theme.Quality(g);
		hits.Clear();
		float s = Math.Clamp((float)base.Height / 340f, Theme.Px(0.8f), Theme.Px(1.6f));
		float cx = (float)base.Width / 2f;
		float cy = (float)base.Height / 2f - Theme.Px(4f);
		body.Draw(g, base.Size, (Graphics to) => DrawBody(to, cx, cy, s));
		Font f = Theme.P(11f, (FontStyle)0);
		float gap = 190f * s;
		float rowH = Math.Clamp((float)base.Height / 7.6f, Theme.Px(38f), Theme.Px(56f));
		float top = cy - 140f * s + Theme.Px(6f);
		Callout[] items = Items;
		foreach (Callout c in items)
		{
			string text = TextFor(c);
			bool mapped = Mapped(c);
			bool hot = Hot(c.Id);
			float y2 = top + (float)c.Row * rowH;
			PointF tgt = P(c.Target.X, c.Target.Y);
			SizeF size = Tx.Measure(text, f);
			float anchor = (c.Left ? (cx - gap) : (cx + gap));
			RectangleF rect = (c.Left ? new RectangleF(anchor - Theme.Px(16f) - size.Width, y2 - size.Height / 2f, size.Width, size.Height) : new RectangleF(anchor + Theme.Px(16f), y2 - size.Height / 2f, size.Width, size.Height));
			if (hot)
			{
				GraphicsPath hp = Theme.Round(RectangleF.Inflate(rect, Theme.Px(9f), Theme.Px(4f)), Theme.Px(4f));
				try
				{
					SolidBrush hb2 = new SolidBrush(Color.FromArgb(14, 14, 14));
					try
					{
						g.FillPath((Brush)(object)hb2, hp);
					}
					finally
					{
						((IDisposable)hb2)?.Dispose();
					}
				}
				finally
				{
					((IDisposable)hp)?.Dispose();
				}
			}
			Color col;
			if (c.Id == "LeftClick")
			{
				col = Theme.Dim;
			}
			else
			{
				col = (mapped ? Theme.Green : Theme.Text);
			}
			Tx.Left(g, text, f, col, RectangleF.Inflate(rect, Theme.Px(2f), Theme.Px(2f)));
			float elbow = (c.Left ? (anchor + Theme.Px(48f)) : (anchor - Theme.Px(48f)));
			// The level part of the line lies on whole rows of pixels: between two rows it is a grey blur.
			float hair = Theme.Whole(1f);
			float level = Theme.Snap(y2, hair);
			Pen lpen = new Pen(hot ? Theme.Green : Color.FromArgb(96, 96, 96), hot ? Theme.Px(1.4f) : hair);
			try
			{
				g.DrawLine(lpen, anchor, level, elbow, level);
				g.DrawLine(lpen, elbow, level, tgt.X, tgt.Y);
				SolidBrush dot = new SolidBrush(hot ? Theme.Green : Color.FromArgb(150, 150, 150));
				try
				{
					g.FillEllipse((Brush)(object)dot, anchor - Theme.Px(3f), level - Theme.Px(3f), Theme.Px(6f), Theme.Px(6f));
					if (hot)
					{
						Pen rp = new Pen(Theme.Green, Theme.Px(2f));
						try
						{
							g.DrawEllipse(rp, tgt.X - Theme.Px(6f), tgt.Y - Theme.Px(6f), Theme.Px(12f), Theme.Px(12f));
						}
						finally
						{
							((IDisposable)rp)?.Dispose();
						}
					}
					else
					{
						g.FillEllipse((Brush)(object)dot, tgt.X - Theme.Px(2.5f), tgt.Y - Theme.Px(2.5f), Theme.Px(5f), Theme.Px(5f));
					}
					hits.Add((RectangleF.Inflate(rect, Theme.Px(14f), Theme.Px(9f)), c.Id));
				}
				finally
				{
					((IDisposable)dot)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)lpen)?.Dispose();
			}
		}
		PointF P(float x, float num)
		{
			return new PointF(cx + x * s, cy + num * s);
		}
	}

	private readonly Picture body = new Picture();

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			body.Dispose();
		}
		base.Dispose(disposing);
	}

	// The mouse without its labels: the same picture until the window changes size.
	private void DrawBody(Graphics g, float cx, float cy, float s)
	{
		Theme.DotGrid(g, base.ClientRectangle);
		PointF[] outline = new PointF[10]
		{
			P(-50f, -128f),
			P(4f, -140f),
			P(54f, -128f),
			P(72f, -44f),
			P(90f, 34f),
			P(72f, 122f),
			P(2f, 150f),
			P(-64f, 124f),
			P(-88f, 40f),
			P(-74f, -44f)
		};
		GraphicsPath path = new GraphicsPath();
		try
		{
			path.AddClosedCurve(outline, 0.55f);
			SolidBrush sh = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
			try
			{
				g.TranslateTransform(Theme.Px(4f), Theme.Px(6f));
				g.FillPath((Brush)(object)sh, path);
				g.ResetTransform();
				LinearGradientBrush fb = new LinearGradientBrush(new RectangleF(cx - 95f * s, cy - 145f * s, 190f * s, 300f * s), Color.FromArgb(58, 58, 58), Color.FromArgb(18, 18, 18), 80f);
				try
				{
					g.FillPath((Brush)(object)fb, path);
					Pen op = new Pen(Color.FromArgb(90, 90, 90), Theme.Px(1.4f));
					try
					{
						g.DrawPath(op, path);
						GraphicsPath hl = new GraphicsPath();
						try
						{
							hl.AddClosedCurve(new PointF[8]
							{
								P(-34f, -118f),
								P(0f, -128f),
								P(36f, -118f),
								P(46f, -60f),
								P(40f, 30f),
								P(0f, 20f),
								P(-40f, 30f),
								P(-48f, -60f)
							}, 0.5f);
							PathGradientBrush val = new PathGradientBrush(hl);
							val.CenterColor = Color.FromArgb(34, 255, 255, 255);
							val.SurroundColors = new Color[1] { Color.FromArgb(0, 255, 255, 255) };
							PathGradientBrush hb = val;
							try
							{
								g.FillPath((Brush)(object)hb, hl);
							}
							finally
							{
								((IDisposable)hb)?.Dispose();
							}
						}
						finally
						{
							((IDisposable)hl)?.Dispose();
						}
					}
					finally
					{
						((IDisposable)op)?.Dispose();
					}
				}
				finally
				{
					((IDisposable)fb)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)sh)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)path)?.Dispose();
		}
		Pen seam = new Pen(Color.FromArgb(18, 18, 18), Theme.Px(2f));
		try
		{
			// The picture is drawn at any size, so its parts fall between pixels. Its straight lines are moved onto
			// whole pixels (by half a pixel at most): the seams, and the outlines of the wheel and of the keys.
			float seamX = Theme.Snap(cx, seam.Width);
			float seamY = Theme.Snap(cy - 50f * s, seam.Width);
			g.DrawLine(seam, seamX, cy - 139f * s, seamX, cy - 100f * s);
			g.DrawLine(seam, cx - 60f * s, seamY, cx - 9f * s, seamY);
			g.DrawLine(seam, cx + 66f * s, seamY, cx + 9f * s, seamY);
			Pen gp = new Pen(Theme.Green, Theme.Px(2f));
			try
			{
				GraphicsPath wp = Theme.Round(Theme.Sharp(new RectangleF(cx - 7f * s, cy - 100f * s, 14f * s, 56f * s), gp.Width), 6f * s);
				try
				{
					SolidBrush wb = new SolidBrush(Color.FromArgb(70, 68, 214, 44));
					try
					{
						g.FillPath((Brush)(object)wb, wp);
						g.DrawPath(gp, wp);
					}
					finally
					{
						((IDisposable)wb)?.Dispose();
					}
				}
				finally
				{
					((IDisposable)wp)?.Dispose();
				}
				float[] array = new float[2] { -34f, -17f };
				foreach (float y in array)
				{
					GraphicsPath bp = Theme.Round(Theme.Sharp(new RectangleF(cx - 7f * s, cy + y * s - 6f * s, 14f * s, 12f * s), Theme.Px(1.2f)), 3f * s);
					try
					{
						SolidBrush bb = new SolidBrush(Color.FromArgb(20, 20, 20));
						try
						{
							g.FillPath((Brush)(object)bb, bp);
							Pen bpn = new Pen(Color.FromArgb(150, 150, 150), Theme.Px(1.2f));
							try
							{
								g.DrawPath(bpn, bp);
							}
							finally
							{
								((IDisposable)bpn)?.Dispose();
							}
						}
						finally
						{
							((IDisposable)bb)?.Dispose();
						}
					}
					finally
					{
						((IDisposable)bp)?.Dispose();
					}
				}
				for (int j = 0; j < 4; j++)
				{
					PointF k = P(78f + (float)j * 1.5f, -10 + j * 17);
					GraphicsPath kp = Theme.Round(Theme.Sharp(new RectangleF(k.X - 6f * s, k.Y - 5f * s, 12f * s, 10f * s), Theme.Px(1.2f)), 2f * s);
					try
					{
						SolidBrush kb = new SolidBrush(Color.FromArgb(40, 68, 214, 44));
						try
						{
							g.FillPath((Brush)(object)kb, kp);
							Pen kn = new Pen(Theme.Green, Theme.Px(1.2f));
							try
							{
								g.DrawPath(kn, kp);
							}
							finally
							{
								((IDisposable)kn)?.Dispose();
							}
						}
						finally
						{
							((IDisposable)kb)?.Dispose();
						}
					}
					finally
					{
						((IDisposable)kp)?.Dispose();
					}
				}
				Pen lp = new Pen(Theme.Green, Theme.Px(2.2f));
				try
				{
					g.DrawEllipse(lp, cx - 10f * s, cy + 48f * s, 20f * s, 20f * s);
				}
				finally
				{
					((IDisposable)lp)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)gp)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)seam)?.Dispose();
		}
		PointF P(float x, float num)
		{
			return new PointF(cx + x * s, cy + num * s);
		}
	}
}
