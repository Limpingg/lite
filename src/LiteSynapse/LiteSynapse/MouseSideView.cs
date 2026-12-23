using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal class MouseSideView : MouseView
{
	private (string Text, bool Mapped, bool DeadMacro) Label(string id)
	{
		bool mapped = Profile != null && Profile.Buttons.ContainsKey(id);
		return (KeyLabels.For(Profile, id, BaseLabel?.Invoke(id) ?? KeyLabels.Factory(id)), mapped,
			mapped && ProtectedGame && KeyTarget.IsMacro(Profile.Buttons[id].Key));
	}

	protected override string Describe()
	{
		return string.Join("\n", Enumerable.Range(1, 12).Select((int i) => Label("Side" + i).ToString()));
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		Graphics g = e.Graphics;
		Theme.Quality(g);
		hits.Clear();
		float cx = (float)base.Width / 2f;
		float cy = (float)base.Height / 2f - Theme.Px(4f);
		float s = Math.Clamp((float)base.Height / 380f, Theme.Px(0.8f), Theme.Px(1.5f));
		body.Draw(g, base.Size, (Graphics to) => DrawBody(to, cx, cy, s));
		Font f = Theme.P(12f, (FontStyle)1);
		try
		{
			Font cf = Theme.P(10f, (FontStyle)1);
			try
			{
				SolidBrush cb = new SolidBrush(Color.FromArgb(24, 24, 24));
				try
				{
					float rowGap = Math.Min(Theme.Px(58f), (float)(base.Height - Theme.Px(90)) / 6f);
					float top = cy - rowGap * 2.5f;
					for (int i = 0; i < 12; i++)
					{
						bool left = i < 6;
						int row = (left ? i : (i - 6));
						float y = top + (float)row * rowGap;
						float ccx = (left ? (cx - 175f * Math.Max(s, Theme.Px(0.9f))) : (cx + 175f * Math.Max(s, Theme.Px(0.9f))));
						string id = "Side" + (i + 1);
						bool hot = Hot(id);
						RectangleF circle = new RectangleF(ccx - Theme.Px(16f), y - Theme.Px(16f), Theme.Px(32f), Theme.Px(32f));
						g.FillEllipse((Brush)(object)cb, circle);
						Pen rp2 = new Pen(hot ? Theme.Green : Color.FromArgb(120, 120, 120), hot ? Theme.Px(2f) : Theme.Px(1.3f));
						try
						{
							g.DrawEllipse(rp2, circle);
						}
						finally
						{
							((IDisposable)rp2)?.Dispose();
						}
						Tx.Center(g, (i + 1).ToString(), cf, Color.White, circle);
						(string text, bool mapped, bool deadMacro) = Label(id);
						SizeF size = Tx.Measure(text, f);
						// A long macro name stays inside the window and ends in "...".
						size.Width = Math.Min(size.Width, Math.Max(Theme.Px(40f), left ? (ccx - Theme.Px(36f)) : (base.Width - ccx - Theme.Px(36f))));
						float tx = (left ? (ccx - Theme.Px(28f) - size.Width) : (ccx + Theme.Px(28f)));
						RectangleF rect2 = new RectangleF(tx, y - size.Height / 2f, size.Width, size.Height);
						Tx.Left(g, text, f, deadMacro ? Theme.Amber : mapped ? Theme.Green : Theme.Text, RectangleF.Inflate(rect2, Theme.Px(2f), Theme.Px(2f)));
						hits.Add((RectangleF.Union(RectangleF.Inflate(rect2, Theme.Px(8f), Theme.Px(6f)), circle), id));
					}
				}
				finally
				{
					((IDisposable)cb)?.Dispose();
				}
			}
			finally
			{
			}
		}
		finally
		{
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
		GraphicsPath path = new GraphicsPath();
		try
		{
			PointF[] pts = new PointF[8]
			{
				new PointF(cx - 50f * s, cy - 150f * s),
				new PointF(cx + 10f * s, cy - 165f * s),
				new PointF(cx + 40f * s, cy - 90f * s),
				new PointF(cx + 50f * s, cy + 50f * s),
				new PointF(cx + 20f * s, cy + 150f * s),
				new PointF(cx - 40f * s, cy + 165f * s),
				new PointF(cx - 62f * s, cy + 40f * s),
				new PointF(cx - 64f * s, cy - 80f * s)
			};
			path.AddClosedCurve(pts, 0.5f);
			LinearGradientBrush fb = new LinearGradientBrush(new RectangleF(cx - 70f * s, cy - 170f * s, 130f * s, 340f * s), Color.FromArgb(52, 52, 52), Color.FromArgb(16, 16, 16), 70f);
			try
			{
				g.FillPath((Brush)(object)fb, path);
				Pen op = new Pen(Color.FromArgb(90, 90, 90), Theme.Px(1.4f));
				try
				{
					g.DrawPath(op, path);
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
			((IDisposable)path)?.Dispose();
		}
		SolidBrush kb = new SolidBrush(Theme.Green);
		try
		{
			Font nf = Theme.P(7f, (FontStyle)1);
			try
			{
				for (int r = 0; r < 4; r++)
				{
					for (int c = 0; c < 3; c++)
					{
						RectangleF rect = new RectangleF(cx - 36f * s + (float)(c * 26) * s, cy - 60f * s + (float)(r * 27) * s, 22f * s, 21f * s);
						GraphicsPath rp = Theme.Round(rect, 4f * s);
						try
						{
							g.FillPath((Brush)(object)kb, rp);
							Tx.Center(g, (r * 3 + c + 1).ToString(), nf, Color.Black, rect);
						}
						finally
						{
							((IDisposable)rp)?.Dispose();
						}
					}
				}
			}
			finally
			{
			}
		}
		finally
		{
			((IDisposable)kb)?.Dispose();
		}
	}
}
