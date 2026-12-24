using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal class PillTabs : Control, ILooks
{
	// Setting one of these asks for a new drawing by itself, and only when it changes. The same captions are best given
	// as the same array each time: it is what a look is known by.
	public string[] Items
	{
		get => items;
		set
		{
			if (!ReferenceEquals(items, value))
			{
				items = value;
				base.Invalidate();
			}
		}
	}

	private string[] items = Array.Empty<string>();

	public int Selected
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

	private int selected;

	private int hover = -1;

	// The tab the keyboard ring is on, which may differ from Selected until Space/Enter commits it.
	private int focusIdx = -1;

	public event Action Changed;

	// ---- Looks (Retained) ---------------------------------------------------------------------------------

	// Everything the drawing shows, as one number: which captions, the chosen pill, the one under the mouse and the one
	// with the keyboard ring.
	public long Look => LookOf(Items, Selected, hover, Ring(Items));

	// As it will look with these captions and this pill chosen, and nothing else changed.
	public long LookWith(string[] captions, int chosen)
	{
		return LookOf(captions, chosen, hover, Ring(captions));
	}

	// The mouse is on one of the pills.
	public bool Hovered => hover >= 0;

	// As it looks after a click on a pill: the mouse is on it, and so is the keyboard.
	public long LookClicked(string[] captions, int chosen)
	{
		return LookOf(captions, chosen, chosen, base.Enabled ? chosen : -1);
	}

	// As it looks with the mouse and the keyboard somewhere else.
	public long LookAlone(string[] captions, int chosen)
	{
		return LookOf(captions, chosen, -1, -1);
	}

	public int Pictures => 12;

	private long pretend = -1;

	public void As(long look, Action draw)
	{
		pretend = look;
		try
		{
			draw();
		}
		finally
		{
			pretend = -1;
		}
	}

	private int Ring(string[] captions)
	{
		return (base.Focused && base.Enabled && focusIdx >= 0 && focusIdx < captions.Length) ? focusIdx : -1;
	}

	// The sets of captions seen so far, each with its place in the list as its number.
	[ThreadStatic]
	private static List<string[]> sets;

	private static long LookOf(string[] captions, int chosen, int under, int ring)
	{
		sets ??= new List<string[]>();
		int set = 0;
		while (set < sets.Count && !ReferenceEquals(sets[set], captions))
		{
			set++;
		}
		if (set == sets.Count)
		{
			sets.Add(captions);
		}
		return (long)((chosen + 1) & 255) | (long)((under + 1) & 255) << 8 | (long)((ring + 1) & 255) << 16 | (long)set << 24;
	}

	public PillTabs()
	{
		base.DoubleBuffered = true;
		base.Cursor = Cursors.Hand;
		base.Height = Theme.Px(34);
		base.BackColor = Theme.Bg;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
		SetStyle(ControlStyles.StandardDoubleClick, value: false);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Left:
		case Keys.Right:
		case Keys.Home:
		case Keys.End:
		case Keys.Space:
		case Keys.Enter:
			return true;
		default:
			return base.IsInputKey(keyData);
		}
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.OnGotFocus(e);
		// SetPills resets Selected to 0 on every top-tab change, so re-sync the ring to it here.
		focusIdx = Selected;
		base.Invalidate();
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		base.Invalidate();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (!base.Enabled || Items.Length == 0)
		{
			return;
		}
		int fi = (focusIdx < 0) ? Selected : focusIdx;
		int was = focusIdx;
		switch (e.KeyCode)
		{
		case Keys.Left:
			focusIdx = Math.Max(0, fi - 1);
			break;
		case Keys.Right:
			focusIdx = Math.Min(Items.Length - 1, fi + 1);
			break;
		case Keys.Home:
			focusIdx = 0;
			break;
		case Keys.End:
			focusIdx = Items.Length - 1;
			break;
		case Keys.Space:
		case Keys.Enter:
			if (focusIdx >= 0 && focusIdx != Selected)
			{
				Selected = focusIdx;
				Changed?.Invoke();
			}
			break;
		default:
			return;
		}
		if (was != focusIdx)
		{
			base.Invalidate();
		}
		e.Handled = true;
	}

	public int TotalWidth()
	{
		return TotalWidth(Items);
	}

	public int TotalWidth(string[] captions)
	{
		return (int)Widths(captions).Sum();
	}

	// Measured once per set of captions, not on every mouse move: a 1000 Hz mouse over the bar sent a
	// thousand hit tests a second, each measuring every caption again. The last few sets are kept: the window
	// goes back and forth between them.
	private readonly List<(string[] For, float[] Widths)> measured = new List<(string[], float[])>();

	private float[] Widths()
	{
		return Widths(Items);
	}

	private float[] Widths(string[] captions)
	{
		foreach ((string[] For, float[] Widths) m in measured)
		{
			if (ReferenceEquals(m.For, captions))
			{
				return m.Widths;
			}
		}
		Font f = Theme.P(9.5f, (FontStyle)0);
		// Whole pixels: the pills are laid side by side, and one that starts at a fraction has blurred sides.
		float[] widths = captions.Select((string i) => Tx.Measure(i, f).Width + Theme.Px(38)).ToArray();
		if (measured.Count >= 4)
		{
			measured.RemoveAt(0);
		}
		measured.Add((captions, widths));
		return widths;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(base.BackColor);
		// What it shows: as it is, or as Retained asks for it (As).
		long look = (pretend >= 0) ? pretend : Look;
		string[] captions = sets[(int)(look >> 24)];
		int chosen = (int)(look & 255) - 1, under = (int)(look >> 8 & 255) - 1, ring = (int)(look >> 16 & 255) - 1;
		float[] w = Widths(captions);
		float x = 0f;
		Font f = Theme.P(9.5f, (FontStyle)0);
		try
		{
			for (int i = 0; i < captions.Length; i++)
			{
				RectangleF r = new RectangleF(x, Theme.Px(3), w[i], base.Height - 2 * Theme.Px(3));
				if (i == chosen)
				{
					GraphicsPath p = Theme.Round(r, r.Height / 2f);
					try
					{
						SolidBrush fb = new SolidBrush(Theme.Green);
						try
						{
							g.FillPath((Brush)(object)fb, p);
						}
						finally
						{
							((IDisposable)fb)?.Dispose();
						}
					}
					finally
					{
						((IDisposable)p)?.Dispose();
					}
				}
				Graphics g2 = g;
				string s = captions[i];
				Font f2 = f;
				Color c;
				if (i == chosen)
				{
					c = Color.Black;
				}
				else
				{
					c = ((i == under) ? Color.White : Color.FromArgb(210, 210, 210));
				}
				Tx.Center(g2, s, f2, c, r);
				x += w[i];
			}
			PaintFocusRing(g, w, ring);
		}
		finally
		{
		}
	}

#if UISTRESS
	// For the bench: the middle of a pill, to click on.
	internal Point Middle(int pill)
	{
		float[] w = Widths();
		float x = 0f;
		for (int i = 0; i < pill; i++)
		{
			x += w[i];
		}
		return new Point((int)(x + w[pill] / 2f), base.Height / 2);
	}
#endif

	private int Hit(Point pt)
	{
		float[] w = Widths();
		float x = 0f;
		for (int i = 0; i < w.Length; i++)
		{
			if ((float)pt.X >= x && (float)pt.X <= x + w[i])
			{
				return i;
			}
			x += w[i];
		}
		return -1;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		int h = Hit(e.Location);
		if (h != hover)
		{
			hover = h;
			base.Invalidate();
		}
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		if (hover != -1)
		{
			hover = -1;
			base.Invalidate();
		}
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		if (base.CanFocus)
		{
			Focus();
		}
		int h = Hit(e.Location);
		if (h >= 0 && h != Selected)
		{
			Selected = h;
			focusIdx = h;
			base.Invalidate();
			Changed?.Invoke();
		}
	}

	private void PaintFocusRing(Graphics g, float[] w, int at)
	{
		if (at < 0 || at >= w.Length)
		{
			return;
		}
		float xr = 0f;
		for (int i = 0; i < at; i++)
		{
			xr += w[i];
		}
		// Along the pill's edge, half of it outside: the chosen pill is green like the ring, which shows only there.
		using GraphicsPath ring = Theme.Round(new RectangleF(xr, Theme.Px(3), w[at], base.Height - 2 * Theme.Px(3)), (base.Height - 2 * Theme.Px(3)) / 2f);
		Theme.FocusRing(g, ring);
	}
}
