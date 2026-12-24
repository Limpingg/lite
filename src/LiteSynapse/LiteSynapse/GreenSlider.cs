using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class GreenSlider : Control
{
	public int Min;

	public int Max = 100;

	public int Step = 1;

	public bool Bubble;

	public bool Labels;

	// From each end of the control to the end of the track.
	private static int Inset => Theme.Px(10);

	private int val;

	private bool drag;

	// The arrow keys moved the value and it is not committed yet.
	private bool keyMoved;

	// Moved with a key that is still down: the new value is not saved yet, and must not be loaded over.
	public bool Unsaved => keyMoved;

	public int Value
	{
		get
		{
			return val;
		}
		set
		{
			value = Math.Clamp(value, Min, Max);
			if (val != value)
			{
				val = value;
				base.Invalidate();
			}
		}
	}

	public event Action Committed;

	public event Action Changing;

	public GreenSlider()
	{
		base.DoubleBuffered = true;
		base.Height = Theme.Px(36);
		base.Cursor = Cursors.Hand;
		base.BackColor = Theme.Card;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Left:
		case Keys.Right:
		case Keys.Up:
		case Keys.Down:
		case Keys.Home:
		case Keys.End:
		case Keys.PageUp:
		case Keys.PageDown:
			return true;
		default:
			return base.IsInputKey(keyData);
		}
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (!base.Enabled)
		{
			return;
		}
		int before = Value;
		int big = Math.Max(Step, (Max - Min) / 10);
		bool handled = true;
		switch (e.KeyCode)
		{
		case Keys.Left:
		case Keys.Down:
			Value -= Step;
			break;
		case Keys.Right:
		case Keys.Up:
			Value += Step;
			break;
		case Keys.PageDown:
			Value -= big;
			break;
		case Keys.PageUp:
			Value += big;
			break;
		case Keys.Home:
			Value = Min;
			break;
		case Keys.End:
			Value = Max;
			break;
		default:
			handled = false;
			break;
		}
		if (handled)
		{
			keyMoved |= Value != before;
			Changing?.Invoke();
			e.Handled = true;
		}
	}

	// Mirrors the drag-release commit, and covers auto-repeat (one commit when the keys are let go).
	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		CommitKeys();
	}

	private void CommitKeys()
	{
		if (keyMoved)
		{
			keyMoved = false;
			Committed?.Invoke();
		}
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.OnGotFocus(e);
		base.Invalidate();
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		CommitKeys();
		base.Invalidate();
	}

	private float X(int v)
	{
		return Inset + (float)((base.Width - 2 * Inset) * (v - Min)) / (float)(Max - Min);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(base.BackColor);
		// Drawn first: OnPaint returns early when !Bubble, so a ring added after that would never show.
		if (base.Focused && base.Enabled)
		{
			Theme.FocusRing(g, new RectangleF(0f, 0f, base.Width, base.Height), Theme.Px(6f));
		}
		// The track is a whole number of pixels thick and lies on whole rows: its edges are the longest straight lines
		// here, and half a pixel off they are a blur along the whole slider.
		float thick = Theme.Whole(4f);
		float y = ((Bubble || Labels) ? ((float)base.Height / 2f - Theme.Px(2f)) : ((float)base.Height / 2f));
		y = Theme.Snap(y, thick);
		Color on = (base.Enabled ? Theme.Green : Theme.GreenDim);
		Pen track = new Pen(base.Enabled ? Color.FromArgb(70, 70, 70) : Color.FromArgb(48, 48, 48), thick)
		{
			StartCap = (LineCap)2,
			EndCap = (LineCap)2
		};
		try
		{
			g.DrawLine(track, Inset, y, (float)(base.Width - Inset), y);
			Pen fill = new Pen(on, thick)
			{
				StartCap = (LineCap)2,
				EndCap = (LineCap)2
			};
			try
			{
				g.DrawLine(fill, Inset, y, X(val), y);
				SolidBrush b = new SolidBrush(on);
				try
				{
					g.FillEllipse((Brush)(object)b, X(val) - Theme.Px(7f), y - Theme.Px(7f), Theme.Px(14f), Theme.Px(14f));
					Font small = Theme.P(9f, (FontStyle)0);
					try
					{
						if (Labels)
						{
							Tx.Left(g, Min.ToString(), small, Theme.Text, new RectangleF(0f, base.Height - Theme.Px(16f), Theme.Px(60f), Theme.Px(16f)));
							Tx.Right(g, Max.ToString(), small, Theme.Text, new RectangleF(base.Width - Theme.Px(60f), base.Height - Theme.Px(16f), Theme.Px(60f), Theme.Px(16f)));
						}
						if (!Bubble)
						{
							return;
						}
						// On whole pixels: at a fraction its straight sides blur, differently at every step of a drag.
						RectangleF r = new RectangleF((float)Math.Round(Math.Clamp(X(val) - Theme.Px(17f), 0f, base.Width - Theme.Px(34))), 0f, Theme.Px(34), Theme.Px(18));
						GraphicsPath p = Theme.Round(r, Theme.Px(3f));
						try
						{
							SolidBrush bb = new SolidBrush(on);
							try
							{
								g.FillPath((Brush)(object)bb, p);
								Tx.Center(g, val.ToString(), small, Color.Black, r);
							}
							finally
							{
								((IDisposable)bb)?.Dispose();
							}
						}
						finally
						{
							((IDisposable)p)?.Dispose();
						}
					}
					finally
					{
					}
				}
				finally
				{
					((IDisposable)b)?.Dispose();
				}
			}
			finally
			{
				((IDisposable)fill)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)track)?.Dispose();
		}
	}

	private void Set(int px)
	{
		double t = Math.Clamp(((double)px - Inset) / (double)(base.Width - 2 * Inset), 0.0, 1.0);
		int v = Min + (int)Math.Round(t * (double)(Max - Min) / (double)Step) * Step;
		if (v != val)
		{
			Value = v;
			Changing?.Invoke();
		}
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		if (base.Enabled && e.Button == MouseButtons.Left)
		{
			if (base.CanFocus)
			{
				Focus();
			}
			drag = true;
			base.Capture = true;
			Set(e.X);
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		if (drag)
		{
			Set(e.X);
		}
	}

	protected override void OnMouseUp(MouseEventArgs e)
	{
		if (drag && e.Button == MouseButtons.Left)
		{
			drag = false;
			base.Capture = false;
			Committed?.Invoke();
		}
	}
}
