using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

// Keeps the finished picture of a control that draws itself. Windows forgets what a control looks like the moment its page
// is hidden, and asks for all of it again when the page comes back: every curve and every word, for a hundred controls. With
// this a control draws only after something about it changed; otherwise its picture is copied.
//
// A kept picture is used only while nothing its drawing looks at has changed. Most changes the control reports itself
// (Invalidated, and the events taken in the constructor). What it is never told is compared every time, see Unchanged:
// its size, the colour it lies on, what is under a see-through control, and the settings of Windows.
internal sealed class Retained : NativeWindow
{
	private const int WmPaint = 0x000F;

	private const int WmEraseBackground = 0x0014;

	private readonly Control control;

	private nint picture;

	private int width;

	private int height;

	// Counts the drawings of all controls: a different number is a different picture.
	private static long drawings;

	private long drawing;

	// Nothing the control knows of has changed since the picture was made.
	private bool current;

	// What the drawing took from outside the control when the picture was made. The control is not told when these change.
	// The colour the control lies on: the corners of a round button show it.
	private int behind;

	// The changes of Windows' settings there had been.
	private int settings;

	// A see-through control shows what its parent draws under it: which parent, which drawing of the parent, and the part
	// of the control that lies on anything at all.
	private bool through;

	private Control under;

	private Retained underKept;

	private long underDrawing;

	private Rectangle covered;

	// What a control that shows things from outside itself said it showed.
	private readonly IShowing showing;

	private string showed;

	private Retained(Control control)
	{
		this.control = control;
		showing = control as IShowing;
		control.Invalidated += (object _, InvalidateEventArgs _) => current = false;
		// A drawing may show these, and WinForms asks for no new drawing when they change: the text of a control that is
		// not a Label, whether the keyboard is on the control (the green ring), and its mouse pointer (a card that can be clicked).
		EventHandler changed = (object _, EventArgs _) => current = false;
		control.TextChanged += changed;
		control.GotFocus += changed;
		control.LostFocus += changed;
		control.CursorChanged += changed;
		control.HandleCreated += (object _, EventArgs _) => Take();
		control.Disposed += (object _, EventArgs _) => Forget();
		if (control.IsHandleCreated)
		{
			Take();
		}
	}

	private void Take()
	{
		current = false;
		if (Handle != 0)
		{
			ReleaseHandle();
		}
		AssignHandle(control.Handle);
		if (control.FindForm() is Form form && !watched.TryGetValue(form, out _))
		{
			watched.Add(form, new Watch(form));
		}
	}

	private void Forget()
	{
		current = false;
		Drop();
	}

	private void Drop()
	{
		if (picture != 0)
		{
			DeleteObject(picture);
			picture = 0;
		}
	}

	// Gives the memory of a big picture back. The control still counts as drawn: its picture is made again, the same, when
	// it is asked for on its own.
	private void Release()
	{
		if (picture != 0 && width * height > 20000)
		{
#if UISTRESS
			if (Judging && Unchanged())
			{
				proof = Sum(Pixels(picture, width, height)) | 1;
			}
#endif
			Drop();
		}
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Retained> all = new();

	// Off (Settings, "Fast pages"): no picture is kept and none is used; every control draws itself each time, as Windows
	// asks for it. The way back in case a page ever looks wrong.
	public static bool On { get; private set; } = true;

	// On the window's thread. Off gives the memory of this window's pictures back at once.
	public static void Use(bool on)
	{
		On = on;
		if (on)
		{
			return;
		}
		ForgetPages();
		foreach (KeyValuePair<Control, Retained> one in all)
		{
			if (!one.Key.IsDisposed && !one.Key.InvokeRequired)
			{
				one.Value.Forget();
			}
		}
	}

	// Every control of ours in here that draws all of itself and nothing else. Not the ones Windows draws or scrolls by itself.
	public static void Attach(Control c)
	{
		if (c is Label or Card or PressControl or GreenSlider or DarkCombo or MouseView or PillTabs or TopTabs or SwitchList || c is IRetained)
		{
			if (!all.TryGetValue(c, out _))
			{
				all.Add(c, new Retained(c));
			}
		}
		foreach (Control child in c.Controls)
		{
			Attach(child);
		}
	}

	// Draws the control's picture ahead, while it is hidden.
	public static void Draw(Control c)
	{
		if (!On)
		{
			return;
		}
		if (all.TryGetValue(c, out Retained r) && !r.Unchanged())
		{
			r.Render();
		}
		foreach (Control child in c.Controls)
		{
			Draw(child);
		}
		// A card is quick to draw and big to keep. It is drawn here for the see-through controls on it, which show a part of
		// it and stay right for as long as the card has not changed; its own picture is not needed for that.
		if (c is Card)
		{
			r?.Release();
		}
	}

	protected override void WndProc(ref Message m)
	{
#if UISTRESS
		if (Plainly)
		{
			base.WndProc(ref m);
			return;
		}
#endif
		if (!On)
		{
			base.WndProc(ref m);
			return;
		}
		if (m.WParam == 0 && m.Msg == WmPaint && Paint())
		{
			m.Result = 0;
			return;
		}
		if (m.Msg == WmEraseBackground && current)
		{
			// The picture covers everything.
			m.Result = 1;
			return;
		}
		base.WndProc(ref m);
	}

	private bool Paint()
	{
		if (!Ready())
		{
			return false;
		}
		nint screen = BeginPaint(Handle, out PAINTSTRUCT ps);
		if (screen != 0)
		{
			nint memory = Memory(screen);
			nint before = SelectObject(memory, picture);
			BitBlt(screen, ps.Left, ps.Top, ps.Right - ps.Left, ps.Bottom - ps.Top, memory, ps.Left, ps.Top, SourceCopy);
			SelectObject(memory, before);
		}
		EndPaint(Handle, ref ps);
		return true;
	}

	private bool Render()
	{
		int w = control.Width, h = control.Height;
		if (w <= 0 || h <= 0 || Handle == 0)
		{
			return false;
		}
		nint screen = GetDC(0);
		try
		{
			// Drawn again only because the picture was dropped: it still looks the same.
			bool same = Unchanged();
			if (picture == 0 || w != width || h != height || settings != windows)
			{
				Drop();
				picture = CreateCompatibleBitmap(screen, w, h);
				if (picture == 0)
				{
					return false;
				}
				width = w;
				height = h;
			}
			// One of its own: the control's painting may itself bring another control here.
			nint memory = CreateCompatibleDC(screen);
			nint before = SelectObject(memory, picture);
			// Before drawing, so that a control that asks for another drawing while it draws gets it.
			current = true;
			settings = windows;
			through = control.BackColor.A != 255;
			under = through ? control.Parent : null;
			underKept = null;
			if (under != null && all.TryGetValue(under, out underKept))
			{
				// The parent's picture first: this drawing shows a part of what the parent draws now.
				if (!underKept.Unchanged())
				{
					underKept.Render();
				}
				underDrawing = underKept.drawing;
			}
			Outside(out behind, out covered);
			showed = showing?.Showing();
			if (!same)
			{
				drawing = System.Threading.Interlocked.Increment(ref drawings);
			}
#if UISTRESS
			proof = 0;
#endif
			Message erase = Message.Create(Handle, WmEraseBackground, memory, 0);
			base.WndProc(ref erase);
			Message paint = Message.Create(Handle, WmPaint, memory, 0);
			base.WndProc(ref paint);
			Blank(memory, w, h);
			SelectObject(memory, before);
			DeleteDC(memory);
			return true;
		}
		finally
		{
			ReleaseDC(0, screen);
		}
	}

	// ---- A whole page at once ----------------------------------------------------------------------------

	// Puts everything in area on the screen in one copy, instead of having Windows ask a hundred controls in turn. What
	// Windows itself draws (text boxes, lists, tables, scroll bars) is left to it. Drawing of area was paused.
	public static void ShowAll(Control area, Control shown)
	{
		if (!On)
		{
			Native.ResumeDrawing(area.Handle);
			return;
		}
		int w = area.ClientSize.Width, h = area.ClientSize.Height;
		nint screen = (w > 0 && h > 0) ? GetDCEx(area.Handle, 0, FromCache) : 0;
		if (screen == 0)
		{
			Native.ResumeDrawing(area.Handle);
			return;
		}
		pages.TryGetValue(shown, out Page page);
		Look(area, w, h);
		bool same = page != null && page.Width == w && page.Height == h && page.Same(looking, seeing);
		if (page == null || page.Width != w || page.Height != h)
		{
			page?.Forget();
			pages.Remove(shown);
			page = new Page { Picture = CreateCompatibleBitmap(screen, w, h), Width = w, Height = h, Area = area };
			if (page.Picture == 0)
			{
				// No memory for it: the controls draw themselves.
				ReleaseDC(area.Handle, screen);
				Native.ResumeDrawing(area.Handle);
				return;
			}
		}
		nint memory = CreateCompatibleDC(screen);
		List<Control> others = page.Others;
		nint before = SelectObject(memory, page.Picture);
		try
		{
			if (!same)
			{
				others.Clear();
				Compose(area, memory, Memory(screen), new Rectangle(0, 0, w, h), Point.Empty, others, null, Point.Empty, Behind(area));
				page.Look = looking.ToArray();
				page.Seen = seeing.ToArray();
				DropBig(area);
			}
			Native.ResumeDrawing(area.Handle, draw: false);
			foreach ((Control _, Rectangle at) in Places(others, area))
			{
				ExcludeClipRect(screen, at.Left, at.Top, at.Right, at.Bottom);
			}
			BitBlt(screen, 0, 0, w, h, memory, 0, 0, SourceCopy);
		}
		finally
		{
			SelectObject(memory, before);
			DeleteDC(memory);
			ReleaseDC(area.Handle, screen);
			Keep(shown, page);
		}
		Native.Drawn(area.Handle);
		foreach (Control c in others)
		{
			Native.DrawAgain(c.Handle);
		}
		ScrollBars(area);
	}

	// A page as it was last put together. It is used again only if everything on it is where it was and looks as it did.
	private sealed class Page
	{
		public nint Picture;

		public int Width;

		public int Height;

		// What Look found when the picture was made.
		public long[] Look;

		public Control[] Seen;

		public long Used;

		public Control Area;

		public readonly List<Control> Others = new List<Control>();

		// Number by number: nothing else can pass for the same page.
		public bool Same(List<long> look, List<Control> seen)
		{
			if (Picture == 0 || Look == null || Look.Length != look.Count || Seen.Length != seen.Count)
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
			for (int i = 0; i < Seen.Length; i++)
			{
				if (Seen[i] != seen[i])
				{
					return false;
				}
			}
			return true;
		}

		public void Forget()
		{
			DeleteObject(Picture);
			Picture = 0;
			Look = null;
		}
	}

	// Of the window on this thread.
	[ThreadStatic]
	private static Dictionary<Control, Page> pagesOfThread;

	private static Dictionary<Control, Page> pages => pagesOfThread ??= new Dictionary<Control, Page>();

	// Four bytes a pixel: about 30 MB, which is nearly every page of a normal window, or the last few of one that fills a 4K screen.
	private const long MostPixels = 8_000_000;

	private static void Keep(Control shown, Page page)
	{
		page.Used = ++uses;
		pages[shown] = page;
		// The ones not looked at for the longest time go first.
		while (pages.Count > 1 && pages.Values.Sum((Page p) => (long)p.Width * p.Height) > MostPixels)
		{
			(Control oldest, Page kept) = pages.MinBy((KeyValuePair<Control, Page> p) => p.Value.Used);
			kept.Forget();
			pages.Remove(oldest);
		}
	}

	[ThreadStatic]
	private static long uses;

	// The window closed.
	public static void ForgetPages()
	{
		foreach (Page page in pages.Values)
		{
			page.Forget();
		}
		pages.Clear();
	}

	// What shows in area, as numbers: which picture each control has now (drawn first if it has none that is right), the
	// colour of a plain panel, where everything is, and in seeing the controls that Windows draws itself.
	[ThreadStatic]
	private static List<long> looking;

	[ThreadStatic]
	private static List<Control> seeing;

	private static void Look(Control area, int w, int h)
	{
		(looking ??= new List<long>()).Clear();
		(seeing ??= new List<Control>()).Clear();
		looking.Add(w);
		looking.Add(h);
		looking.Add(windows);
		Look(area);
	}

	// The same way through the controls as Compose.
	private static void Look(Control c)
	{
		if (all.TryGetValue(c, out Retained r) && (r.Unchanged() || r.Render()))
		{
			looking.Add(1);
			looking.Add(r.drawing);
		}
		else if (Plain(c))
		{
			looking.Add(2);
			looking.Add(c.BackColor.ToArgb());
		}
		else
		{
			looking.Add(3);
			seeing.Add(c);
			return;
		}
		// How many children show comes before them, so that the numbers can be read in one way only.
		int count = looking.Count, shown = 0;
		looking.Add(0);
		foreach (Control child in c.Controls)
		{
			if (child.Visible && child.IsHandleCreated)
			{
				shown++;
				looking.Add(((long)child.Left << 32) | (uint)child.Top);
				looking.Add(((long)child.Width << 32) | (uint)child.Height);
				Look(child);
			}
		}
		looking[count] = shown;
	}

	// A panel that is one colour and nothing else, or that only shows what its parent draws under it. (A colour that is
	// half see-through, or a picture as background, is left to Windows.)
	private static bool Plain(Control c)
	{
		return (c.GetType() == typeof(Panel) || c.GetType() == typeof(FlowLayoutPanel) || c is MacroPage) && c.BackColor.A is 0 or 255 && c.BackgroundImage == null;
	}

	private static int Rgb(Color c)
	{
		return c.R | (c.G << 8) | (c.B << 16);
	}

	// The colour of the nearest parent that has one.
	private static int Behind(Control c)
	{
		for (Control p = c.Parent; p != null; p = p.Parent)
		{
			if (p.BackColor.A == 255)
			{
				return Rgb(p.BackColor);
			}
		}
		return 0;
	}

	private static IEnumerable<(Control, Rectangle)> Places(List<Control> controls, Control area)
	{
		foreach (Control c in controls)
		{
			Rectangle at = c.Bounds;
			for (Control p = c.Parent; p != null && p != area; p = p.Parent)
			{
				at.Intersect(p.ClientRectangle);
				at.Offset(p.Location);
			}
			yield return (c, at);
		}
	}

	// c with everything in it, at a place in the page; clip is the part of the page it may touch. A see-through panel
	// shows what the nearest parent that is not see-through draws in its place, as Windows has it drawn: the picture of
	// under, which lies at underAt, or else one colour.
	private static void Compose(Control c, nint page, nint from, Rectangle clip, Point at, List<Control> others, Retained under, Point underAt, int colour)
	{
		if (all.TryGetValue(c, out Retained r) && r.Ready())
		{
			under = r;
			underAt = at;
			Copy(r);
		}
		else if (Plain(c))
		{
			if (c.BackColor.A == 255)
			{
				under = null;
				colour = Rgb(c.BackColor);
			}
			if (under == null || !under.Ready() || !Copy(under))
			{
				RECT area = new RECT { Left = clip.Left, Top = clip.Top, Right = clip.Right, Bottom = clip.Bottom };
				SetDCBrushColor(page, colour);
				FillRect(page, ref area, GetStockObject(DcBrush));
			}
		}
		else
		{
			others.Add(c);
			return;
		}

		bool Copy(Retained one)
		{
			nint before = SelectObject(from, one.picture);
			bool copied = BitBlt(page, clip.X, clip.Y, clip.Width, clip.Height, from, clip.X - underAt.X, clip.Y - underAt.Y, SourceCopy);
			SelectObject(from, before);
			return copied;
		}

		// The first is on top.
		for (int i = c.Controls.Count - 1; i >= 0; i--)
		{
			Control child = c.Controls[i];
			if (!child.Visible || !child.IsHandleCreated)
			{
				continue;
			}
			Point place = new Point(at.X + child.Left, at.Y + child.Top);
			Rectangle part = Rectangle.Intersect(clip, new Rectangle(place, child.Size));
			if (part.Width > 0 && part.Height > 0)
			{
				Compose(child, page, from, part, place, others, under, underAt, colour);
			}
		}
	}

	private bool Ready()
	{
		return (picture != 0 && Unchanged()) || Render();
	}

	// The picture is what the control would draw now.
	private bool Unchanged()
	{
		if (!current || width != control.Width || height != control.Height || settings != windows)
		{
			return false;
		}
		Outside(out int colour, out Rectangle part);
		if (colour != behind || part != covered)
		{
			return false;
		}
		if (through && (control.Parent != under || (underKept != null && (underKept.drawing != underDrawing || !underKept.Unchanged()))))
		{
			return false;
		}
		return showing == null || showing.Showing() == showed;
	}

	// The colour the control lies on and, of a see-through control, the part of it that its parents cover: a parent
	// paints its own inside and no more. A see-through parent passes the painting on to its own parent.
	private void Outside(out int colour, out Rectangle part)
	{
		colour = 0;
		part = through ? new Rectangle(0, 0, control.Width, control.Height) : Rectangle.Empty;
		int x = 0, y = 0;
		for (Control c = control, p = c.Parent; p != null; c = p, p = p.Parent)
		{
			if (through)
			{
				x -= c.Left;
				y -= c.Top;
				part.Intersect(new Rectangle(new Point(x, y), p.ClientSize));
			}
			Color back = p.BackColor;
			if (back.A == 255)
			{
				colour = back.ToArgb();
				return;
			}
		}
	}

	// The part of a see-through control that no parent covers is never seen and nothing paints it: left alone it would
	// hold whatever was drawn before, a different thing each time.
	private void Blank(nint dc, int w, int h)
	{
		if (through && (covered.Width != w || covered.Height != h))
		{
			if (covered.Width > 0 && covered.Height > 0)
			{
				ExcludeClipRect(dc, covered.Left, covered.Top, covered.Right, covered.Bottom);
			}
			RECT whole = new RECT { Right = w, Bottom = h };
			SetDCBrushColor(dc, 0);
			FillRect(dc, ref whole, GetStockObject(DcBrush));
		}
	}

	// ---- What Windows changes without telling the controls -------------------------------------------------

	// Counts the changes of Windows' colours, fonts, text smoothing, theme and screen. Windows tells the window, not the
	// controls in it, and a picture made before such a change is not used again.
	private static int windows;

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form, Watch> watched = new();

	private sealed class Watch : NativeWindow
	{
		public Watch(Form form)
		{
			form.HandleCreated += (object _, EventArgs _) => Take(form);
			if (form.IsHandleCreated)
			{
				Take(form);
			}
		}

		private void Take(Form form)
		{
			if (Handle != 0)
			{
				ReleaseHandle();
			}
			AssignHandle(form.Handle);
		}

		protected override void WndProc(ref Message m)
		{
			// WM_SYSCOLORCHANGE, WM_SETTINGCHANGE, WM_FONTCHANGE, WM_DISPLAYCHANGE, WM_DPICHANGED, WM_THEMECHANGED
			if (m.Msg is 0x0015 or 0x001A or 0x001D or 0x007E or 0x02E0 or 0x031A)
			{
				System.Threading.Interlocked.Increment(ref windows);
			}
			base.WndProc(ref m);
		}
	}

	// The page has them now, and keeping them twice is most of the memory. A big one that is asked for on its own is drawn again.
	private static void DropBig(Control c)
	{
		if (all.TryGetValue(c, out Retained r))
		{
			r.Release();
		}
		foreach (Control child in c.Controls)
		{
			DropBig(child);
		}
	}

	// A panel's own scroll bars are in its border, which is not part of the picture.
	private static void ScrollBars(Control c)
	{
		foreach (Control child in c.Controls)
		{
			if (child.Visible && child is ScrollableControl s && child.IsHandleCreated)
			{
				if (s.AutoScroll)
				{
					Native.DrawBorder(child.Handle);
				}
				ScrollBars(child);
			}
		}
	}

#if UISTRESS
	// ---- The stress test's judge: is every kept picture what its control would draw now? ---------------------

	// Set by the stress test: a big picture that is dropped leaves its sum behind, so that it can still be judged.
	public static bool Judging;

	// For the bench: how many pictures were drawn so far, and how often Windows said its settings changed.
	public static long Drawings => drawings;

	public static int Settings => windows;

	// Pictures of controls and of pages compared with a fresh drawing so far.
	public static long Judged;

	public static long JudgedPages;

	// The sum of the picture that was dropped, or 0.
	private ulong proof;

	private static int finds;

	// How many controls of this thread have a picture.
	public static int Pictures()
	{
		return all.Count((KeyValuePair<Control, Retained> one) => (one.Value.picture != 0 || one.Value.proof != 0) && !one.Key.InvokeRequired);
	}

	// Every kept picture of this thread's controls, shown or hidden, and the picture of each page that shows.
	public static List<string> Stale()
	{
		List<string> found = new List<string>();
		List<Retained> mine = new List<Retained>();
		foreach (KeyValuePair<Control, Retained> one in all)
		{
			if (!one.Key.IsDisposed && one.Key.IsHandleCreated && !one.Key.InvokeRequired)
			{
				mine.Add(one.Value);
			}
		}
		foreach (Retained r in mine)
		{
			string s = r.Judge();
			if (s != null)
			{
				found.Add(s);
			}
		}
		foreach (KeyValuePair<Control, Page> p in pages.ToList())
		{
			string s = Judge(p.Key, p.Value);
			if (s != null)
			{
				found.Add(s);
			}
		}
		return found;
	}

	private string Judge()
	{
		// Only a picture that would be used as it is.
		if (Handle == 0 || (picture == 0 && proof == 0) || !Unchanged())
		{
			return null;
		}
		int w = width, h = height;
		int[] kept = (picture != 0) ? Pixels(picture, w, h) : null;
		int[] now = Fresh(w, h);
		Judged++;
		string differs = (kept != null) ? Different(kept, now, w) : ((Sum(now) | 1) == proof) ? null : "its dropped picture differs";
		if (differs == null)
		{
			return null;
		}
		// Drawn again when it is next needed, and reported once.
		current = false;
		proof = 0;
		string text = control.Text ?? "";
		return $"{control.GetType().Name} \"{(text.Length > 24 ? text.Substring(0, 24) : text)}\" in {control.Parent?.GetType().Name}, enabled {control.Enabled}, "
			+ $"{(control.Visible ? "shown" : "hidden")}, {w}x{h}, {differs}{Save(kept, now, w, h)}";
	}

	// What the control draws now, on a picture of its own. What it leaves out shows as pink, and what it takes over from
	// the drawing before it as green: WinForms draws the small controls on one sheet that it never clears.
	private int[] Fresh(int w, int h)
	{
		nint screen = GetDC(0);
		nint bitmap = CreateCompatibleBitmap(screen, w, h);
		nint memory = CreateCompatibleDC(screen);
		nint before = SelectObject(memory, bitmap);
		RECT whole = new RECT { Right = w, Bottom = h };
		SetDCBrushColor(memory, 0xFF00FF);
		FillRect(memory, ref whole, GetStockObject(DcBrush));
		Size sheet = BufferedGraphicsManager.Current.MaximumBuffer;
		if (w * h <= sheet.Width * sheet.Height)
		{
			using BufferedGraphics shared = BufferedGraphicsManager.Current.Allocate(memory, new Rectangle(0, 0, w, h));
			shared.Graphics.Clear(Color.Lime);
		}
		Message erase = Message.Create(Handle, WmEraseBackground, memory, 0);
		base.WndProc(ref erase);
		Message paint = Message.Create(Handle, WmPaint, memory, 0);
		base.WndProc(ref paint);
		Blank(memory, w, h);
		SelectObject(memory, before);
		DeleteDC(memory);
		int[] now = Pixels(bitmap, w, h);
		DeleteObject(bitmap);
		ReleaseDC(0, screen);
		return now;
	}

	private static string Judge(Control shown, Page page)
	{
		Control area = page.Area;
		if (page.Picture == 0 || area == null || area.IsDisposed || !area.IsHandleCreated || shown.IsDisposed || !shown.Visible)
		{
			return null;
		}
		int w = area.ClientSize.Width, h = area.ClientSize.Height;
		if (w != page.Width || h != page.Height)
		{
			return null;
		}
		// Only a picture that would be shown again as it is.
		Look(area, w, h);
		if (!page.Same(looking, seeing))
		{
			return null;
		}
		nint screen = GetDC(0);
		nint bitmap = CreateCompatibleBitmap(screen, w, h);
		nint memory = CreateCompatibleDC(screen);
		nint before = SelectObject(memory, bitmap);
		List<Control> others = new List<Control>();
		Compose(area, memory, Memory(screen), new Rectangle(0, 0, w, h), Point.Empty, others, null, Point.Empty, Behind(area));
		SelectObject(memory, before);
		DeleteDC(memory);
		int[] now = Pixels(bitmap, w, h), kept = Pixels(page.Picture, w, h);
		DeleteObject(bitmap);
		ReleaseDC(0, screen);
		DropBig(area);
		// What Windows draws itself is not in the picture.
		foreach ((Control _, Rectangle place) in Places(others, area))
		{
			Rectangle part = Rectangle.Intersect(place, new Rectangle(0, 0, w, h));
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
		page.Look = null;
		return $"the page {shown.GetType().Name} \"{shown.Name}\", {w}x{h}, {differs}{Save(kept, now, w, h)}";
	}

	// Set while the judge has Windows draw the whole window the plain way: no kept picture is used, and none is made.
	private static bool Plainly;

	public static long JudgedWindows;

	// What is on the window against all of it drawn again the plain way, every control by itself and no kept picture or
	// page picture used. Anything else on the window was left out, put in the wrong place or came from an old picture.
	public static string Shown(Form form)
	{
		int w = form.ClientSize.Width, h = form.ClientSize.Height;
		if (!form.IsHandleCreated || !form.Visible || form.WindowState == FormWindowState.Minimized || w <= 0 || h <= 0)
		{
			return null;
		}
		// First what is still waiting to be drawn, the usual way: RDW_UPDATENOW | RDW_ALLCHILDREN.
		RedrawWindow(form.Handle, 0, 0, 0x0100 | 0x0080);
		int[] seen = Seen(form.Handle, w, h);
		Plainly = true;
		try
		{
			// RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME
			RedrawWindow(form.Handle, 0, 0, 0x0001 | 0x0004 | 0x0080 | 0x0100 | 0x0400);
		}
		finally
		{
			Plainly = false;
		}
		int[] plain = Seen(form.Handle, w, h);
		// The blinking line in a text box is Windows' own and may be on in one and off in the other.
		GUITHREADINFO gui = new GUITHREADINFO { Size = Marshal.SizeOf<GUITHREADINFO>() };
		if (GetGUIThreadInfo(0, ref gui) && gui.Caret != 0)
		{
			RECT line = gui.CaretAt;
			MapWindowPoints(gui.Caret, form.Handle, ref line, 2);
			Rectangle part = Rectangle.Intersect(Rectangle.FromLTRB(line.Left - 1, line.Top - 1, line.Right + 1, line.Bottom + 1), new Rectangle(0, 0, w, h));
			for (int y = part.Top; y < part.Bottom; y++)
			{
				Array.Clear(seen, y * w + part.Left, part.Width);
				Array.Clear(plain, y * w + part.Left, part.Width);
			}
		}
		// A text box draws its own scroll bars, and Wine draws only a part of one again when text is added to the box
		// (the same with no kept picture in use at all): its border, where they are, is left out.
		Edges(form, form, seen, plain, w, h);
		JudgedWindows++;
		string differs = Different(seen, plain, w);
		return (differs == null) ? null : $"the window {w}x{h}, {differs}{Save(seen, plain, w, h)}";
	}

	private static void Edges(Form form, Control c, int[] seen, int[] plain, int w, int h)
	{
		foreach (Control child in c.Controls)
		{
			if (!child.Visible || !child.IsHandleCreated)
			{
				continue;
			}
			if (child is TextBoxBase)
			{
				Rectangle outer = form.RectangleToClient(c.RectangleToScreen(child.Bounds));
				Rectangle inner = form.RectangleToClient(child.RectangleToScreen(child.ClientRectangle));
				// Only what shows of it.
				Rectangle part = Rectangle.Intersect(outer, new Rectangle(0, 0, w, h));
				for (Control p = c; p != form; p = p.Parent)
				{
					part.Intersect(form.RectangleToClient(p.RectangleToScreen(p.ClientRectangle)));
				}
				for (int y = part.Top; y < part.Bottom; y++)
				{
					for (int x = part.Left; x < part.Right; x++)
					{
						if (!inner.Contains(x, y))
						{
							seen[y * w + x] = plain[y * w + x] = 0;
						}
					}
				}
			}
			Edges(form, child, seen, plain, w, h);
		}
	}

	// All of the window as it is now, its controls included.
	private static int[] Seen(nint window, int w, int h)
	{
		// DCX_CACHE alone: not cut around the controls.
		nint screen = GetDCEx(window, 0, 0x0002);
		nint bitmap = CreateCompatibleBitmap(screen, w, h);
		nint memory = CreateCompatibleDC(screen);
		nint before = SelectObject(memory, bitmap);
		BitBlt(memory, 0, 0, w, h, screen, 0, 0, SourceCopy);
		SelectObject(memory, before);
		DeleteDC(memory);
		ReleaseDC(window, screen);
		int[] bits = Pixels(bitmap, w, h);
		DeleteObject(bitmap);
		return bits;
	}

	private struct GUITHREADINFO
	{
		public int Size, Flags;

		public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;

		public RECT CaretAt;
	}

	[DllImport("user32")]
	private static extern bool GetGUIThreadInfo(int thread, ref GUITHREADINFO info);

	[DllImport("user32")]
	private static extern int MapWindowPoints(nint from, nint to, ref RECT area, int points);

	[DllImport("user32")]
	private static extern bool RedrawWindow(nint h, nint area, nint region, int flags);

	private static string Different(int[] a, int[] b, int w)
	{
		int n = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
		for (int i = 0; i < a.Length; i++)
		{
			if (((a[i] ^ b[i]) & 0xFFFFFF) != 0)
			{
				n++;
				left = Math.Min(left, i % w);
				right = Math.Max(right, i % w);
				top = Math.Min(top, i / w);
				bottom = Math.Max(bottom, i / w);
			}
		}
		return (n == 0) ? null : $"{n} pixels in {left},{top}-{right},{bottom}";
	}

	private static int[] Pixels(nint bitmap, int w, int h)
	{
		int[] bits = new int[w * h];
		BITMAPINFO info = new BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
		nint screen = GetDC(0);
		GetDIBits(screen, bitmap, 0, h, bits, ref info, 0);
		ReleaseDC(0, screen);
		return bits;
	}

	private static ulong Sum(int[] bits)
	{
		ulong sum = 14695981039346656037;
		foreach (int b in bits)
		{
			sum = (sum ^ (uint)(b & 0xFFFFFF)) * 1099511628211;
		}
		return sum;
	}

	// Both pictures of a find, numbered, into the folder STALE_DIR names.
	private static string Save(int[] kept, int[] now, int w, int h)
	{
		string at = Environment.GetEnvironmentVariable("STALE_DIR");
		if (string.IsNullOrEmpty(at))
		{
			return "";
		}
		string name = $"{Environment.ProcessId}-{++finds:000}";
		at = System.IO.Directory.Exists(at) ? System.IO.Path.Combine(at, name) : at + "-" + name;
		try
		{
			if (kept != null)
			{
				Write(kept, w, h, at + "-kept.png");
			}
			Write(now, w, h, at + "-now.png");
		}
		catch (Exception)
		{
			return "";
		}
		return ", pictures " + name;
	}

	private static void Write(int[] bits, int w, int h, string file)
	{
		using Bitmap b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		var to = b.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		Marshal.Copy(bits, 0, to.Scan0, bits.Length);
		b.UnlockBits(to);
		b.Save(file);
	}

	private struct BITMAPINFO
	{
		public int Size, Width, Height;

		public short Planes, BitCount;

		public int Compression, SizeImage, X, Y, Used, Important, Red, Green, Blue;
	}

	[DllImport("gdi32")]
	private static extern int GetDIBits(nint dc, nint bitmap, int start, int lines, [Out] int[] bits, ref BITMAPINFO info, int usage);
#endif

	// ---- Windows ---------------------------------------------------------------------------------------

	// Copies from: one for each window thread, kept.
	[ThreadStatic]
	private static nint shared;

	private static nint Memory(nint screen)
	{
		return (shared != 0) ? shared : (shared = CreateCompatibleDC(screen));
	}

	// The window thread is about to end.
	public static void EndThread()
	{
		if (shared != 0)
		{
			DeleteDC(shared);
			shared = 0;
		}
	}

	private const int SourceCopy = 0x00CC0020;

	[StructLayout(LayoutKind.Sequential)]
	private unsafe struct PAINTSTRUCT
	{
		public nint Dc;

		public int Erase;

		public int Left;

		public int Top;

		public int Right;

		public int Bottom;

		public int Restore;

		public int Update;

		public fixed byte Reserved[32];
	}

	[DllImport("user32")]
	private static extern nint BeginPaint(nint h, out PAINTSTRUCT ps);

	[DllImport("user32")]
	private static extern bool EndPaint(nint h, ref PAINTSTRUCT ps);

	private struct RECT
	{
		public int Left, Top, Right, Bottom;
	}

	// DCX_CACHE | DCX_CLIPSIBLINGS, without DCX_CLIPCHILDREN: over everything in the window.
	private const int FromCache = 0x0002 | 0x0010;

	private const int DcBrush = 18;

	[DllImport("user32")]
	private static extern nint GetDCEx(nint h, nint clip, int flags);

	[DllImport("user32")]
	private static extern int FillRect(nint dc, ref RECT area, nint brush);

	[DllImport("gdi32")]
	private static extern int SetDCBrushColor(nint dc, int color);

	[DllImport("gdi32")]
	private static extern nint GetStockObject(int which);

	[DllImport("gdi32")]
	private static extern int ExcludeClipRect(nint dc, int left, int top, int right, int bottom);

	[DllImport("user32")]
	private static extern nint GetDC(nint h);

	[DllImport("user32")]
	private static extern int ReleaseDC(nint h, nint dc);

	[DllImport("gdi32")]
	private static extern nint CreateCompatibleDC(nint dc);

	[DllImport("gdi32")]
	private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);

	[DllImport("gdi32")]
	private static extern nint SelectObject(nint dc, nint o);

	[DllImport("gdi32")]
	private static extern bool DeleteObject(nint o);

	[DllImport("gdi32")]
	private static extern bool DeleteDC(nint dc);

	[DllImport("gdi32")]
	private static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fromX, int fromY, int op);
}

// A control that draws all of itself in OnPaint or Paint and may be kept as a picture.
internal interface IRetained
{
}

// A control whose drawing shows things that can change without the control being told. Showing names all of them: a kept
// picture is used only while it says the same.
internal interface IShowing
{
	string Showing();
}
