using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

// The whole window as one picture for each page, put on the screen in one copy instead of having Windows ask a hundred
// controls in turn; and that picture put there before a page change is even made, when it is known to be what the change
// will end with.
//
// What a picture of the window shows is written down as numbers (See): for every control that shows, where it is, and the
// number of its own picture, which is made from that picture's pixels. A picture of the window is right for as long as
// looking again gives the same numbers. Before a page change the window is looked at as the change will leave it
// (Ahead): the controls that will show are found by their own windows, not by what shows now, and nothing is drawn. The
// picture goes on the screen only if those numbers are the picture's own. The change is then made as always and ends
// with the look at the window as it is: should that differ, the picture is put together again and copied once more.
internal sealed partial class Retained
{
	// A page as it was last put together, with everything around it.
	private sealed class Frame
	{
		public nint Picture;

		public int Width;

		public int Height;

		// What See found when the picture was made.
		public long[] Look;

		// What Windows draws itself: text boxes, lists, tables, scroll bars.
		public Part[] Parts = Array.Empty<Part>();

		// Those are in the picture too, and known to be right there (Natives).
		public bool Printed;

		// That was tried since the picture was put together or the page last shown anew: nothing more to do for them.
		public bool Tried;

#if UISTRESS
		// Which part is not known to be right, and why.
		public string NotRight = "";
#endif

		// The count of changes (Touch) at which the page was last known to show what it would be loaded with.
		public long Checked = -1;

		public long Used;

		public Control Root;

		public bool Fits(int w, int h)
		{
			return Picture != 0 && Width == w && Height == h;
		}

		// Number by number: nothing else can pass for the same window.
		public bool Same(List<long> look, List<Part> parts)
		{
			if (Look == null || Look.Length != look.Count)
			{
				return false;
			}
			for (int i = 0; i < Look.Length; i++)
			{
				if (Look[i] != look[i])
				{
					return false;
				}
			}
			return SameParts(parts);
		}

		public bool SameParts(List<Part> parts)
		{
			if (Parts.Length != parts.Count)
			{
				return false;
			}
			for (int i = 0; i < Parts.Length; i++)
			{
				if (Parts[i].Control != parts[i].Control || Parts[i].Kind != parts[i].Kind || Parts[i].At != parts[i].At || Parts[i].Shows != parts[i].Shows)
				{
					return false;
				}
			}
			return true;
		}

		public void Forget()
		{
			if (Picture != 0)
			{
				Free(Picture);
			}
			Picture = 0;
			Look = null;
			Parts = Array.Empty<Part>();
		}
	}

	// Something in the window that Windows draws.
	private struct Part
	{
		public Control Control;

		// All of the control, in the window, and the piece of it that shows.
		public Rectangle At;

		public Rectangle Shows;

		// 0: the control. 1: only the scroll bar at the right of a panel that scrolls. 2: the one at its bottom.
		public int Kind;
	}

	// A control with numbered looks, as the walk met it.
	private struct Slot
	{
		// Where its number is in the list.
		public int At;

		public Retained Kept;

		public long Look;

		public Rectangle Shows;

		public Point Place;

		public int W, H;
	}

	// Of the window on this thread.
	[ThreadStatic]
	private static Dictionary<Control, Frame> pagesOfThread;

	private static Dictionary<Control, Frame> pages => pagesOfThread ??= new Dictionary<Control, Frame>();

	// Four bytes a pixel: about 92 MB at the most. A window of the usual size has all its fourteen pages in half of
	// that (48 MB at 100 %); one at 150 %, or one that fills a 1920x1080 screen, has twelve; one that fills a
	// 2560x1440 screen has the last six.
	private const long MostPixels = 24_000_000;

	[ThreadStatic]
	private static long uses;

	// Counts what may have changed the things pages show without any control being told: see Touch.
	[ThreadStatic]
	private static long changes;

	public static long Changes => changes;

	// Something happened that may change what a page shows when it is next loaded: a click or a key on a page, news from
	// the service, the window coming back to the front. No picture of a page is shown ahead until the page was loaded and
	// looked at again (Prepare).
	public static void Touch()
	{
		changes++;
		Stir();
	}

	// Told when there may be work for Prepare.
	[ThreadStatic]
	private static Action stirred;

	public static void Stirs(Action told)
	{
		stirred = told;
	}

	private static void Stir()
	{
		stirred?.Invoke();
	}

	// The picture that was put on the window ahead of the page change now being made.
	[ThreadStatic]
	private static Frame early;

	public static bool ShownAhead => early != null;

	// ---- What a page change is going to show ---------------------------------------------------------------

	// The window as a page change will leave it, told before the change is made: the page, and for the controls around it
	// whether each will show, where, and in which look. Whatever is not told stays as it is.
	internal sealed class Ahead
	{
		internal Control Root;

		internal Control Shown;

		private Control[] controls = new Control[24];

		private Rectangle[] places = new Rectangle[24];

		private long[] looks = new long[24];

		private byte[] told = new byte[24];

		private int count;

		// How far below the window the deepest of them is: further down nothing is looked up.
		internal int Depth;

		private const byte Said = 1, Showing = 2, Placed = 4, Looked = 8, Keeps = 16;

		public void Start(Control root, Control shown)
		{
			Array.Clear(controls, 0, count);
			count = 0;
			Depth = 0;
			Root = root;
			Shown = shown;
		}

		private int Entry(Control c)
		{
			for (int i = 0; i < count; i++)
			{
				if (controls[i] == c)
				{
					return i;
				}
			}
			if (count == controls.Length)
			{
				Array.Resize(ref controls, 2 * count);
				Array.Resize(ref places, 2 * count);
				Array.Resize(ref looks, 2 * count);
				Array.Resize(ref told, 2 * count);
			}
			int depth = 0;
			for (Control p = c; p != null && p != Root; p = p.Parent)
			{
				depth++;
			}
			Depth = Math.Max(Depth, depth);
			controls[count] = c;
			told[count] = 0;
			return count++;
		}

		public void Show(Control c, bool shows)
		{
			int i = Entry(c);
			told[i] = (byte)((told[i] & ~Showing) | Said | (shows ? Showing : 0));
		}

		// keepsInside: at another size the controls in it stay where they are, but for the ones that are told here.
		// Without it, a control that is going to have another size is not looked into: where its insides would go is
		// only known once it has that size.
		public void Place(Control c, Rectangle at, bool keepsInside = false)
		{
			int i = Entry(c);
			places[i] = at;
			told[i] |= (byte)(Placed | (keepsInside ? Keeps : 0));
		}

		public void Look(Control c, long look)
		{
			int i = Entry(c);
			looks[i] = look;
			told[i] |= Looked;
		}

		private int Find(Control c)
		{
			for (int i = 0; i < count; i++)
			{
				if (controls[i] == c)
				{
					return i;
				}
			}
			return -1;
		}

		// Whether a control will show, by what was told or else by its own window: Control.Visible is false for
		// everything on a page that is hidden.
		internal bool Shows(Control c, int depth, out Rectangle at, out bool placed)
		{
			int i = (depth <= Depth) ? Find(c) : -1;
			placed = i >= 0 && (told[i] & Placed) != 0;
			at = placed ? places[i] : c.Bounds;
			if (i >= 0 && (told[i] & Said) != 0)
			{
				return (told[i] & Showing) != 0;
			}
			return OwnShows(c);
		}

		internal bool KeepsInside(Control c, int depth)
		{
			int i = (depth <= Depth) ? Find(c) : -1;
			return i >= 0 && (told[i] & Keeps) != 0;
		}

		internal bool Look(Control c, int depth, out long look)
		{
			int i = (depth <= Depth) ? Find(c) : -1;
			look = (i >= 0) ? looks[i] : 0;
			return i >= 0 && (told[i] & Looked) != 0;
		}

		// Where a control is going to be.
		public Rectangle Where(Control c)
		{
			int i = Find(c);
			return (i >= 0 && (told[i] & Placed) != 0) ? places[i] : c.Bounds;
		}

		// The inside of a control that will be another size: ours have no border.
		internal Size Inside(Control c)
		{
			int i = Find(c);
			return (i >= 0 && (told[i] & Placed) != 0 && places[i].Size != c.Size) ? places[i].Size : c.ClientSize;
		}
	}

	// A control's own window is set to show, whatever its parents are. (WinForms keeps that style in step with the
	// control's own Visible even while a parent is hidden, see Control.SetVisibleCore.)
	private static bool OwnShows(Control c)
	{
		const int Style = -16, Visible = 0x10000000;
		return c.IsHandleCreated && (GetWindowLong(c.Handle, Style) & Visible) != 0;
	}

	// ---- Looking at the window ---------------------------------------------------------------------------

	// What See found: the numbers, what Windows draws itself, and the controls with numbered looks.
	[ThreadStatic]
	private static List<long> looking;

	[ThreadStatic]
	private static List<Part> parting;

	[ThreadStatic]
	private static List<Slot> slots;

	[ThreadStatic]
	private static List<int> mending;

	// Set while the window is looked at as a page change will leave it.
	[ThreadStatic]
	private static Ahead foreseen;

	[ThreadStatic]
	private static bool mayDraw;

	// Something could not be told without drawing, or could not be drawn.
	[ThreadStatic]
	private static bool unsure;

	// Everything that shows in root, as numbers; with a page to draw on, also as a picture. With a plan: as the page change
	// will leave it. False: it cannot be told (without draw: not without drawing something first).
	private static bool See(Control root, Ahead plan, int w, int h, bool draw, nint page)
	{
		(looking ??= new List<long>()).Clear();
		(parting ??= new List<Part>()).Clear();
		(slots ??= new List<Slot>()).Clear();
#if UISTRESS
		who.Clear();
		doubted = null;
#endif
		Note(w, root);
		Note(h, root);
		Note(windows, root);
		foreseen = plan;
		mayDraw = draw;
		unsure = false;
		try
		{
			Walk(root, 0, Point.Empty, new Size(w, h), new Rectangle(0, 0, w, h), page, Memory(0), null, Point.Empty, Rgb(root.BackColor));
		}
		finally
		{
			foreseen = null;
		}
		return !unsure;
	}

	// c with everything in it, at a place in the window; clip is the part of the window it may touch. A see-through panel
	// shows what the nearest parent that is not see-through draws in its place, as Windows has it drawn: the picture of
	// under, which lies at underAt, or else one colour.
	private static void Note(long number, Control of)
	{
		looking.Add(number);
#if UISTRESS
		who.Add(of);
#endif
	}

	private static void Doubt(Control of)
	{
		unsure = true;
#if UISTRESS
		doubted = of;
#endif
	}

	private static void Walk(Control c, int depth, Point at, Size size, Rectangle clip, nint page, nint from, Retained under, Point underAt, int colour)
	{
		Retained r = null;
		bool kept = depth > 0 && all.TryGetValue(c, out r);
		if (kept)
		{
			long number, want = -1;
			if (r.looks != null && !(foreseen != null && foreseen.Look(c, depth, out want)))
			{
				want = r.looks.Look;
			}
			if (want >= 0)
			{
				number = r.Number(want, size.Width, size.Height, mayDraw);
			}
			else
			{
				// As it is, and only at the size it has.
				number = (size == c.Size && (r.Unchanged() || (mayDraw && r.Render()))) ? r.Number() : 0;
			}
			Note(1, c);
			Note(number, c);
			if (number == 0)
			{
				Doubt(c);
#if UISTRESS
				doubt = (want < 0) ? $"no look, size {size} of {c.Size}, unchanged {r.Unchanged()}"
					: $"look {want:X} of {r.looks.Look:X}, size {size} of {c.Size}, unchanged {r.Unchanged()}, sound {r.Sound()}, put aside {r.Find(want, size.Width, size.Height) != null}";
#endif
				return;
			}
			if (want >= 0)
			{
				slots.Add(new Slot { At = looking.Count - 1, Kept = r, Look = want, Shows = clip, Place = at, W = size.Width, H = size.Height });
			}
			if (page != 0)
			{
				nint bits = (want >= 0) ? r.Bits(want, size.Width, size.Height, draw: true) : (r.Ready() ? r.picture : 0);
				if (bits == 0)
				{
					Doubt(c);
					return;
				}
				Copy(page, from, bits, clip, at);
			}
			if (want >= 0)
			{
				under = null;
				colour = Rgb(c.BackColor);
			}
			else
			{
				under = r;
				underAt = at;
			}
		}
		else if (depth == 0 || Plain(c))
		{
			Note(2, c);
			Note(c.BackColor.ToArgb(), c);
			if (c.BackColor.A == 255)
			{
				under = null;
				colour = Rgb(c.BackColor);
			}
			if (page != 0 && (under == null || !under.Ready() || !Copy(page, from, under.picture, clip, underAt)))
			{
				RECT area = new RECT { Left = clip.Left, Top = clip.Top, Right = clip.Right, Bottom = clip.Bottom };
				SetDCBrushColor(page, colour);
				FillRect(page, ref area, GetStockObject(DcBrush));
			}
		}
		else
		{
			Note(3, c);
			parting.Add(new Part { Control = c, At = new Rectangle(at, size), Shows = clip, Kind = 0 });
			return;
		}
		// Going to be another size: where the controls in it will be is known only for the ones that were told.
		bool moved = foreseen != null && depth > 0 && size != c.Size && !foreseen.KeepsInside(c, depth);
		if (depth > 0 && c is ScrollableControl scrolls && scrolls.AutoScroll)
		{
			// Its scroll bars are in its border, where nothing of ours is drawn; how far it is scrolled moves what is in it.
			if (size != c.Size)
			{
				Doubt(c);
				return;
			}
			Size inside = c.ClientSize;
			Point scrolled = scrolls.AutoScrollPosition;
			Size whole = scrolls.DisplayRectangle.Size;
			Note(((long)inside.Width << 32) | (uint)inside.Height, c);
			Note(((long)scrolled.X << 32) | (uint)scrolled.Y, c);
			Note(((long)whole.Width << 32) | (uint)whole.Height, c);
			if (inside.Width < size.Width)
			{
				Rectangle bar = Rectangle.Intersect(clip, new Rectangle(at.X + inside.Width, at.Y, size.Width - inside.Width, size.Height));
				if (bar.Width > 0 && bar.Height > 0)
				{
					parting.Add(new Part { Control = c, At = new Rectangle(at, size), Shows = bar, Kind = 1 });
				}
			}
			if (inside.Height < size.Height)
			{
				Rectangle bar = Rectangle.Intersect(clip, new Rectangle(at.X, at.Y + inside.Height, inside.Width, size.Height - inside.Height));
				if (bar.Width > 0 && bar.Height > 0)
				{
					parting.Add(new Part { Control = c, At = new Rectangle(at, size), Shows = bar, Kind = 2 });
				}
			}
			clip.Intersect(new Rectangle(at, inside));
		}
		// How many children show comes before them, so that the numbers can be read in one way only.
		int count = looking.Count, shown = 0;
		Note(0, c);
		Control.ControlCollection inner = c.Controls;
		// The first is on top.
		for (int i = inner.Count - 1; i >= 0; i--)
		{
			Control child = inner[i];
			Rectangle where;
			bool shows, placed = true;
			if (foreseen != null)
			{
				shows = foreseen.Shows(child, depth + 1, out where, out placed);
			}
			else
			{
				shows = child.Visible;
				where = child.Bounds;
			}
			if (!shows || !child.IsHandleCreated)
			{
				continue;
			}
			if (moved && !placed)
			{
				Doubt(c);
				return;
			}
			shown++;
			Note(((long)where.Left << 32) | (uint)where.Top, child);
			Note(((long)where.Width << 32) | (uint)where.Height, child);
			Point place = new Point(at.X + where.Left, at.Y + where.Top);
			Rectangle part = Rectangle.Intersect(clip, new Rectangle(place, where.Size));
			if (part.Width > 0 && part.Height > 0)
			{
				Walk(child, depth + 1, place, where.Size, part, page, from, under, underAt, colour);
				if (unsure)
				{
					return;
				}
			}
			else
			{
				// Out of sight: whatever it looks like.
				Note(0, child);
			}
		}
		looking[count] = shown;
	}

	private static bool Copy(nint page, nint from, nint picture, Rectangle clip, Point at)
	{
		nint before = SelectObject(from, picture);
		bool copied = BitBlt(page, clip.X, clip.Y, clip.Width, clip.Height, from, clip.X - at.X, clip.Y - at.Y, SourceCopy);
		SelectObject(from, before);
		return copied;
	}

	// A panel that is one colour and nothing else, or that only shows what its parent draws under it. (A colour that is
	// half see-through, or a picture as background, is left to Windows.)
	private static bool Plain(Control c)
	{
		return (c.GetType() == typeof(Panel) || c.GetType() == typeof(FlowLayoutPanel) || c is MacroPage || c is IPlain) && c.BackColor.A is 0 or 255 && c.BackgroundImage == null;
	}

	private static int Rgb(Color c)
	{
		return c.R | (c.G << 8) | (c.B << 16);
	}

	// Draws on: one for each window thread, kept.
	[ThreadStatic]
	private static nint drawsOn;

	private static nint DrawsOn()
	{
		return (drawsOn != 0) ? drawsOn : (drawsOn = CreateCompatibleDC(0));
	}

	// The window put together on a picture. False: not all of it could be.
	private static bool Compose(Control root, Ahead plan, nint picture, int w, int h)
	{
		nint on = DrawsOn();
		nint before = SelectObject(on, picture);
		try
		{
			return See(root, plan, w, h, draw: true, on);
		}
		finally
		{
			SelectObject(on, before);
		}
	}

	private static bool Compose(Control root, Ahead plan, Frame frame)
	{
		bool known = Compose(root, plan, frame.Picture, frame.Width, frame.Height);
		frame.Look = known ? looking.ToArray() : null;
		frame.Parts = parting.ToArray();
		frame.Printed = false;
		frame.Tried = false;
		frame.Root = root;
		// The window has them now, and keeping them twice is most of the memory.
		DropBig(root);
		return known;
	}

	private static Frame NewFrame(int w, int h)
	{
		nint picture = NewPicture(w, h);
		return (picture == 0) ? null : new Frame { Picture = picture, Width = w, Height = h };
	}

	// A big picture that is asked for on its own is drawn again.
	private static void DropBig(Control c)
	{
		if (all.TryGetValue(c, out Retained r))
		{
			r.Release();
		}
		Control.ControlCollection inner = c.Controls;
		for (int i = 0; i < inner.Count; i++)
		{
			DropBig(inner[i]);
		}
	}

	// The picture shows what See found but for controls with numbered looks, which were in another look when it was
	// made: fills mending with those. False: something else differs too.
	private static bool OnlyLooksDiffer(Frame frame)
	{
		(mending ??= new List<int>()).Clear();
		if (frame.Look == null || frame.Look.Length != looking.Count || !frame.SameParts(parting))
		{
			return false;
		}
		int next = 0;
		for (int i = 0; i < frame.Look.Length; i++)
		{
			if (frame.Look[i] == looking[i])
			{
				continue;
			}
			while (next < slots.Count && slots[next].At < i)
			{
				next++;
			}
			if (next == slots.Count || slots[next].At != i)
			{
				return false;
			}
			mending.Add(next);
		}
		return true;
	}

	// Makes the picture what See found, where only looks differ: the pictures of those controls in the look they are
	// going to have are copied over the old ones. All of them or none. False: the picture is not what See found.
	private static bool Mend(Frame frame, bool draw)
	{
		if (!OnlyLooksDiffer(frame))
		{
			return false;
		}
		if (mending.Count == 0)
		{
			return true;
		}
		foreach (int at in mending)
		{
			Slot s = slots[at];
			if (s.Kept.Bits(s.Look, s.W, s.H, draw) == 0)
			{
				return false;
			}
		}
		nint on = DrawsOn();
		nint before = SelectObject(on, frame.Picture);
		foreach (int at in mending)
		{
			Slot s = slots[at];
			Copy(on, Memory(0), s.Kept.Bits(s.Look, s.W, s.H, draw: false), s.Shows, s.Place);
			frame.Look[s.At] = looking[s.At];
		}
		SelectObject(on, before);
		return true;
	}

	// ---- The picture first ---------------------------------------------------------------------------------

	// When the page change being made began, and when its picture was on the window (0: it had none ahead).
	[ThreadStatic]
	private static long began;

	[ThreadStatic]
	private static long shownAt;

	// The picture of the page a change will show, if it could go on the window now: there is one, its page was looked at
	// since anything changed, and it shows exactly what the window will show after the change.
	private static Frame Ready(Ahead plan)
	{
		Control root = plan.Root;
		if (root == null || plan.Shown == null || !pages.TryGetValue(plan.Shown, out Frame frame) || frame.Look == null || frame.Checked != changes)
		{
#if UISTRESS
			Why = (root == null || plan.Shown == null) ? "no plan" : !pages.TryGetValue(plan.Shown, out frame) ? "no picture of the page" : (frame.Look == null) ? "its picture was not finished"
				: "something was touched since the page was looked at";
#endif
			return null;
		}
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		if (!frame.Fits(w, h) || (frame.Parts.Length > 0 && !frame.Printed))
		{
#if UISTRESS
			Why = !frame.Fits(w, h) ? "its picture is for another size" : "something Windows draws on it is not known to be right in the picture" + (frame.Tried ? ":" + frame.NotRight : " (not looked at yet)");
#endif
			return null;
		}
		if (!See(root, plan, w, h, draw: false, 0))
		{
#if UISTRESS
			Why = "something would have to be drawn first: " + Named(doubted) + ": " + doubt;
#endif
			return null;
		}
		if (!Mend(frame, draw: false))
		{
#if UISTRESS
			Why = (frame.Look.Length != looking.Count) ? "other controls show" : !frame.SameParts(parting) ? "what Windows draws is somewhere else" : OnlyLooksDiffer(frame) ? "a look of the tabs has no picture" : "looks different: " + Differs(frame.Look);
#endif
			return null;
		}
		return frame;
	}

	// A page change begins: from here its time is taken (the click itself is a moment earlier).
	public static void Begins()
	{
		began = Stopwatch.GetTimestamp();
	}

	// The first thing in a page change. Puts the picture of the page that is going to show on the window, all of the window
	// in one copy, if that picture is known to be what the change will end with. The change is then made as always, and
	// ShowAll ends it. Without a plan the change only begins. True: the picture is on the window.
	public static bool Early(Ahead plan)
	{
		if (began == 0)
		{
			began = Stopwatch.GetTimestamp();
		}
		shownAt = 0;
#if UISTRESS
		if (NoFirst)
		{
			Why = "the test asked for none";
			Tally();
			return false;
		}
#endif
		if (!On || plan == null || early != null)
		{
#if UISTRESS
			Why = !On ? "fast pages are off" : (plan == null) ? "the window said no: " + Why : "a picture is on the window already";
			Tally();
#endif
			return false;
		}
		Frame frame = Ready(plan);
		if (frame == null)
		{
#if UISTRESS
			Tally();
#endif
			return false;
		}
		Control root = plan.Root;
		nint screen = GetDCEx(root.Handle, 0, FromCache);
		if (screen == 0)
		{
			return false;
		}
		nint memory = Memory(screen);
		nint before = SelectObject(memory, frame.Picture);
		BitBlt(screen, 0, 0, frame.Width, frame.Height, memory, 0, 0, SourceCopy);
		SelectObject(memory, before);
		ReleaseDC(root.Handle, screen);
		GdiFlush();
		shownAt = Stopwatch.GetTimestamp();
		early = frame;
		frame.Used = ++uses;
#if UISTRESS
		Earlies++;
		Came("picture first");
		earlyBits = Judging ? Pixels(frame.Picture, frame.Width, frame.Height) : null;
		earlyLook = (long[])frame.Look.Clone();
		earlyParts = frame.Parts;
		earlyOf = plan.Shown;
#endif
		return true;
	}

	// A page change did not get as far as ShowAll.
	public static void Settle(Control root)
	{
		began = 0;
		if (early != null)
		{
			early = null;
			if (root.IsHandleCreated)
			{
				Native.DrawAgain(root.Handle);
			}
		}
	}

	// The last thing in a page change. Puts all of the window on the screen in one copy, instead of having Windows ask a
	// hundred controls in turn; what Windows itself draws (text boxes, lists, tables, scroll bars) is left to it. Drawing
	// of held, the part of the window the change was made in, was paused.
	public static void ShowAll(Control root, Control held, Control shown)
	{
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		if (!On || w <= 0 || h <= 0)
		{
			DrawPlain(root, held);
			return;
		}
		pages.TryGetValue(shown, out Frame frame);
		bool known = See(root, null, w, h, draw: true, 0);
		bool fits = frame != null && frame.Fits(w, h);
		bool same = known && fits && frame.Same(looking, parting);
		// Only the tabs or the title in another look: those are copied in.
		bool mended = !same && known && fits && Mend(frame, draw: true);
		if (!same && !mended)
		{
			if (!fits)
			{
				frame?.Forget();
				pages.Remove(shown);
				frame = NewFrame(w, h);
			}
			if (frame == null || !Compose(root, null, frame))
			{
				// No memory for it, or something that cannot be drawn: the controls draw themselves.
				frame?.Forget();
				pages.Remove(shown);
				DrawPlain(root, held);
				return;
			}
		}
		if (early != null)
		{
			if (!same || early != frame)
			{
				// The picture shown ahead was not what the change ended with: a change nobody told of. The right one follows now.
				corrected++;
#if UISTRESS
				Corrected(shown, frame);
#endif
			}
#if UISTRESS
			else
			{
				// The judge's own time is not the page change's.
				long judged = Stopwatch.GetTimestamp();
				JudgeBetween(root, w, h);
				judged = Stopwatch.GetTimestamp() - judged;
				began += judged;
				shownAt += (shownAt != 0) ? judged : 0;
			}
#endif
			early = null;
		}
		Native.ResumeDrawing(held.Handle, draw: false);
		nint screen = GetDCEx(root.Handle, 0, FromCache);
		if (screen == 0)
		{
			Native.DrawAgain(root.Handle);
			Timed();
			return;
		}
		foreach (Part p in frame.Parts)
		{
			ExcludeClipRect(screen, p.Shows.Left, p.Shows.Top, p.Shows.Right, p.Shows.Bottom);
		}
		nint memory = Memory(screen);
		nint before = SelectObject(memory, frame.Picture);
		BitBlt(screen, 0, 0, w, h, memory, 0, 0, SourceCopy);
		SelectObject(memory, before);
		ReleaseDC(root.Handle, screen);
		Native.Drawn(root.Handle);
		foreach (Part p in frame.Parts)
		{
			if (p.Kind == 0)
			{
				Native.DrawAgain(p.Control.Handle);
			}
			else
			{
				Native.DrawBorder(p.Control.Handle);
			}
		}
		if (!frame.Printed || !(same || mended) || frame.Checked != changes)
		{
			// What Windows draws may be loaded with something else now, and can be looked at now that the page shows.
			// (Not when the page comes back as its picture has it and nothing was touched since that was looked at: it
			// is still what was seen on the window then.)
			frame.Printed = false;
			frame.Tried = false;
		}
		frame.Checked = changes;
		Keep(shown, frame);
		Timed();
#if UISTRESS
		JudgeEarly(root, shown, frame, w, h, same);
#endif
	}

	// Without pictures: everything draws itself.
	private static void DrawPlain(Control root, Control held)
	{
		bool ahead = early != null;
		early = null;
#if UISTRESS
		earlyBits = null;
#endif
		Native.ResumeDrawing(held.Handle);
		if (ahead)
		{
			Native.DrawAgain(root.Handle);
		}
		Timed();
	}

	private static void Keep(Control shown, Frame frame)
	{
		frame.Used = ++uses;
		pages[shown] = frame;
		// The ones not looked at for the longest time go first.
		while (pages.Count > 1 && Held() > MostPixels)
		{
			(Control oldest, Frame kept) = pages.MinBy((KeyValuePair<Control, Frame> p) => p.Value.Used);
			kept.Forget();
			pages.Remove(oldest);
		}
	}

	// How much all the pictures of pages hold.
	private static long Held()
	{
		long sum = 0;
		foreach (Frame f in pages.Values)
		{
			sum += (long)f.Width * f.Height;
		}
		return sum;
	}

	// What arriving at this page will show is not known any more: its picture does not go first until the page has
	// been filled and looked at again (Prepare).
	public static void Unsure(Control shown)
	{
		if (shown != null && pages.TryGetValue(shown, out Frame frame))
		{
			frame.Checked = -1;
		}
	}

	// The window closed.
	public static void ForgetPages()
	{
		foreach (Frame frame in pages.Values)
		{
			frame.Forget();
		}
		pages.Clear();
		early = null;
		began = 0;
		DropTaken();
		looking?.Clear();
		parting?.Clear();
		slots?.Clear();
		if (drawsOn != 0)
		{
			DeleteDC(drawsOn);
			drawsOn = 0;
		}
#if UISTRESS
		earlyBits = null;
		earlyOf = null;
		// The test's notes name controls: they must not keep a closed window in memory.
		earlyLook = null;
		earlyParts = null;
		showedHow.Clear();
		who.Clear();
		doubted = null;
#endif
	}

	// ---- Pictures made and checked while nobody is at the mouse or the keyboard ------------------------------

	// Nothing is left to do ahead for the page of this plan: its picture is what going to it would show, as far as that
	// can be known.
	public static bool Prepared(Ahead plan)
	{
		Control root = plan.Root;
		if (!On || root == null || plan.Shown == null)
		{
			return true;
		}
		if (!pages.TryGetValue(plan.Shown, out Frame frame) || frame.Look == null || frame.Checked != changes)
		{
			return false;
		}
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		if (!frame.Fits(w, h) || (frame.Parts.Length > 0 && !frame.Printed && !frame.Tried))
		{
			return false;
		}
		return See(root, plan, w, h, draw: false, 0) && Mend(frame, draw: false);
	}

	// The picture of the page that shows is what the window shows now, and nothing has to be done for it.
	public static bool UpToDate(Control root, Control shown)
	{
		if (!On || shown == null)
		{
			return true;
		}
		if (!pages.TryGetValue(shown, out Frame frame) || frame.Look == null || frame.Checked != changes || (frame.Parts.Length > 0 && !frame.Printed && !frame.Tried))
		{
			return false;
		}
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		return frame.Fits(w, h) && See(root, null, w, h, draw: false, 0) && frame.Same(looking, parting);
	}

	// The picture of a page with everything around it, made ahead or looked at again. With a plan: of a page that does
	// not show, as going to it would leave the window; without: of the page that shows. False: nothing could be done for
	// it now (no memory left for another page, or its controls are not yet as the plan needs them).
	public static bool Prepare(Control root, Control shown, Ahead plan)
	{
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		if (!On || early != null || shown == null || w <= 0 || h <= 0 || !root.IsHandleCreated)
		{
			return false;
		}
		pages.TryGetValue(shown, out Frame frame);
		bool fits = frame != null && frame.Fits(w, h);
		// Never at the cost of a page that was shown: when the memory for pages is used up, none is made ahead.
		if (!fits && Held() - (frame == null ? 0 : (long)frame.Width * frame.Height) + (long)w * h > MostPixels)
		{
			return false;
		}
		if (!See(root, plan, w, h, draw: true, 0))
		{
			return false;
		}
		if (!fits || !(frame.Same(looking, parting) || Mend(frame, draw: true)))
		{
			if (!fits)
			{
				// One for another size of the window is of no use any more.
				frame?.Forget();
				pages.Remove(shown);
				frame = NewFrame(w, h);
				if (frame == null)
				{
					return false;
				}
				frame.Used = ++uses;
				pages[shown] = frame;
			}
			if (!Compose(root, plan, frame))
			{
				frame.Forget();
				pages.Remove(shown);
				return false;
			}
		}
		if (frame.Parts.Length > 0)
		{
			frame.Printed = Natives(root, frame, shows: plan == null);
			frame.Tried = true;
		}
		frame.Checked = changes;
		return true;
	}

	// The page that shows had something on it that kept what Windows draws from being looked at (the mouse over it):
	// it is looked at again.
	public static void Retry(Control shown)
	{
		if (shown != null && pages.TryGetValue(shown, out Frame frame) && !frame.Printed)
		{
			frame.Tried = false;
		}
	}

	// ---- What Windows draws itself, printed into the picture ----------------------------------------------

	private const int WmPrint = 0x0317;

	// PRF_NONCLIENT; PRF_CLIENT | PRF_ERASEBKGND.
	private const int PrintBorder = 0x0002, PrintInside = 0x0004 | 0x0008;

	// Each part is printed on a picture of its own, from that picture's corner, and copied into the page's picture from
	// there: the way Control.DrawToBitmap does it. (Printed straight into its place, with the origin moved there, a list
	// under Wine cuts its rows off at the right by as much as it was moved.) False: there was no memory for it.
	private static bool Print(Frame frame)
	{
		int w = 0, h = 0;
		foreach (Part p in frame.Parts)
		{
			w = Math.Max(w, p.At.Width);
			h = Math.Max(h, p.At.Height);
		}
		nint apart = (w > 0 && h > 0) ? NewPicture(w, h) : 0;
		if (apart == 0)
		{
			return false;
		}
		nint dc = CreateCompatibleDC(0);
		nint was = SelectObject(dc, apart);
		nint on = DrawsOn();
		nint before = SelectObject(on, frame.Picture);
		foreach (Part p in frame.Parts)
		{
			if (p.Control.IsDisposed || !p.Control.IsHandleCreated)
			{
				continue;
			}
			// On one colour, so that the same control prints the same picture whatever was there (a print need not fill
			// all of its place, and is told apart from an earlier one by its pixels).
			RECT area = new RECT { Left = 0, Top = 0, Right = p.At.Width, Bottom = p.At.Height };
			SetDCBrushColor(dc, Rgb(p.Control.BackColor));
			FillRect(dc, ref area, GetStockObject(DcBrush));
			int saved = SaveDC(dc);
			IntersectClipRect(dc, 0, 0, p.At.Width, p.At.Height);
			Print(dc, p.Control, Point.Empty, p.Kind == 0);
			RestoreDC(dc, saved);
			BitBlt(on, p.Shows.X, p.Shows.Y, p.Shows.Width, p.Shows.Height, dc, p.Shows.X - p.At.X, p.Shows.Y - p.At.Y, SourceCopy);
		}
		SelectObject(on, before);
		SelectObject(dc, was);
		DeleteDC(dc);
		Free(apart);
		return true;
	}

	// The way WinForms prints a control (Control.PrintToMetaFileRecursive): its border from the window's corner, its
	// inside from the corner of the inside, and then what is in it, the last first. Printing works for a window that does
	// not show.
	private static void Print(nint dc, Control c, Point at, bool inside)
	{
		SetViewportOrgEx(dc, at.X, at.Y, 0);
		SendMessage(c.Handle, WmPrint, dc, PrintBorder);
		if (!inside)
		{
			return;
		}
		Point corner = c.PointToScreen(Point.Empty);
		GetWindowRect(c.Handle, out RECT window);
		at.Offset(corner.X - window.Left, corner.Y - window.Top);
		SetViewportOrgEx(dc, at.X, at.Y, 0);
		SendMessage(c.Handle, WmPrint, dc, PrintInside);
		Size size = c.ClientSize;
		Control.ControlCollection inner = c.Controls;
		for (int i = inner.Count - 1; i >= 0; i--)
		{
			Control child = inner[i];
			if (!OwnShows(child))
			{
				continue;
			}
			int saved = SaveDC(dc);
			SetViewportOrgEx(dc, at.X, at.Y, 0);
			IntersectClipRect(dc, 0, 0, size.Width, size.Height);
			IntersectClipRect(dc, child.Left, child.Top, child.Right, child.Bottom);
			Print(dc, child, new Point(at.X + child.Left, at.Y + child.Top), inside: true);
			RestoreDC(dc, saved);
		}
	}

	// ---- What Windows draws itself: known to be right, or not shown ahead -----------------------------------
	//
	// A text box, a list, a table or a scroll bar gets into the picture of its page in one of two ways, and a page that
	// has one which neither way vouches for gets no picture ahead:
	//
	// 1. Printed (WM_PRINT), which also works while the page does not show. Whether printing shows a control as the
	//    screen does is never taken on trust: while its page shows and the window is settled, the print is held against
	//    the window. Only a control whose print was seen to be right is shown from a print, and one that was wrong twice
	//    never is.
	// 2. Taken from the window while the page showed and the window was settled, for a part whose print is not to be
	//    trusted. Those pixels stand for as long as printing the part gives the same print as when they were taken (a
	//    print that is not like the screen still changes when what the control shows changes), at the same size, scroll
	//    position and Windows settings. Anything else drops them.
	//
	// Settled: in front, not minimised, not being moved or sized, no mouse button down, no menu, list or dialog of ours
	// open, nothing waiting to be painted. A part with the mouse over it or the keyboard in it is left out: the screen
	// then shows a hover or a caret that the page does not have when it is come back to.

	private sealed class Trust
	{
		public readonly int[] Right = new int[3], Wrong = new int[3];
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Trust> trusts = new();

	private sealed class Taken
	{
		public nint Picture;

		public int W, H;

		// The number of the part's print when its pixels were taken, and the count of Windows' settings changes.
		public long Number;

		public int Settings;
	}

	// By control, then by kind of part.
	[ThreadStatic]
	private static Dictionary<Control, Taken[]> takenOfThread;

	[ThreadStatic]
	private static int[] printBits;

	[ThreadStatic]
	private static int[] windowBits;

	// The window is being moved or sized by its border (WM_ENTERSIZEMOVE to WM_EXITSIZEMOVE).
	[ThreadStatic]
	private static bool moving;

	private static bool Trusted(Part p)
	{
#if UISTRESS
		if (TrustAll)
		{
			return true;
		}
#endif
		return trusts.TryGetValue(p.Control, out Trust t) && t.Wrong[p.Kind] < 2 && t.Right[p.Kind] > 2 * t.Wrong[p.Kind];
	}

	private static void Drop(Control c, int kind)
	{
		if (takenOfThread != null && takenOfThread.TryGetValue(c, out Taken[] of) && of[kind] != null)
		{
			Free(of[kind].Picture);
			of[kind] = null;
		}
	}

	private static void DropTaken()
	{
		if (takenOfThread != null)
		{
			foreach (Taken[] of in takenOfThread.Values)
			{
				foreach (Taken t in of)
				{
					if (t != null)
					{
						Free(t.Picture);
					}
				}
			}
			takenOfThread = null;
		}
		printBits = null;
		windowBits = null;
		moving = false;
	}

	// Gets what Windows draws on a page into its picture. shows: the page is the one on the screen, so the window can
	// be looked at. False: a part is in the picture in a way nothing vouches for.
	private static bool Natives(Control root, Frame frame, bool shows)
	{
		if (!Print(frame))
		{
			return false;
		}
#if UISTRESS
		if (TrustAll)
		{
			return true;
		}
#endif
		bool settled = shows && Settled(root);
		Point mouse = shows ? root.PointToClient(Cursor.Position) : Point.Empty;
		bool right = true;
#if UISTRESS
		frame.NotRight = "";
#endif
		nint on = DrawsOn();
		nint before = SelectObject(on, frame.Picture);
		foreach (Part p in frame.Parts)
		{
			if (p.Control.IsDisposed || !p.Control.IsHandleCreated)
			{
				right = false;
				continue;
			}
			int count = Grab(on, p.Shows, ref printBits);
			long number = NumberOf(printBits, count, p);
			Taken t = null;
			if (takenOfThread != null && takenOfThread.TryGetValue(p.Control, out Taken[] of))
			{
				t = of[p.Kind];
			}
#if UISTRESS
			string part = $"{p.Control.GetType().Name}{(p.Kind == 0 ? "" : "'s scroll bar")}";
			bool other = t != null;
#endif
			if (t != null && (t.Number != number || t.W != p.Shows.Width || t.H != p.Shows.Height || t.Settings != windows))
			{
				// It shows something else now.
				Drop(p.Control, p.Kind);
				t = null;
			}
			// A hover or a caret is not what the page has when it is come back to. (The scroll bar of a panel shows
			// nothing of the keyboard: only what is in the panel does, and that is not this part.)
			bool keys = p.Kind == 0 && p.Control.ContainsFocus;
			bool held = shows && (p.Shows.Contains(mouse) || keys);
			if (held)
			{
				right = false;
#if UISTRESS
				frame.NotRight += $" [{part}: {(keys ? "the keyboard is in it" : "the mouse is over it")}]";
				Showed(p, keys ? "the keyboard was in it" : "the mouse was over it");
#endif
				continue;
			}
			if (settled && OnScreen(root, p.Shows))
			{
				nint screen = GetDCEx(root.Handle, 0, FromWindow);
				if (screen != 0)
				{
					Grab(screen, p.Shows, ref windowBits);
					bool same = true;
					for (int i = 0; i < count && same; i++)
					{
						same = ((windowBits[i] ^ printBits[i]) & 0xFFFFFF) == 0;
					}
					Trust trust = trusts.GetOrCreateValue(p.Control);
					if (trust.Right[p.Kind] + trust.Wrong[p.Kind] < 8 && trust.Wrong[p.Kind] < 2)
					{
						if (same)
						{
							trust.Right[p.Kind]++;
						}
						else
						{
							trust.Wrong[p.Kind]++;
						}
#if UISTRESS
						Checks++;
						string name = $"{p.Control.GetType().Name}{(p.Kind == 0 ? "" : "'s scroll bar")} in {p.Control.Parent?.GetType().Name}";
						SortedDictionary<string, int> tally = same ? PrintsRight : PrintsWrong;
						tally[name] = tally.TryGetValue(name, out int times) ? times + 1 : 1;
						if (!same)
						{
							ChecksWrong++;
							if (trust.Wrong[p.Kind] == 2 && !Untrusted.Contains(name))
							{
								Untrusted.Add(name);
							}
							if (times == 0)
							{
								SavePrint(name, p.Shows.Width, p.Shows.Height);
							}
						}
#endif
					}
					if (!same)
					{
						// The window is what is right.
						BitBlt(on, p.Shows.X, p.Shows.Y, p.Shows.Width, p.Shows.Height, screen, p.Shows.X, p.Shows.Y, SourceCopy);
					}
					if (Trusted(p))
					{
						Drop(p.Control, p.Kind);
					}
					else
					{
						if (t == null)
						{
							nint picture = NewPicture(p.Shows.Width, p.Shows.Height);
							if (picture != 0)
							{
								t = new Taken { Picture = picture, W = p.Shows.Width, H = p.Shows.Height };
								takenOfThread ??= new Dictionary<Control, Taken[]>();
								if (!takenOfThread.TryGetValue(p.Control, out of))
								{
									takenOfThread[p.Control] = of = new Taken[3];
								}
								of[p.Kind] = t;
#if UISTRESS
								Takes++;
#endif
							}
						}
						if (t != null)
						{
							t.Number = number;
							t.Settings = windows;
							nint memory = Memory(screen);
							nint was = SelectObject(memory, t.Picture);
							BitBlt(memory, 0, 0, t.W, t.H, screen, p.Shows.X, p.Shows.Y, SourceCopy);
							SelectObject(memory, was);
						}
					}
					ReleaseDC(root.Handle, screen);
#if UISTRESS
					Showed(p, "it was looked at");
#endif
					continue;
				}
			}
#if UISTRESS
			if (shows)
			{
				Showed(p, !settled ? "the window was not settled (" + Unsettled + ")" : "it was off the screen");
			}
#endif
			if (Trusted(p))
			{
				continue;
			}
			if (t == null)
			{
				right = false;
#if UISTRESS
				frame.NotRight += $" [{part}: {(!shows ? "its page does not show; when it last did, " + (showedHow.TryGetValue((p.Control, p.Kind), out string how) ? how : "it was never looked at") : !settled ? "the window is not settled (" + Unsettled + ")" : "it is off the screen")}, {(other ? "what was taken from the window shows something else" : "nothing was taken from the window")}]";
#endif
				continue;
			}
			nint from = Memory(0);
			nint old = SelectObject(from, t.Picture);
			BitBlt(on, p.Shows.X, p.Shows.Y, t.W, t.H, from, 0, 0, SourceCopy);
			SelectObject(from, old);
#if UISTRESS
			TakenUsed++;
#endif
		}
		SelectObject(on, before);
		return right;
	}

	// The number of a part's print: of its pixels, its size, and how far it is scrolled.
	private static long NumberOf(int[] bits, int count, Part p)
	{
		const ulong Odd = 0x9E3779B97F4A7C15UL;
		ulong sum = Odd ^ (((ulong)(uint)p.Shows.Width << 32) | (uint)p.Shows.Height);
		for (int i = 0; i < count; i++)
		{
			sum = (sum ^ (uint)(bits[i] & 0xFFFFFF)) * Odd;
			sum ^= sum >> 32;
		}
		// SB_HORZ, SB_VERT; SIF_ALL.
		for (int bar = 0; bar < 2; bar++)
		{
			SCROLLINFO info = new SCROLLINFO { Size = 28, Mask = 0x17 };
			if (GetScrollInfo(p.Control.Handle, bar, ref info))
			{
				sum = (sum ^ (((ulong)(uint)info.Pos << 32) | (uint)info.Max)) * Odd;
				sum = (sum ^ (uint)info.Page) * Odd;
				sum ^= sum >> 32;
			}
		}
		return (long)sum;
	}

	// The window is whole and still: what it shows can be taken for what the page looks like.
	private static bool Settled(Control root)
	{
		if (moving || root is not Form form || !form.Visible || form.WindowState == FormWindowState.Minimized || Native.GetForegroundWindow() != root.Handle
			|| Control.MouseButtons != MouseButtons.None)
		{
#if UISTRESS
			Unsettled = moving ? "being moved" : Control.MouseButtons != MouseButtons.None ? "a mouse button is down" : Native.GetForegroundWindow() != root.Handle ? "not in front" : "not showing";
#endif
			return false;
		}
		// QS_PAINT: something of ours still waits to be painted.
		if ((GetQueueStatus(0x0020) >> 16) != 0)
		{
#if UISTRESS
			Unsettled = "something waits to be painted";
#endif
			return false;
		}
#if UISTRESS
		Unsettled = "another window of ours shows";
#endif
		// A menu, an open list, a tool tip or a dialog is another window of this thread that shows.
		others = 0;
		main = root.Handle;
		EnumThreadWindows(GetCurrentThreadId(), counter ??= Count, 0);
		return others == 0;
	}

	[ThreadStatic]
	private static int others;

	[ThreadStatic]
	private static nint main;

	[ThreadStatic]
	private static EnumThreadProc counter;

	private delegate bool EnumThreadProc(nint window, nint more);

	private static bool Count(nint window, nint more)
	{
		if (window != main && IsWindowVisible(window))
		{
			others++;
		}
		return true;
	}

	// All of the piece is on a screen: what is off it is not drawn.
	private static bool OnScreen(Control root, Rectangle part)
	{
		return SystemInformation.VirtualScreen.Contains(root.RectangleToScreen(part));
	}

	// DCX_CACHE alone: with everything in the window.
	private const int FromWindow = 0x0002;

	// The pixels of a piece of what a drawing context holds, top row first. The count of them.
	private static int Grab(nint from, Rectangle part, ref int[] into)
	{
		int count = part.Width * part.Height;
		if (into == null || into.Length < count)
		{
			into = new int[count];
		}
		nint bitmap = NewPicture(part.Width, part.Height);
		if (bitmap == 0)
		{
			Array.Clear(into, 0, count);
			return count;
		}
		nint memory = CreateCompatibleDC(0);
		nint before = SelectObject(memory, bitmap);
		BitBlt(memory, 0, 0, part.Width, part.Height, from, part.X, part.Y, SourceCopy);
		SelectObject(memory, before);
		BITMAPINFO info = new BITMAPINFO { Size = 40, Width = part.Width, Height = -part.Height, Planes = 1, BitCount = 32 };
		GetDIBits(memory, bitmap, 0, part.Height, into, ref info, 0);
		DeleteDC(memory);
		Free(bitmap);
		return count;
	}

	private struct SCROLLINFO
	{
		public int Size, Mask, Min, Max, Page, Pos, TrackPos;
	}

	[DllImport("user32")]
	private static extern bool GetScrollInfo(nint window, int bar, ref SCROLLINFO info);

	[DllImport("user32")]
	private static extern uint GetQueueStatus(uint flags);

	[DllImport("user32")]
	private static extern bool EnumThreadWindows(uint thread, EnumThreadProc each, nint more);

	[DllImport("user32")]
	private static extern bool IsWindowVisible(nint window);

	[DllImport("kernel32")]
	private static extern uint GetCurrentThreadId();

	// ---- How long page changes take ------------------------------------------------------------------------

	// Of the last page changes, in milliseconds: until the picture was on the window, and until everything was ready.
	[ThreadStatic]
	private static float[] toPicture;

	[ThreadStatic]
	private static float[] toReady;

	[ThreadStatic]
	private static int timed;

	[ThreadStatic]
	private static int first;

	[ThreadStatic]
	private static int corrected;

	private const int Remembered = 256;

	// A page change is done.
	private static void Timed()
	{
		if (began == 0)
		{
			return;
		}
		long now = Stopwatch.GetTimestamp();
		toPicture ??= new float[Remembered];
		toReady ??= new float[Remembered];
		int at = timed++ % Remembered;
		toReady[at] = (float)((now - began) * 1000.0 / Stopwatch.Frequency);
		toPicture[at] = (float)(((shownAt != 0 ? shownAt : now) - began) * 1000.0 / Stopwatch.Frequency);
		if (shownAt != 0)
		{
			first++;
		}
#if UISTRESS
		PageChanges++;
		LastPicture = (shownAt != 0) ? toPicture[at] : 0;
		LastReady = toReady[at];
		LastShownAt = shownAt;
#endif
		began = 0;
	}

	// One line about the page changes since this was last asked, or null if there were none.
	public static string Times()
	{
		int n = Math.Min(timed, Remembered);
		if (n == 0 || toPicture == null)
		{
			return null;
		}
		float[] picture = new float[n], ready = new float[n];
		Array.Copy(toPicture, picture, n);
		Array.Copy(toReady, ready, n);
		Array.Sort(picture);
		Array.Sort(ready);
		string line = FormattableString.Invariant($"{timed} page change{(timed == 1 ? "" : "s")}, {first} with the picture first: to the picture median {picture[n / 2]:0.0} ms (worst {picture[n - 1]:0.0}), fully ready median {ready[n / 2]:0.0} ms (worst {ready[n - 1]:0.0}), {corrected} corrected");
		timed = 0;
		first = 0;
		corrected = 0;
		toPicture = null;
		toReady = null;
		return line;
	}

#if UISTRESS
	// ---- The stress test's judge of whole pictures ---------------------------------------------------------

	// Pictures put on the window ahead so far, and how many of those were held against the page as it then showed.
	public static long Earlies;

	public static long JudgedEarly;

	public static int Corrections;

	public static long PageChanges;

	// Prints held against the screen (Check), how many differed, and what lost its trust for it.
	public static int Checks;

	public static int ChecksWrong;

	// Parts whose pixels were taken from the window, and how often such pixels went into a picture later.
	public static int Takes;

	public static int TakenUsed;

	public static readonly List<string> Untrusted = new List<string>();

	// For measuring under Wine, which prints no scroll bars at all: a print is used whatever Check said.
	public static bool TrustAll;

	// For the bench: everything as always, but no picture goes on the window first.
	public static bool NoFirst;

	// Of the page change last made: how long until its picture was on the window, in ms, and when that was (a Stopwatch
	// time); 0 if it had none ahead.
	public static double LastPicture;

	public static double LastReady;

	public static long LastShownAt;

	// Why the page change last made had no picture first.
	public static string Why = "";

	// What Windows draws, by control: how often its print was the same as the window, and how often not.
	public static readonly SortedDictionary<string, int> PrintsRight = new SortedDictionary<string, int>(), PrintsWrong = new SortedDictionary<string, int>();

	// The first print of a control that differed, next to what the window showed.
	private static void SavePrint(string name, int w, int h)
	{
		string at = Environment.GetEnvironmentVariable("STALE_DIR");
		if (string.IsNullOrEmpty(at) || !System.IO.Directory.Exists(at))
		{
			return;
		}
		try
		{
			string file = System.IO.Path.Combine(at, "print-" + System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z]+", "-"));
			Write(printBits.AsSpan(0, w * h).ToArray(), w, h, file + "-printed.png");
			Write(windowBits.AsSpan(0, w * h).ToArray(), w, h, file + "-window.png");
		}
		catch (Exception)
		{
		}
	}

	private static string Unsettled = "";

	// How it went the last time a part was looked at while its page showed.
	private static readonly Dictionary<(Control, int), string> showedHow = new Dictionary<(Control, int), string>();

	private static void Showed(Part p, string how)
	{
		showedHow[(p.Control, p.Kind)] = how;
	}

	// How often each reason came up.
	public static readonly SortedDictionary<string, int> Whys = new SortedDictionary<string, int>();

	// What the test says the page change comes from ("click after a rest", say): counted apart.
	public static string From = "";

	public static readonly SortedDictionary<string, int> Froms = new SortedDictionary<string, int>();

	private static void Tally()
	{
		string why = Why;
		int colon = why.IndexOf(": ", why.StartsWith("the window said no: ") ? 20 : 0);
		why = (colon > 0) ? why.Substring(0, colon) : why;
		Whys[why] = Whys.TryGetValue(why, out int n) ? n + 1 : 1;
		Came("no picture: " + why);
	}

	private static void Came(string how)
	{
		if (From.Length > 0)
		{
			string key = From + ": " + how;
			Froms[key] = Froms.TryGetValue(key, out int n) ? n + 1 : 1;
			From = "";
		}
	}

	private static int[] earlyBits;

	private static long[] earlyLook;

	private static Part[] earlyParts;

	// The control each number of the last look belongs to, and the one that could not be told without drawing.
	private static readonly List<Control> who = new List<Control>();

	private static Control doubted;

	private static string doubt = "";

	private static string Named(Control c)
	{
		if (c == null)
		{
			return "nothing";
		}
		string text = c.Text ?? "";
		return $"{c.GetType().Name} \"{(text.Length > 24 ? text.Substring(0, 24) : text)}\" in {c.Parent?.GetType().Name}";
	}

	// The first control whose number in the last look is not the one a picture was made with.
	private static string Differs(long[] look)
	{
		if (look == null || look.Length != looking.Count)
		{
			return $"{look?.Length} numbers then, {looking.Count} now";
		}
		for (int i = 0; i < look.Length; i++)
		{
			if (look[i] != looking[i])
			{
				return Named(i < who.Count ? who[i] : null);
			}
		}
		return "no number";
	}

	private static Control earlyOf;

	private static readonly List<string> corrections = new List<string>();

	// What is left in memory: pictures, pictures of pages, and the thing they are drawn with.
	public static string Left()
	{
		return $"{Alive} pictures, {pages.Count} of them of pages ({Held() * 4 / 1000000} MB){(drawsOn != 0 ? ", the drawing context" : "")}";
	}

	private static void Corrected(Control shown, Frame frame)
	{
		Corrections++;
		int[] wrong = earlyBits;
		string differs = null, saved = "";
		if (wrong != null && wrong.Length == frame.Width * frame.Height)
		{
			int[] right = Pixels(frame.Picture, frame.Width, frame.Height);
			// What Windows draws is in the one and not in the other.
			foreach (Part p in (earlyParts ?? Array.Empty<Part>()).Concat(frame.Parts))
			{
				Rectangle part = Rectangle.Intersect(p.Shows, new Rectangle(0, 0, frame.Width, frame.Height));
				for (int y = part.Top; y < part.Bottom; y++)
				{
					Array.Clear(wrong, y * frame.Width + part.Left, part.Width);
					Array.Clear(right, y * frame.Width + part.Left, part.Width);
				}
			}
			differs = Different(wrong, right, frame.Width);
			saved = Save(wrong, right, frame.Width, frame.Height);
		}
		corrections.Add($"the picture shown ahead of {Name(shown)} was not what the page change ended with: {differs ?? (wrong == null ? "pixels not kept" : "the same pixels")}, first {Differs(earlyLook)}{saved}");
		earlyBits = null;
	}

	private static string Name(Control page)
	{
		return $"the page {page.GetType().Name} {page.Controls.Count}";
	}

	// Nothing but this window of ours is on the screen: what the screen holds is the window.
	private static bool Alone(Control root)
	{
		return root is Form form && form.Visible && form.WindowState != FormWindowState.Minimized && Application.OpenForms.Count == 1 && Native.GetForegroundWindow() == root.Handle;
	}

	// From the picture shown ahead to the one that ends the change, nothing else may get on the screen: no piece of the
	// old page, no control drawn where it was.
	private static void JudgeBetween(Control root, int w, int h)
	{
		int[] ahead = earlyBits;
		if (ahead == null || ahead.Length != w * h || !Alone(root))
		{
			return;
		}
		int[] seen = Seen(root.Handle, w, h);
		OffScreen(root, ahead, seen, w, h);
		string differs = Different(ahead, seen, w);
		if (differs != null)
		{
			corrections.Add($"between the picture shown ahead and the end of the page change the window showed something else: {differs}{Save(ahead, seen, w, h)}");
		}
	}

	// The part of a window that hangs over the edge of the screen cannot be read back: left out of both.
	private static void OffScreen(Control root, int[] a, int[] b, int w, int h)
	{
		Rectangle on = Rectangle.Intersect(root.RectangleToClient(SystemInformation.VirtualScreen), new Rectangle(0, 0, w, h));
		if (on.Width == w && on.Height == h)
		{
			return;
		}
		for (int y = 0; y < h; y++)
		{
			for (int x = 0; x < w; x++)
			{
				if (!on.Contains(x, y))
				{
					a[y * w + x] = b[y * w + x] = 0;
				}
			}
		}
	}

	// The picture that was shown ahead against the window once everything in it has drawn itself. This is the whole
	// claim: what went on the screen first is what the page change ended with, what Windows draws included.
	private static void JudgeEarly(Control root, Control shown, Frame frame, int w, int h, bool same)
	{
		int[] ahead = earlyBits;
		earlyBits = null;
		if (ahead == null || !same || earlyOf != shown || ahead.Length != w * h || !Alone(root))
		{
			return;
		}
		Form form = (Form)root;
		// RDW_UPDATENOW | RDW_ALLCHILDREN: what Windows draws itself, now.
		RedrawWindow(root.Handle, 0, 0, 0x0100 | 0x0080);
		int[] seen = Seen(root.Handle, w, h);
		OffScreen(root, ahead, seen, w, h);
		Caret(form, ahead, seen, w, h);
		Edges(form, form, ahead, seen, w, h);
		JudgedEarly++;
		if (Different(ahead, seen, w) == null)
		{
			return;
		}
		// What Windows draws apart from the rest.
		int[] a = (int[])ahead.Clone(), b = (int[])seen.Clone();
		List<string> own = new List<string>();
		foreach (Part p in frame.Parts)
		{
			bool differs = false;
			for (int y = p.Shows.Top; y < p.Shows.Bottom; y++)
			{
				for (int x = p.Shows.Left; x < p.Shows.Right; x++)
				{
					differs |= ((a[y * w + x] ^ b[y * w + x]) & 0xFFFFFF) != 0;
					a[y * w + x] = b[y * w + x] = 0;
				}
			}
			if (differs)
			{
				own.Add($"{p.Control.GetType().Name}{(p.Kind == 0 ? "" : "'s scroll bar")}");
			}
		}
		string rest = Different(a, b, w);
		if (rest != null)
		{
			corrections.Add($"the picture shown ahead of {Name(shown)} is not what the window shows after the change: {rest}{Save(ahead, seen, w, h)}");
		}
		else if (own.Count > 0)
		{
			corrections.Add($"the picture shown ahead of {Name(shown)}: printed differently from the screen: {string.Join(", ", own.Distinct())}{Save(ahead, seen, w, h)}");
		}
	}

	// Every picture of a page that shows and would be used again as it is, against the window put together afresh.
	private static void JudgeFrames(List<string> found)
	{
		foreach (KeyValuePair<Control, Frame> p in pages.ToList())
		{
			string s = Judge(p.Key, p.Value);
			if (s != null)
			{
				found.Add(s);
			}
		}
		found.AddRange(corrections);
		corrections.Clear();
	}

	private static string Judge(Control shown, Frame frame)
	{
		Control root = frame.Root;
		if (frame.Picture == 0 || frame.Look == null || root == null || root.IsDisposed || !root.IsHandleCreated || shown.IsDisposed || !shown.Visible || early != null)
		{
			return null;
		}
		int w = root.ClientSize.Width, h = root.ClientSize.Height;
		if (!frame.Fits(w, h) || !See(root, null, w, h, draw: true, 0) || !frame.Same(looking, parting))
		{
			return null;
		}
		nint bitmap = NewPicture(w, h);
		bool known = Compose(root, null, bitmap, w, h);
		int[] now = Pixels(bitmap, w, h), kept = Pixels(frame.Picture, w, h);
		Free(bitmap);
		DropBig(root);
		if (!known)
		{
			return null;
		}
		// What Windows draws itself is not judged here.
		foreach (Part p in frame.Parts)
		{
			Rectangle part = Rectangle.Intersect(p.Shows, new Rectangle(0, 0, w, h));
			for (int y = part.Top; y < part.Bottom; y++)
			{
				Array.Clear(now, y * w + part.Left, part.Width);
				Array.Clear(kept, y * w + part.Left, part.Width);
			}
		}
		JudgedPages++;
		string differs = Different(kept, now, w);
		if (differs == null)
		{
			return null;
		}
		frame.Look = null;
		return $"{Name(shown)}, {w}x{h}, {differs}{Save(kept, now, w, h)}";
	}
#endif

	[DllImport("gdi32")]
	private static extern bool GdiFlush();

	[DllImport("gdi32")]
	private static extern int SaveDC(nint dc);

	[DllImport("gdi32")]
	private static extern bool RestoreDC(nint dc, int saved);

	[DllImport("gdi32")]
	private static extern int IntersectClipRect(nint dc, int left, int top, int right, int bottom);

	[DllImport("gdi32")]
	private static extern bool SetViewportOrgEx(nint dc, int x, int y, nint before);

	[DllImport("user32", EntryPoint = "GetWindowLongW")]
	private static extern int GetWindowLong(nint h, int index);

	[DllImport("user32", EntryPoint = "SendMessageW")]
	private static extern nint SendMessage(nint h, int message, nint w, nint l);

	[DllImport("user32")]
	private static extern bool GetWindowRect(nint h, out RECT area);

	[DllImport("user32")]
	private static extern bool GetUpdateRect(nint h, nint area, bool erase);
}
