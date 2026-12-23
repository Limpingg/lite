using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

// The scrolling list every Performance page is made of. Each row says two things in one badge on the left -
// whether the thing is ON or OFF, and whether that is HELPING or HURTING performance - and has a switch on
// the right showing the side it is on. Flipping the switch marks a change, which the row then spells out
// ("will turn OFF when you press Apply - that helps performance"); nothing is changed until the page's Apply.
//
// It is drawn by hand rather than built out of controls. The services page alone has over a hundred rows, and
// a control per row would mean several hundred window handles, each with its own paint and layout - on the one
// PC where this app must not cost anything. One control that paints only the rows you can see costs nothing
// when it is closed and very little when it is open. Text is measured once per layout, not per paint.
internal sealed class SwitchList : Control
{
	internal sealed class Row
	{
		// "<kind>:<what>" - what Apply gets back for this row.
		public string Id = "";

		// The program's file, when the row has one (start-up entries), for the Defender scan.
		public string Path = "";

		// The thing itself, named without a direction: "Pointer acceleration", not "Pointer acceleration off".
		public string Title = "";

		// What it does, wrapped under the title.
		public string Desc = "";

		// What switching it to the helping side gives up. Shown in a warmer colour.
		public string Cost = "";

		// How the state was found when it was not simply read (remembered, waiting for a restart).
		public string Note = "";

		// The thing's state: on | off | part | other | unknown, or "" for a row that has none.
		public string State = "";

		// Which side helps performance.
		public bool HelpsWhenOn;

		// For a Windows setting: the side applying it puts the thing on (Tweaks.Tweak.PerfOn), which is what
		// Apply needs. Usually HelpsWhenOn too, except where this PC's hardware turns it round.
		public bool AppliedOn;

		// safe | caution | risky.
		public string Risk = Tweaks.Safe;

		// PerfModel.Choice or Either when the row's costing side is not simply "hurting" (PerfModel.NeutralFor).
		public string Neutral = "";

		// Only the helping side can be set from here (Tweaks.Tweak.OneWay).
		public bool OneWay;

		// LiteSynapse changed it and it is still that way: UNDO MY CHANGES flips it back.
		public bool Ours;

		// A short tag after the title ("Uses the network", "Worth a look").
		public string Badge = "";

		// The side the user switched it to and has not applied yet; null for no change.
		public bool? Want;

		// It has a switch. False for a row that is only reported.
		public bool Can = true;

		// A group title rather than a thing.
		public bool Header;

		// For a header: "3 hurting · 2 your choice · 5 helping", filled in by the list.
		internal string Summary = "";

		public bool? Current => PerfModel.AsBool(State);

		public string Verdict => (State.Length == 0) ? "" : PerfModel.Verdict(State, HelpsWhenOn, Risk, Neutral);

		// The verdict of a side the row is not on (yet).
		internal string VerdictOf(bool on) => PerfModel.Verdict(on ? "on" : "off", HelpsWhenOn, Risk, Neutral);

		public bool Pending => Can && PerfModel.IsChange(Current, Want);

		// Laid out by Relayout().
		internal int Y;

		internal int H;

		internal int TitleH;

		internal float TitleW;

		internal float BadgeTextW;

		internal float TagW;

		internal int DescH;

		internal int CostH;

		internal int NoteH;

		internal int PendH;
	}

	private static int Pad => Theme.Px(14);

	// The badge column on the left: at least this wide, and wider when the badge text needs it.
	private static int MinBadgeW => Theme.Px(168);

	private int badgeW = MinBadgeW;

	// The width rows were last measured at, so a height-only resize does not measure them again.
	private int measuredWidth = -1;

	// The switch and its ON/OFF label on the right.
	private static int SwitchW => Theme.Px(40);

	private static int SwitchH => Theme.Px(22);

	private static int RightW => Theme.Px(96);

	private static readonly Color HurtColor = Color.FromArgb(240, 150, 60);

	private static readonly Color SafeColor = Color.FromArgb(120, 170, 230);

	private static readonly Color NeutralColor = Color.FromArgb(185, 185, 192);

	private static readonly Color UnknownColor = Color.FromArgb(140, 140, 146);

	private readonly VScrollBar bar = new VScrollBar();

	private List<Row> items = new List<Row>();

	private int hover = -1;

	private int selected = -1;

	private int total;

	// Raised when a switch is flipped or the selection moves.
	public event Action Changed;

	public SwitchList()
	{
		DoubleBuffered = true;
		BackColor = Theme.Bg;
		SetStyle(ControlStyles.Selectable, value: true);
		TabStop = true;
		bar.Dock = DockStyle.Right;
		bar.Width = Theme.Px(14);
		bar.SmallChange = Theme.Px(24);
		bar.LargeChange = Theme.Px(120);
		bar.ValueChanged += (object _1, EventArgs _2) =>
		{
			// The rows moved under a pointer that did not: the highlight has to follow what is under it now.
			UpdateHover(PointToClient(Cursor.Position));
			Invalidate();
		};
		Controls.Add(bar);
		DarkScroll.Apply(bar);
	}

	public List<Row> Items
	{
		get
		{
			return items;
		}
		set
		{
			items = value ?? new List<Row>();
			// The row under the cursor is gone with the old list; keeping its index would highlight whatever
			// now sits at that position.
			hover = -1;
			selected = -1;
			bar.Value = 0;
			measuredWidth = -1;
			Relayout();
		}
	}

	// New rows for the same page (a re-read after APPLY or CHECK AGAIN): the list stays where it was and the
	// selected row stays selected, so the user can see the row they just changed instead of the top.
	public void Refill(List<Row> rows)
	{
		int keep = bar.Value;
		string selectedId = SelectedRow?.Id;
		bool placeholder = !items.Any((Row r) => !r.Header);
		items = rows ?? new List<Row>();
		hover = -1;
		selected = string.IsNullOrEmpty(selectedId) ? -1 : items.FindIndex((Row r) => !r.Header && r.Id == selectedId);
		measuredWidth = -1;
		Relayout();
		if (!placeholder)
		{
			bar.Value = Math.Max(bar.Minimum, Math.Min(keep, Math.Max(0, total - Math.Max(1, Height))));
		}
	}

	// Rows switched to a side they are not on yet.
	public IEnumerable<Row> PendingRows => items.Where((Row r) => !r.Header && r.Pending);

	public int PendingCount => PendingRows.Count();

	// Rows on the hurting side that "fix all" may switch: only the ones marked safe. A "use with care" row
	// turns off a feature someone may use (Bluetooth, controllers, the keyboard's media keys) and a security
	// trade-off is never a fix, so both are left for the user to switch by hand, after reading the row.
	public IEnumerable<Row> Fixable => items.Where((Row r) => !r.Header && r.Can && r.Verdict == PerfModel.Hurting
		&& r.Risk == Tweaks.Safe && !r.Pending);

	// Rows LiteSynapse changed that can go back.
	public IEnumerable<Row> Undoable => items.Where((Row r) => r.Ours && r.Can && !r.OneWay && r.Current.HasValue && !r.Pending);

	public Row SelectedRow => (selected >= 0 && selected < items.Count) ? items[selected] : null;

	// Switches every hurting row to its helping side. Returns how many it switched.
	public int FixAll()
	{
		return Want(Fixable, (Row r) => r.HelpsWhenOn);
	}

	// Switches every row LiteSynapse changed to its other side. Returns how many it switched.
	public int UndoOurs()
	{
		return Want(Undoable, (Row r) => !r.Current.Value);
	}

	private int Want(IEnumerable<Row> which, Func<Row, bool> side)
	{
		List<Row> rows = which.ToList();
		foreach (Row r in rows)
		{
			r.Want = side(r);
		}
		if (rows.Count > 0)
		{
			Relayout();
			Raise();
		}
		return rows.Count;
	}

	// Forgets every switch that was flipped, without losing the list.
	public void ClearPending()
	{
		foreach (Row r in items)
		{
			r.Want = null;
		}
		Relayout();
		Raise();
	}

	// Drops the flips on these rows only (the ones an APPLY just tried), keeping any made since.
	public void ClearPending(ICollection<string> ids)
	{
		foreach (Row r in items)
		{
			if (ids.Contains(r.Id))
			{
				r.Want = null;
			}
		}
		Relayout();
		Raise();
	}

	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		if (Width <= 0 || Height <= 0)
		{
			return;
		}
		// Row heights depend only on the width: a height-only resize just moves the scroll range.
		if (TextWidth == measuredWidth)
		{
			UpdateScroll();
			Invalidate();
			return;
		}
		Relayout();
	}

	// The scroll bar's width is always kept free, shown or not: measuring at one width and painting at another
	// (the bar appearing after the rows were measured) cut the last line off wrapped descriptions.
	private int ListWidth => Math.Max(0, Width - bar.Width);

	private int TextWidth => Math.Max(Theme.Px(120), ListWidth - Pad * 2 - badgeW - Theme.Px(12));

	// Row heights depend on how the text wraps, so they are measured here and kept: painting and scrolling
	// never measure anything.
	private void Relayout()
	{
		Font pillFont = Theme.P(8f, FontStyle.Bold);
		badgeW = Math.Max(MinBadgeW, (int)Tx.Measure("PARTLY ON  ·  SAFE DEFAULT", pillFont).Width + Theme.Px(20));
		int width = TextWidth;
		measuredWidth = width;
		Font title = Theme.P(10.5f);
		Font small = Theme.P(9f);
		int titleLine = (int)Tx.Measure("X", title).Height;
		// Header counts first, so a header's summary is current when it is drawn.
		Row head = null;
		int hurt = 0;
		int choice = 0;
		int help = 0;
		foreach (Row r in items)
		{
			if (r.Header)
			{
				Summarise(head, hurt, choice, help);
				head = r;
				hurt = 0;
				choice = 0;
				help = 0;
				continue;
			}
			switch (r.Verdict)
			{
			case PerfModel.Hurting:
				hurt++;
				break;
			case PerfModel.Choice:
				choice++;
				break;
			case PerfModel.Helping:
				help++;
				break;
			}
		}
		Summarise(head, hurt, choice, help);
		int y = 0;
		foreach (Row r in items)
		{
			r.Y = y;
			if (r.Header)
			{
				r.DescH = (r.Desc.Length > 0) ? Lines(r.Desc, small, width + badgeW + Theme.Px(12)) : 0;
				r.H = Theme.Px(40) + r.DescH;
			}
			else
			{
				Measure(r, width, titleLine, small);
			}
			y += r.H;
		}
		total = y;
		UpdateScroll();
		Invalidate();
	}

	private void UpdateScroll()
	{
		int view = Math.Max(1, Height);
		int maxScroll = Math.Max(0, total - view);
		scrolls = total > view;
		bar.Visible = scrolls;
		// A VScrollBar's highest reachable Value is Maximum - LargeChange + 1. Setting both from the content
		// (Maximum = total - 1, LargeChange = view) gives exactly total - view, the last row; reading the
		// LargeChange getter instead returned a value clamped by the old Maximum.
		bar.Maximum = Math.Max(0, total - 1);
		bar.LargeChange = Math.Max(1, view);
		bar.SmallChange = Theme.Px(24);
		if (bar.Value > maxScroll)
		{
			bar.Value = maxScroll;
		}
	}

	// One row's height changed (its pending line came or went): measure that row only and move the ones below
	// it. A click must not re-measure a hundred and fifty rows of wrapped text.
	private void Reflow(int at)
	{
		if (at < 0 || at >= items.Count)
		{
			Relayout();
			return;
		}
		int before = items[at].H;
		Measure(items[at], TextWidth, (int)Tx.Measure("X", Theme.P(10.5f)).Height, Theme.P(9f));
		int delta = items[at].H - before;
		if (delta != 0)
		{
			for (int i = at + 1; i < items.Count; i++)
			{
				items[i].Y += delta;
			}
			total += delta;
			UpdateScroll();
		}
		Invalidate();
	}

	private static void Summarise(Row head, int hurt, int choice, int help)
	{
		if (head != null)
		{
			head.Summary = PerfModel.Counts(hurt, choice, help);
		}
	}

	private void Measure(Row r, int width, int titleLine, Font small)
	{
		// The switch keeps its column to itself.
		width -= r.Can ? RightW : 0;
		r.TitleH = titleLine;
		r.TitleW = Tx.Measure(r.Title, Theme.P(10.5f)).Width;
		r.DescH = (r.Desc.Length > 0) ? Lines(r.Desc, small, width) : 0;
		r.CostH = (r.Cost.Length > 0) ? Lines(r.Cost, small, width) + Theme.Px(2) : 0;
		r.NoteH = (r.Note.Length > 0) ? Lines(r.Note, small, width) + Theme.Px(2) : 0;
		// Measured in the bold it is painted in.
		r.PendH = r.Pending ? Lines(PendingText(r), Theme.P(9f, FontStyle.Bold), width) + Theme.Px(4) : 0;
		Font pill = Theme.P(8f, FontStyle.Bold);
		r.BadgeTextW = (r.State.Length > 0) ? Tx.Measure(BadgeText(r), pill).Width : 0f;
		r.TagW = (r.Badge.Length > 0) ? Tx.Measure(r.Badge, pill).Width : 0f;
		r.H = Math.Max(SwitchH + Theme.Px(20), Theme.Px(12) + r.TitleH + r.DescH + r.CostH + r.NoteH + r.PendH + Theme.Px(12));
	}

	private static int Lines(string text, Font f, int width)
	{
		return TextRenderer.MeasureText(text, f, new Size(Math.Max(Theme.Px(40), width), int.MaxValue),
			TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
	}

	// There is more than fits. Not bar.Visible: that is false for as long as the page is hidden, and the list is drawn
	// ahead of being shown.
	private bool scrolls;

	private int Scroll => scrolls ? bar.Value : 0;

	// "Will turn OFF when you press Apply - that helps performance."
	private static string PendingText(Row r)
	{
		if (!r.Want.HasValue)
		{
			return "";
		}
		return "Will turn " + (r.Want.Value ? "ON" : "OFF") + " when you press Apply - " +
			PerfModel.PendingEffect(r.Id, r.HelpsWhenOn, r.Risk, r.Neutral, r.Want.Value);
	}

	private static Color VerdictColor(string verdict)
	{
		return verdict switch
		{
			PerfModel.Helping => Theme.Green,
			PerfModel.Hurting => HurtColor,
			PerfModel.SafeDefault => SafeColor,
			PerfModel.Choice or PerfModel.Either => NeutralColor,
			_ => UnknownColor
		};
	}

	private static string BadgeText(Row r)
	{
		if (r.State == "unknown" || r.State == "other")
		{
			return (r.State == "other") ? "CUSTOM VALUE" : "CAN'T TELL";
		}
		return PerfModel.StateLabel(r.State) + "  ·  " + PerfModel.VerdictLabel(r.Verdict);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Theme.Bg);
		int view = Height;
		int off = Scroll;
		int width = ListWidth;
		for (int i = 0; i < items.Count; i++)
		{
			Row r = items[i];
			int y = r.Y - off;
			// Only what is on screen is drawn: a hundred rows off-screen cost one comparison each.
			if (y + r.H < 0)
			{
				continue;
			}
			if (y > view)
			{
				break;
			}
			if (r.Header)
			{
				PaintHeader(g, r, y, width);
			}
			else
			{
				PaintItem(g, r, y, width, i == hover, i == selected);
			}
		}
	}

	private void PaintHeader(Graphics g, Row r, int y, int width)
	{
		Font head = Theme.P(9f, FontStyle.Bold);
		Font small = Theme.P(9f);
		int side = (r.Summary.Length > 0) ? Theme.Px(300) : 0;
		Tx.Left(g, r.Title.ToUpperInvariant(), head, Theme.Green, new RectangleF(Pad, y + Theme.Px(14f), width - Pad * 2 - side, Theme.Px(18f)));
		if (side > 0)
		{
			Tx.Right(g, r.Summary, small, Theme.Dim, new RectangleF(width - Pad - side, y + Theme.Px(14f), side, Theme.Px(18f)));
		}
		if (r.Desc.Length > 0)
		{
			Tx.Wrap(g, r.Desc, small, Theme.Dim, new RectangleF(Pad, y + Theme.Px(34f), width - Pad * 2, r.DescH));
		}
		using Pen p = new Pen(Color.FromArgb(52, 52, 56));
		float line = Theme.Mid(y + r.H - Theme.Px(4));
		g.DrawLine(p, Pad, line, width - Pad, line);
	}

	private void PaintItem(Graphics g, Row r, int y, int width, bool isHover, bool isSelected)
	{
		RectangleF box = new RectangleF(Theme.Px(4), y + Theme.Px(2), width - 2 * Theme.Px(4), r.H - 2 * Theme.Px(2));
		if (isHover || r.Pending)
		{
			// With an outline, the path is the middle of that line, which lies just inside the box.
			float outline = Theme.Px(1.2f);
			using GraphicsPath hp = Theme.Round(r.Pending ? Theme.Inside(box, outline) : box, Theme.Px(8f));
			if (isHover)
			{
				using SolidBrush hb = new SolidBrush(Color.FromArgb(38, 38, 42));
				g.FillPath(hb, hp);
			}
			if (r.Pending)
			{
				// Outlined in the colour of where it is going, so a change that costs something stands out.
				using Pen pp = new Pen(VerdictColor(r.VerdictOf(r.Want.Value)), outline);
				g.DrawPath(pp, hp);
			}
		}
		if (isSelected)
		{
			using GraphicsPath sel = Theme.Round(new RectangleF(Theme.Px(5), y + Theme.Px(10), Theme.Px(3), r.H - 2 * Theme.Px(10)), Theme.Px(3) / 2f);
			using SolidBrush sb = new SolidBrush(Focused ? Theme.Green : Theme.Dim);
			g.FillPath(sb, sel);
			if (Focused)
			{
				// Inside the pending outline, which has to stay visible.
				using GraphicsPath ring = Theme.Round(RectangleF.Inflate(box, -Theme.Px(3), -Theme.Px(3)), Theme.Px(6f));
				Theme.FocusRing(g, ring);
			}
		}
		Font title = Theme.P(10.5f);
		Font small = Theme.P(9f);
		Font pill = Theme.P(8f, FontStyle.Bold);
		// The badge: ON/OFF and helping/hurting, in one place, in one colour.
		if (r.State.Length > 0)
		{
			PaintBadge(g, BadgeText(r), r.BadgeTextW, VerdictColor(r.Verdict), pill, Pad, y + Theme.Px(12), badgeW);
		}
		int tx = Pad + badgeW + Theme.Px(12);
		int textRight = width - Pad - (r.Can ? RightW : 0);
		Tx.Left(g, r.Title, title, Theme.Text, new RectangleF(tx, y + Theme.Px(10f), Math.Max(Theme.Px(40f), textRight - tx), r.TitleH + Theme.Px(2f)));
		if (r.Badge.Length > 0)
		{
			float bx = tx + Math.Min(r.TitleW + Theme.Px(10f), Math.Max(Theme.Px(40f), textRight - tx - Theme.Px(140f)));
			PaintTag(g, r.Badge, r.TagW, RiskColor(r.Risk), pill, (float)Math.Round(bx), y + Theme.Px(12));
		}
		if (r.Can)
		{
			PaintSwitch(g, r, width - Pad - SwitchW, y + Theme.Px(10));
		}
		int ty = y + Theme.Px(10) + r.TitleH;
		int descWidth = textRight - tx;
		if (r.DescH > 0)
		{
			Tx.Wrap(g, r.Desc, small, Theme.Dim, new RectangleF(tx, ty, descWidth, r.DescH));
			ty += r.DescH;
		}
		if (r.CostH > 0)
		{
			Tx.Wrap(g, r.Cost, small, CostColor(r.Risk), new RectangleF(tx, ty + Theme.Px(2), descWidth, r.CostH));
			ty += r.CostH;
		}
		if (r.NoteH > 0)
		{
			Tx.Wrap(g, r.Note, small, SafeColor, new RectangleF(tx, ty + Theme.Px(2), descWidth, r.NoteH));
			ty += r.NoteH;
		}
		if (r.PendH > 0)
		{
			Tx.Wrap(g, PendingText(r), Theme.P(9f, FontStyle.Bold), VerdictColor(r.VerdictOf(r.Want.Value)), new RectangleF(tx, ty + Theme.Px(4), descWidth, r.PendH));
		}
	}

	// The switch shows the side the row will be on: the pending one if it was flipped, else the current one.
	// A state that cannot be read and has not been flipped shows the knob in the middle.
	private static void PaintSwitch(Graphics g, Row r, int x, int y)
	{
		bool? side = r.Want ?? r.Current;
		Font label = Theme.P(8.5f, FontStyle.Bold);
		string text = side.HasValue ? (side.Value ? "ON" : "OFF") : "?";
		Color tint = side.HasValue ? VerdictColor(r.VerdictOf(side.Value)) : UnknownColor;
		Tx.Right(g, text, label, tint, new RectangleF(x - Theme.Px(52f), y, Theme.Px(46f), SwitchH));
		// As in Toggle: the track's box in whole pixels and, when it is outlined, the outline on whole pixels inside it.
		RectangleF box = new RectangleF(x + Theme.Px(1), y + Theme.Px(2), SwitchW - Theme.Px(3), SwitchH - Theme.Px(5));
		float line = Theme.Whole(1f);
		bool on = side == true;
		using GraphicsPath track = on ? Theme.Round(box, box.Height / 2f) : Theme.Round(Theme.Inside(box, line), (box.Height - line) / 2f);
		using (SolidBrush fill = new SolidBrush(on ? tint : Theme.Raised))
		{
			g.FillPath(fill, track);
		}
		if (!on)
		{
			using Pen edge = new Pen(side.HasValue ? tint : Color.FromArgb(110, 110, 116), line);
			g.DrawPath(edge, track);
		}
		float d = box.Height - 2 * Theme.Px(3);
		float kx = !side.HasValue ? (box.X + (box.Width - d) / 2f) : (on ? (box.Right - Theme.Px(4) - d) : (box.X + Theme.Px(4)));
		using SolidBrush knob = new SolidBrush(on ? Color.Black : Color.FromArgb(200, 200, 205));
		g.FillEllipse(knob, kx, box.Y + Theme.Px(3), d, d);
	}

	private static void PaintBadge(Graphics g, string text, float textW, Color colour, Font f, float x, float y, float maxWidth)
	{
		float w = Math.Min(maxWidth, textW + Theme.Px(18));
		// The path is the middle of the 1 px outline, which lies on the outermost pixels of the pill.
		using (GraphicsPath path = Theme.Round(Theme.Inside(new RectangleF(x, y, w, Theme.Px(18)), 1f), Theme.Px(9f)))
		{
			using SolidBrush b = new SolidBrush(Color.FromArgb(46, colour.R, colour.G, colour.B));
			g.FillPath(b, path);
			using Pen p = new Pen(colour, 1f);
			g.DrawPath(p, path);
		}
		Tx.Center(g, text, f, colour, new RectangleF(x, y, w, Theme.Px(18)));
	}

	private static void PaintTag(Graphics g, string text, float textW, Color colour, Font f, float x, float y)
	{
		float w = textW + Theme.Px(12);
		using (GraphicsPath path = Theme.Round(Theme.Inside(new RectangleF(x, y + Theme.Px(1), w, Theme.Px(16)), 1f), Theme.Px(8f)))
		{
			using Pen p = new Pen(Color.FromArgb(150, colour.R, colour.G, colour.B), 1f);
			g.DrawPath(p, path);
		}
		Tx.Center(g, text, f, colour, new RectangleF(x, y + Theme.Px(1), w, Theme.Px(16)));
	}

	private static Color RiskColor(string risk)
	{
		switch (risk)
		{
		case Tweaks.Risky:
			return Color.FromArgb(235, 90, 90);
		case Tweaks.Caution:
			return Color.FromArgb(235, 180, 60);
		default:
			return Theme.Dim;
		}
	}

	private static Color CostColor(string risk)
	{
		return (risk == Tweaks.Risky) ? Color.FromArgb(220, 120, 120) : Color.FromArgb(175, 160, 120);
	}

	// ---- Input ----------------------------------------------------------------------------------------

	private int RowAt(int y)
	{
		int at = y + Scroll;
		for (int i = 0; i < items.Count; i++)
		{
			if (at >= items[i].Y && at < items[i].Y + items[i].H)
			{
				return i;
			}
		}
		return -1;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (UpdateHover(e.Location))
		{
			Invalidate();
		}
	}

	// The row under a point, and the hand cursor over a switch. True when the highlighted row changed.
	private bool UpdateHover(Point p)
	{
		int at = ClientRectangle.Contains(p) ? RowAt(p.Y) : -1;
		if (at >= 0 && items[at].Header)
		{
			at = -1;
		}
		Cursor = (at >= 0 && items[at].Can && OnSwitch(p.X)) ? Cursors.Hand : Cursors.Default;
		if (at == hover)
		{
			return false;
		}
		hover = at;
		return true;
	}

	// The switch, its ON/OFF label and the badge are what flip a row; the rest of the row only selects it,
	// so picking a start-up program to scan does not also queue turning it off.
	private bool OnSwitch(int x)
	{
		return x >= ListWidth - Pad - RightW - Theme.Px(8) || (x >= Pad && x < Pad + badgeW);
	}

	protected override void OnMouseEnter(EventArgs e)
	{
		base.OnMouseEnter(e);
		// Windows delivers WM_MOUSEWHEEL to the focused window, and WinForms bubbles an unhandled wheel
		// message up the parent chain rather than down to the control under the pointer. Without this the
		// wheel scrolls nothing after the first tab switch, because ShowPage clears the host's controls and
		// takes the focused one with them.
		if (!Focused && CanFocus)
		{
			Focus();
		}
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		base.OnMouseLeave(e);
		if (hover != -1)
		{
			hover = -1;
			Invalidate();
		}
	}

	// A click on a row's switch (or its badge) flips it; a click anywhere else on the row selects it, for
	// SCAN WITH DEFENDER, without changing anything.
	private void Flip(int at)
	{
		Row r = items[at];
		r.Want = PerfModel.NextWant(r.Current, r.Want, r.HelpsWhenOn, r.OneWay);
		if (!r.Pending)
		{
			r.Want = null;
		}
		Reflow(at);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		return keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or Keys.Space or Keys.Enter
			|| base.IsInputKey(keyData);
	}

	private bool flipKeyDown;

	// Arrows pick a row, Space or Enter flips its switch.
	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		int step;
		switch (e.KeyCode)
		{
		case Keys.Up: step = -1; break;
		case Keys.Down: step = 1; break;
		case Keys.PageUp: step = -8; break;
		case Keys.PageDown: step = 8; break;
		case Keys.Home: step = -items.Count; break;
		case Keys.End: step = items.Count; break;
		case Keys.Space:
		case Keys.Enter:
			e.Handled = true;
			if (!flipKeyDown && SelectedRow is { Header: false, Can: true })
			{
				flipKeyDown = true;
				Flip(selected);
				Raise();
			}
			return;
		default:
			return;
		}
		e.Handled = true;
		List<int> rows = Enumerable.Range(0, items.Count).Where((int i) => !items[i].Header).ToList();
		if (rows.Count == 0)
		{
			return;
		}
		int at = rows.IndexOf(selected);
		selected = rows[Math.Clamp(at < 0 ? 0 : at + step, 0, rows.Count - 1)];
		// The first row brings its group title with it.
		int from = (selected > 0 && items[selected - 1].Header) ? items[selected - 1].Y : items[selected].Y;
		int to = items[selected].Y + items[selected].H;
		int value = (from < bar.Value) ? from : (to > bar.Value + Height) ? to - Height : bar.Value;
		bar.Value = Math.Clamp(value, 0, Math.Max(0, total - Math.Max(1, Height)));
		Invalidate();
		Raise();
	}

	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		flipKeyDown = false;
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.OnGotFocus(e);
		// Reached with the keyboard: pick the first row on screen. The pointer moving in also takes the focus
		// (OnMouseEnter), and that picks nothing.
		if (selected < 0 && !ClientRectangle.Contains(PointToClient(Cursor.Position)))
		{
			selected = items.FindIndex((Row r) => !r.Header && r.Y >= Scroll);
		}
		Invalidate();
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		flipKeyDown = false;
		Invalidate();
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (!Focused && CanFocus)
		{
			Focus();
		}
		if (e.Button != MouseButtons.Left)
		{
			return;
		}
		int at = RowAt(e.Y);
		if (at < 0 || items[at].Header)
		{
			return;
		}
		Row r = items[at];
		selected = at;
		if (r.Can && OnSwitch(e.X))
		{
			Flip(at);
		}
		else
		{
			Invalidate();
		}
		Raise();
	}

	private void Raise()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception ex)
		{
			Cfg.Log("switch list: " + ex.Message);
		}
	}

	protected override void OnMouseWheel(MouseEventArgs e)
	{
		base.OnMouseWheel(e);
		if (!scrolls)
		{
			return;
		}
		// Scaled rather than divided: a touchpad or a free-spinning wheel sends deltas under 120, which
		// integer division turned into no scroll at all.
		int step = -e.Delta * Theme.Px(60) / 120;
		// The same reachable maximum the scrollbar itself enforces, worked out from the content rather than
		// from the clamped LargeChange getter.
		int maxScroll = Math.Max(0, total - Math.Max(1, Height));
		bar.Value = Math.Max(bar.Minimum, Math.Min(maxScroll, bar.Value + step));
	}
}
