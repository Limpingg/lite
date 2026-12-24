using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal class TopTabs : Control, ILooks
{
	// By tab number. An entry without a caption is no tab: it is never drawn, hit or put in Order (see TabOrder).
	public (string text, string glyph)[] Items = Array.Empty<(string, string)>();

	// Setting it asks for a new drawing by itself, and only when it changes.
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

	public List<int> Order = new List<int>();

	private int hover = -1;

	private int downIdx = -1;

	private int downX;

	private bool dragging;

	// The tab the keyboard ring is on (an Items index), which may differ from Selected until Space/Enter commits.
	private int focusIdx = -1;

	public event Action Changed;

	public event Action OrderChanged;

	// ---- Looks (Retained) ---------------------------------------------------------------------------------

	// Everything the drawing shows, as one number: the chosen tab, the one under the mouse, the one with the keyboard ring
	// and the order of the tabs. Four bits each, plus one. A tab that is being dragged follows the mouse, and that has no number.
	public long Look => dragging ? -1 : LookOf(Selected, hover, Ring(Selected));

	// As it will look with another tab chosen and nothing else changed.
	public long LookWith(int chosen)
	{
		return dragging ? -1 : LookOf(chosen, hover, Ring(chosen));
	}

	// The mouse is on one of the tabs.
	public bool Hovered => hover >= 0;

	// As it looks after a click on a tab: the mouse is on it, and so is the keyboard.
	public long LookClicked(int chosen)
	{
		return LookOf(chosen, chosen, base.Enabled ? chosen : -1);
	}

	// As it looks with the mouse and the keyboard somewhere else.
	public long LookAlone(int chosen)
	{
		return LookOf(chosen, -1, -1);
	}

	// The tab under the mouse changes with every move across the bar: enough for those and the ones a click leads to.
	public int Pictures => 8;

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

	private int Ring(int chosen)
	{
		if (!base.Focused || !base.Enabled)
		{
			return -1;
		}
		int fi = (focusIdx >= 0) ? focusIdx : chosen;
		return Order.Contains(fi) ? fi : -1;
	}

	private long LookOf(int chosen, int under, int ring)
	{
		long look = (long)((chosen + 1) & 15) | (long)((under + 1) & 15) << 4 | (long)((ring + 1) & 15) << 8;
		int at = 12;
		foreach (int i in Order)
		{
			if (at > 56)
			{
				break;
			}
			look |= (long)((i + 1) & 15) << at;
			at += 4;
		}
		return look;
	}

	public TopTabs()
	{
		base.DoubleBuffered = true;
		base.Cursor = Cursors.Hand;
		base.BackColor = Theme.Top;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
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
		// Several call sites set Selected directly (bypassing Changed); re-syncing here keeps the ring correct.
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
		if (!base.Enabled)
		{
			return;
		}
		Normalize();
		if (Order.Count == 0)
		{
			return;
		}
		int fi = (focusIdx >= 0) ? focusIdx : Selected;
		// Left/Right walk the VISUAL order (Order), not the raw Items index, so the ring moves the way it looks.
		int pos = Math.Max(0, Order.IndexOf(fi));
		switch (e.KeyCode)
		{
		case Keys.Left:
			focusIdx = Order[Math.Max(0, pos - 1)];
			break;
		case Keys.Right:
			focusIdx = Order[Math.Min(Order.Count - 1, pos + 1)];
			break;
		case Keys.Home:
			focusIdx = Order[0];
			break;
		case Keys.End:
			focusIdx = Order[Order.Count - 1];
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
		if (fi != focusIdx)
		{
			base.Invalidate();
		}
		e.Handled = true;
	}

	// The order list last checked, and the tabs it was checked for, so a hit test or a paint does not rebuild it
	// every time.
	private List<int> normalized;

	private (string text, string glyph)[] normalizedFor;

	private void Normalize()
	{
		if (normalized != null && ReferenceEquals(normalized, Order) && ReferenceEquals(normalizedFor, Items) && Order.Count == tabCount)
		{
			return;
		}
		List<int> o = TabOrder.Clean(Order, Items);
		Order = o;
		normalized = o;
		normalizedFor = Items;
		tabCount = o.Count;
	}

	// How many of Items are tabs.
	private int tabCount;

	// Each tab is its glyph, its caption and some padding. With all the tabs that can be wider than the window
	// at the minimum size, or at a display scale above 100% where the text grows and the window does not -
	// and this row has no wrap and no scroll, so an overflowing tab was simply clipped off the right edge.
	// When the total does not fit, the padding is squeezed down to a floor before anything is cut.
	// Caption widths are measured once per set of tabs and the layout once per width, not on every mouse move
	// (a 1000 Hz mouse over the bar meant thousands of text measurements a second).
	private (string text, string glyph)[] measuredFor;

	private float[] textWidths = Array.Empty<float>();

	private float[] layout;

	private float layoutWidth = -1f;

	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		layout = null;
		base.Invalidate();
	}

	private float[] Widths()
	{
		if (!ReferenceEquals(measuredFor, Items))
		{
			Font tf = Theme.P(9.5f, (FontStyle)0);
			textWidths = Items.Select(((string text, string glyph) i) => (i.text == null) ? 0f : Tx.Measure(i.text.ToUpperInvariant(), tf).Width).ToArray();
			measuredFor = Items;
			layout = null;
		}
		if (layout != null && layoutWidth == base.Width)
		{
			return layout;
		}
		layout = Compute();
		layoutWidth = base.Width;
		return layout;
	}

	private float[] Compute()
	{
		Font f = Theme.P(9.5f, (FontStyle)0);
		try
		{
			float[] text = textWidths;
			// Whole pixels throughout, at every scale: a tab that starts at a fraction has blurred sides.
			float glyph = Theme.Px(46);
			float padding = Theme.Px(18);
			float minPadding = Theme.Px(4);
			// An entry that is no tab takes no room.
			int tabs = Items.Count(((string text, string glyph) i) => i.text != null);
			float[] w = text.Select((float t, int i) => (Items[i].text == null) ? 0f : glyph + t + padding).ToArray();
			float available = base.Width - 2 * Theme.Px(4) - Theme.Px(4) * Math.Max(0, tabs - 1);
			float total = w.Sum();
			if (available <= 0f || total <= available)
			{
				return w;
			}
			// Take the overflow out of the padding, evenly, no further than the floor.
			float over = total - available;
			float give = Math.Min((float)Math.Ceiling(over / Math.Max(1, tabs)), padding - minPadding);
			return text.Select((float t, int i) => (Items[i].text == null) ? 0f : glyph + t + padding - give).ToArray();
		}
		finally
		{
			if (f != null)
			{
			}
		}
	}

	private float[] Lefts(float[] w)
	{
		float[] x = new float[Items.Length];
		float cur = Theme.Px(4);
		foreach (int i in Order)
		{
			x[i] = cur;
			cur += w[i] + Theme.Px(4);
		}
		return x;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(base.BackColor);
		Normalize();
		float[] w = Widths();
		float[] xs = Lefts(w);
		Font f = Theme.P(9.5f, (FontStyle)0);
		try
		{
			Font gf = Theme.P(8.5f, (FontStyle)1);
			try
			{
				// What it shows: as it is, or as Retained asks for it (As).
				int chosen = Selected, under = hover, ring = Ring(Selected), up = dragging ? downIdx : -1;
				if (pretend >= 0)
				{
					chosen = (int)(pretend & 15) - 1;
					under = (int)(pretend >> 4 & 15) - 1;
					ring = (int)(pretend >> 8 & 15) - 1;
					up = -1;
				}
				foreach (int i in Order)
				{
					float x = xs[i];
					RectangleF r = new RectangleF(x, Theme.Px(3), w[i], base.Height - Theme.Px(4));
					bool lifted = i == up;
					bool sel = i == chosen;
					// The selected tab is a soft raised surface with a short accent bar along its bottom, the way
					// Windows 11 marks the current page; the tab under the pointer gets the surface alone.
					if (sel || lifted || i == under)
					{
						using GraphicsPath p = Theme.Round(r, Theme.Px(6f));
						using SolidBrush fb = new SolidBrush(lifted ? Color.FromArgb(40, 40, 40) : (sel ? Theme.Deep : Theme.Hover));
						g.FillPath(fb, p);
					}
					if (sel && !lifted)
					{
						float bw = Math.Min(Theme.Px(28f), w[i] - Theme.Px(16f));
						using GraphicsPath bar = Theme.Round(new RectangleF(x + (w[i] - bw) / 2f, base.Height - Theme.Px(5), bw, Theme.Px(3)), Theme.Px(3) / 2f);
						using SolidBrush gb2 = new SolidBrush(Theme.Green);
						g.FillPath(gb2, bar);
					}
					float cx = x + Theme.Px(24f);
					float cy = (float)base.Height / 2f + Theme.Px(1f);
					SolidBrush gb = new SolidBrush(Theme.Green);
					try
					{
						g.FillEllipse((Brush)(object)gb, cx - Theme.Px(11f), cy - Theme.Px(11f), Theme.Px(22f), Theme.Px(22f));
					}
					finally
					{
						((IDisposable)gb)?.Dispose();
					}
					Tx.Center(g, Items[i].glyph, gf, Color.Black, new RectangleF(cx - Theme.Px(11f), cy - Theme.Px(11f), Theme.Px(22f), Theme.Px(22f)));
					Tx.Left(g, Items[i].text.ToUpperInvariant(), f, (i == chosen || i == under) ? Color.White : Color.FromArgb(205, 205, 205), new RectangleF(x + Theme.Px(42f), 0f, w[i] - Theme.Px(44f), base.Height));
				}
				if (ring >= 0 && Order.Contains(ring))
				{
					// Along the tab's edge, as it always was: further in, it would run into the green bar.
					using GraphicsPath edge = Theme.Round(new RectangleF(xs[ring], Theme.Px(3), w[ring], base.Height - Theme.Px(4)), Theme.Px(6f));
					Theme.FocusRing(g, edge);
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

#if UISTRESS
	// For the bench: the middle of a tab, to click on.
	internal Point Middle(int tab)
	{
		Normalize();
		float[] w = Widths();
		return new Point((int)(Lefts(w)[tab] + w[tab] / 2f), base.Height / 2);
	}
#endif

	private int Hit(Point pt)
	{
		Normalize();
		float[] w = Widths();
		float[] xs = Lefts(w);
		// The tabs only: an entry that is no tab has no place.
		foreach (int i in Order)
		{
			if ((float)pt.X >= xs[i] && (float)pt.X <= xs[i] + w[i])
			{
				return i;
			}
		}
		return -1;
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		if ((int)e.Button == 1048576)
		{
			downIdx = Hit(e.Location);
			downX = e.X;
			dragging = false;
			if (downIdx >= 0)
			{
				focusIdx = downIdx;
				base.Invalidate();
				if (base.CanFocus)
				{
					Focus();
				}
				base.Capture = true;
			}
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		if (downIdx >= 0 && (e.Button & MouseButtons.Left) != 0)
		{
			if (!dragging && Math.Abs(e.X - downX) > Theme.Px(8))
			{
				dragging = true;
				base.Cursor = Cursors.SizeAll;
			}
			if (dragging)
			{
				Normalize();
				float[] w = Widths();
				float[] xs = Lefts(w);
				int cur = Order.IndexOf(downIdx);
				int target = cur;
				for (int k = 0; k < Order.Count; k++)
				{
					int i = Order[k];
					// Past a wider tab only once the dragged one would land under the pointer; otherwise the next mouse
					// message swaps them back, and so on.
					float d = w[downIdx];
					if ((float)e.X >= xs[i] && (float)e.X <= xs[i] + w[i] &&
						(k == cur || (k > cur ? (float)e.X >= xs[i] + w[i] - d : (float)e.X <= xs[i] + d)))
					{
						target = k;
						break;
					}
				}
				if (e.X < Theme.Px(4))
				{
					target = 0;
				}
				else
				{
					float num = e.X;
					List<int> order = Order;
					float num2 = xs[order[order.Count - 1]];
					List<int> order2 = Order;
					if (num > num2 + w[order2[order2.Count - 1]])
					{
						target = Order.Count - 1;
					}
				}
				if (target != cur)
				{
					Order.RemoveAt(cur);
					Order.Insert(target, downIdx);
					base.Invalidate();
				}
				return;
			}
		}
		int h = Hit(e.Location);
		if (h != hover)
		{
			hover = h;
			base.Invalidate();
		}
	}

	protected override void OnMouseUp(MouseEventArgs e)
	{
		bool wasDrag = dragging;
		int idx = downIdx;
		downIdx = -1;
		dragging = false;
		base.Capture = false;
		base.Cursor = Cursors.Hand;
		if (idx >= 0)
		{
			if (wasDrag)
			{
				base.Invalidate();
				OrderChanged?.Invoke();
			}
			else if (Hit(e.Location) == idx && idx != Selected)
			{
				Selected = idx;
				focusIdx = idx;
				base.Invalidate();
				Changed?.Invoke();
			}
		}
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		if (!dragging && hover != -1)
		{
			hover = -1;
			base.Invalidate();
		}
	}
}
