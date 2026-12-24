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
//
// The whole window as one picture, and that picture shown before a page change is done, are in RetainedWindow.cs.
internal sealed partial class Retained : NativeWindow
{
	private const int WmPaint = 0x000F;

	private const int WmEraseBackground = 0x0014;

	private const int WmWindowPosChanging = 0x0046;

	private readonly Control control;

	private nint picture;

	private int width;

	private int height;

	// Counts the drawings of all controls.
	private static long drawings;

	// The picture as one number, made from its pixels and its size: the same number is the same picture, whenever it was
	// drawn. Worked out when it is first asked for, see Number.
	private long drawing;

	private bool numbered;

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

	// A control whose every look has a number (ILooks): the look its picture shows, and the pictures of the looks and
	// sizes it had before. Back in one of those, with nothing else about it changed, that picture is its picture again.
	private readonly ILooks looks;

	private long look;

	// Nothing but its look and its size has changed since its picture was made: the pictures put aside are still right.
	private bool sound;

	private List<Spare> spares;

	private sealed class Spare
	{
		public long Look;

		public int W, H;

		// 0: only its number is still known, which is enough to tell that a picture of the window with it in is right.
		public nint Picture;

		public long Number;

		public long Used;
	}

	private const int MostSpares = 40;

	private Retained(Control control)
	{
		this.control = control;
		showing = control as IShowing;
		looks = (showing == null && control.BackColor.A == 255) ? control as ILooks : null;
		control.Invalidated += (object _, InvalidateEventArgs _) => Changed();
		// A drawing may show these, and WinForms asks for no new drawing when they change: the text of a control that is
		// not a Label, whether the keyboard is on the control (the green ring), and its mouse pointer (a card that can be clicked).
		EventHandler changed = (object _, EventArgs _) => Changed();
		control.TextChanged += changed;
		control.GotFocus += changed;
		control.LostFocus += changed;
		control.CursorChanged += changed;
		if (looks != null)
		{
			// What a look does not name.
			EventHandler other = (object _, EventArgs _) =>
			{
				sound = false;
				Changed();
			};
			control.EnabledChanged += other;
			control.FontChanged += other;
			control.ForeColorChanged += other;
			control.BackColorChanged += other;
		}
		control.HandleCreated += (object _, EventArgs _) => Take();
		control.Disposed += (object _, EventArgs _) => Forget();
		if (control.IsHandleCreated)
		{
			Take();
		}
	}

	// The control has to be drawn again, or says so.
	private void Changed()
	{
		current = false;
		Stir();
	}

	private void Take()
	{
		current = false;
		sound = false;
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
		sound = false;
		numbered = false;
		Drop();
		ClearSpares();
	}

	private void Drop()
	{
		if (picture != 0)
		{
			Free(picture);
			picture = 0;
		}
	}

	// Gives the memory of a big picture back. The control still counts as drawn: its picture is made again, the same, when
	// it is asked for on its own.
	private void Release()
	{
		if (looks != null)
		{
			// The pictures of its looks are what makes going from one to another cost nothing.
			return;
		}
		if (picture != 0 && width * height > 20000)
		{
			if (Unchanged())
			{
				// Its number stays, and tells what it showed.
				Number();
#if UISTRESS
				if (Judging)
				{
					proof = Sum(Pixels(picture, width, height)) | 1;
				}
#endif
			}
			Drop();
		}
	}

	// The number of the picture it has, or had before it was released. 0: there is none.
	private long Number()
	{
		if (!numbered)
		{
			if (picture == 0)
			{
				return 0;
			}
			drawing = NumberOf(picture, width, height);
			numbered = true;
		}
		return drawing;
	}

	// ---- Looks with numbers ------------------------------------------------------------------------------

	private void ClearSpares()
	{
		if (spares != null)
		{
			foreach (Spare s in spares)
			{
				if (s.Picture != 0)
				{
					Free(s.Picture);
				}
			}
			spares.Clear();
		}
	}

	private Spare Find(long want, int w, int h)
	{
		if (spares != null)
		{
			foreach (Spare s in spares)
			{
				if (s.Look == want && s.W == w && s.H == h)
				{
					return s;
				}
			}
		}
		return null;
	}

	// The pictures put aside are still what the control would draw in those looks.
	private bool Sound()
	{
		if (!sound || settings != windows)
		{
			return false;
		}
		Outside(out int colour, out _);
		return colour == behind;
	}

	// The picture it has goes with those of the looks and sizes it had before. The control is left without one.
	private void Aside()
	{
		spares ??= new List<Spare>();
		Spare s = Find(look, width, height);
		if (s == null)
		{
			s = new Spare { Look = look, W = width, H = height };
			spares.Add(s);
		}
		else if (s.Picture != 0)
		{
			Free(s.Picture);
		}
		s.Number = Number();
		s.Picture = picture;
		s.Used = ++uses;
		picture = 0;
		numbered = false;
		Trim();
	}

	// The pictures of the looks asked for least lately go first; their numbers stay a while longer.
	private void Trim()
	{
		while (true)
		{
			Spare oldest = null;
			int pictures = 0;
			foreach (Spare s in spares)
			{
				if (s.Picture != 0)
				{
					pictures++;
					if (oldest == null || s.Used < oldest.Used)
					{
						oldest = s;
					}
				}
			}
			// Always the one asked for last: it is about to be copied from.
			if (pictures <= Math.Max(1, looks.Pictures))
			{
				break;
			}
			Free(oldest.Picture);
			oldest.Picture = 0;
		}
		while (spares.Count > MostSpares)
		{
			Spare oldest = spares[0];
			foreach (Spare s in spares)
			{
				if (s.Used < oldest.Used)
				{
					oldest = s;
				}
			}
			if (oldest.Picture != 0)
			{
				Free(oldest.Picture);
			}
			spares.Remove(oldest);
		}
	}

	// In a look and size it has a picture of, with nothing else about it changed: that picture is its picture again.
	private void Adopt()
	{
		long now = looks.Look;
		int w = control.Width, h = control.Height;
		if (now < 0 || !Sound())
		{
			return;
		}
		if (now == look && w == width && h == height)
		{
			// It left the look its picture shows and came back, or was asked to draw the same again.
			current = picture != 0 || numbered;
			return;
		}
		Spare s = Find(now, w, h);
		if (s == null)
		{
			return;
		}
		spares.Remove(s);
		if (picture != 0 || numbered)
		{
			// With only its number, when the picture was given up: the number is what the pictures of pages go by.
			Aside();
		}
		picture = s.Picture;
		drawing = s.Number;
		numbered = true;
		look = now;
		width = w;
		height = h;
		current = true;
#if UISTRESS
		proof = 0;
#endif
	}

	// A picture of the control in a look it is not in, drawn now and put aside. The control is as big as the picture.
	private Spare Make(long want, Spare into)
	{
		int w = control.Width, h = control.Height;
		nint bitmap = (w > 0 && h > 0 && Handle != 0) ? NewPicture(w, h) : 0;
		if (bitmap == 0)
		{
			return null;
		}
		nint memory = CreateCompatibleDC(0);
		nint before = SelectObject(memory, bitmap);
		looks.As(want, () =>
		{
			Message erase = Message.Create(Handle, WmEraseBackground, memory, 0);
			base.WndProc(ref erase);
			Message paint = Message.Create(Handle, WmPaint, memory, 0);
			base.WndProc(ref paint);
		});
		SelectObject(memory, before);
		DeleteDC(memory);
		System.Threading.Interlocked.Increment(ref drawings);
		if (into == null)
		{
			into = new Spare { Look = want, W = w, H = h };
			(spares ??= new List<Spare>()).Add(into);
		}
		into.Number = NumberOf(bitmap, w, h);
		into.Picture = bitmap;
		into.Used = ++uses;
		Trim();
		return into;
	}

	// The number of its picture in a look, at a size: of the picture it has, or of one put aside. With draw, a picture
	// that is missing is made now. 0: not known without drawing.
	private long Number(long want, int w, int h, bool draw)
	{
		bool fits = w == control.Width && h == control.Height;
		if (fits && want == looks.Look)
		{
			return (Unchanged() || (draw && Render())) ? Number() : 0;
		}
		if (!Sound())
		{
			// Its own picture first: the others go by it.
			if (!draw || !Render() || !Sound())
			{
				return 0;
			}
		}
		Spare s = Find(want, w, h);
		if (s == null && draw && fits)
		{
			s = Make(want, null);
		}
		if (s == null)
		{
			return 0;
		}
		s.Used = ++uses;
		return s.Number;
	}

	// The picture of a look at a size, to copy from. 0: there is none (and, without draw, none may be made).
	private nint Bits(long want, int w, int h, bool draw)
	{
		bool fits = w == control.Width && h == control.Height;
		if (fits && want == looks.Look)
		{
			return ((Unchanged() && picture != 0) || (draw && Render())) ? picture : 0;
		}
		if (!Sound())
		{
			return 0;
		}
		Spare s = Find(want, w, h);
		if (s != null && s.Picture == 0 && draw && fits)
		{
			Make(want, s);
		}
		if (s == null || s.Picture == 0)
		{
			return 0;
		}
		s.Used = ++uses;
		return s.Picture;
	}

	// A picture of the control in a look it may soon have, made ahead. True: it was made now.
	public static bool Looks(Control c, long look)
	{
		if (!On || look < 0 || !all.TryGetValue(c, out Retained r) || r.looks == null || r.Handle == 0 || r.Bits(look, c.Width, c.Height, draw: false) != 0)
		{
			return false;
		}
		return r.Number(look, c.Width, c.Height, draw: true) != 0 && r.Bits(look, c.Width, c.Height, draw: true) != 0;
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

	// The window closed: the pictures of its controls go now, not when the controls are collected.
	public static void ForgetAll()
	{
		ForgetPages();
		foreach (KeyValuePair<Control, Retained> one in all)
		{
			if (!one.Key.InvokeRequired)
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
		if (m.Msg == WmWindowPosChanging && early != null)
		{
			NoCopy(m.LParam);
		}
		if (m.WParam == 0 && m.Msg == WmPaint && Paint())
		{
			m.Result = 0;
			return;
		}
		if (m.Msg == WmEraseBackground && (current || early != null))
		{
			// The picture covers everything; and so does the picture of the next page while it is on the window.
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
		if (w <= 0 || h <= 0 || Handle == 0 || !Placed())
		{
			return false;
		}
		nint screen = GetDC(0);
		try
		{
			// Drawn again only because the picture was dropped: it still looks the same.
			bool same = Unchanged();
			if (looks != null)
			{
				long now = looks.Look;
				if (now < 0 || !Sound())
				{
					// Something other than its look or its size changed: no picture of another look is right any more.
					ClearSpares();
				}
				else if ((picture != 0 || numbered) && (now != look || w != width || h != height))
				{
					Aside();
				}
				look = now;
			}
			if (picture == 0 || w != width || h != height || settings != windows)
			{
				Drop();
				picture = NewPicture(w, h);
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
			sound = looks != null && look >= 0;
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
				underDrawing = underKept.Number();
			}
			Outside(out behind, out covered);
			showed = showing?.Showing();
			if (!same)
			{
				numbered = false;
				System.Threading.Interlocked.Increment(ref drawings);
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

	private bool Ready()
	{
		// Asked first: a control with looks may find that it is in a look whose picture was given up, with only its number left.
		return (Unchanged() && picture != 0) || Render();
	}

	// The picture is what the control would draw now.
	private bool Unchanged()
	{
		if (looks != null && !current)
		{
			Adopt();
		}
		if (!current || width != control.Width || height != control.Height || settings != windows)
		{
			return false;
		}
		Outside(out int colour, out Rectangle part);
		if (colour != behind || part != covered)
		{
			return false;
		}
		if (through && (control.Parent != under || (underKept != null && (!underKept.Unchanged() || underKept.Number() != underDrawing))))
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
				// Where its parents are going to be, while a page change is looked at ahead.
				Point place = (foreseen != null) ? foreseen.Where(c).Location : c.Location;
				x -= place.X;
				y -= place.Y;
				part.Intersect(new Rectangle(new Point(x, y), (foreseen != null) ? foreseen.Inside(p) : p.ClientSize));
			}
			Color back = p.BackColor;
			if (back.A == 255)
			{
				colour = back.ToArgb();
				return;
			}
		}
	}

	// A see-through control shows what its parents draw under it, and they draw as they are now. While a page change is
	// looked at ahead its picture can only be made if as much of it lies in them now as will then: a panel that was
	// never shown, say, still has the size it was made with.
	private bool Placed()
	{
		Ahead plan = foreseen;
		if (plan == null || control.BackColor.A == 255)
		{
			return true;
		}
		bool was = through;
		through = true;
		try
		{
			Outside(out int then, out Rectangle part);
			foreseen = null;
			Outside(out int now, out Rectangle real);
			return then == now && part == real;
		}
		finally
		{
			foreseen = plan;
			through = was;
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

	[DllImport("user32")]
	private static extern bool ValidateRect(nint window, nint area);

	// ---- The panels around the pages ------------------------------------------------------------------------

	// A panel that is not kept as a picture, or the window itself: while the picture of the next page is on the window it
	// wipes nothing away when it is told to erase, draws nothing when it is told to draw before the change is over, and
	// takes no pixels along when it moves. Windows has a panel erase at once, in the middle of a page change, for
	// whatever a moved or hidden control uncovered; a label has the panel under it erase the label's place the moment
	// its text is set (it is a Windows STATIC, which draws again inside WM_SETTEXT); and to Windows the page is not
	// there while it is held, so the window would fill its place. The change ends with everything drawn (ShowAll,
	// Settle).
	private sealed class Calm : NativeWindow
	{
		public Calm(Control panel)
		{
			panel.HandleCreated += (object _, EventArgs _) => Take(panel);
			if (panel.IsHandleCreated)
			{
				Take(panel);
			}
		}

		private void Take(Control panel)
		{
			if (Handle != 0)
			{
				ReleaseHandle();
			}
			AssignHandle(panel.Handle);
		}

		protected override void WndProc(ref Message m)
		{
			// WM_ENTERSIZEMOVE, WM_EXITSIZEMOVE
			if (m.Msg is 0x0231 or 0x0232)
			{
				moving = m.Msg == 0x0231;
			}
			if (early != null)
			{
				// WM_PRINTCLIENT too: the other way a control asks for what is under it.
				if (m.Msg is WmEraseBackground or 0x0318)
				{
					m.Result = 1;
					return;
				}
				if (m.Msg == WmPaint && m.WParam == 0)
				{
					ValidateRect(Handle, 0);
					m.Result = 0;
					return;
				}
				if (m.Msg == WmWindowPosChanging)
				{
					NoCopy(m.LParam);
				}
			}
			base.WndProc(ref m);
		}
	}

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Calm> calmed = new();

	// For the panels outside the pages, which stay on the screen through a page change.
	public static void Still(Control panel)
	{
		if (!calmed.TryGetValue(panel, out _))
		{
			calmed.Add(panel, new Calm(panel));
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
			if (m.Msg == WmEraseBackground && early != null)
			{
				// The picture of the next page is on the window: nothing of it is wiped away.
				m.Result = 1;
				return;
			}
			base.WndProc(ref m);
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
		JudgeFrames(found);
		return found;
	}

	private string Judge()
	{
		// Only a picture that would be used as it is.
		if (Handle == 0 || !Unchanged() || (picture == 0 && proof == 0))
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
		Caret(form, seen, plain, w, h);
		// A text box draws its own scroll bars, and Wine draws only a part of one again when text is added to the box
		// (the same with no kept picture in use at all): its border, where they are, is left out.
		Edges(form, form, seen, plain, w, h);
		JudgedWindows++;
		string differs = Different(seen, plain, w);
		return (differs == null) ? null : $"the window {w}x{h}, {differs}{Save(seen, plain, w, h)}";
	}

	// The blinking line in a text box is Windows' own and may be on in one and off in the other.
	private static void Caret(Form form, int[] seen, int[] plain, int w, int h)
	{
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
		read = null;
	}

	// Every picture is made and given back here.
	private static nint NewPicture(int w, int h)
	{
		nint screen = GetDC(0);
		nint bitmap = CreateCompatibleBitmap(screen, w, h);
		ReleaseDC(0, screen);
#if UISTRESS
		if (bitmap != 0)
		{
			System.Threading.Interlocked.Increment(ref alive);
		}
#endif
		return bitmap;
	}

	private static void Free(nint bitmap)
	{
		DeleteObject(bitmap);
#if UISTRESS
		System.Threading.Interlocked.Decrement(ref alive);
#endif
	}

#if UISTRESS
	private static int alive;

	// How many pictures there are in memory: of controls, of their looks and of pages.
	public static int Alive => alive;
#endif

	[ThreadStatic]
	private static int[] read;

	// One number from the pixels of a picture and its size. Never 0.
	private static long NumberOf(nint bitmap, int w, int h)
	{
		// A strip at a time: a whole page would be megabytes.
		int lines = Math.Max(1, Math.Min(h, 65536 / w));
		if (read == null || read.Length < w * lines)
		{
			read = new int[w * lines];
		}
		const ulong Odd = 0x9E3779B97F4A7C15UL;
		ulong sum = Odd ^ (((ulong)(uint)w << 32) | (uint)h);
		BITMAPINFO info = new BITMAPINFO { Size = 40, Width = w, Height = h, Planes = 1, BitCount = 32 };
		nint memory = Memory(0);
		for (int start = 0; start < h; start += lines)
		{
			int n = Math.Min(lines, h - start);
			if (GetDIBits(memory, bitmap, start, n, read, ref info, 0) == 0)
			{
				break;
			}
			int count = w * n;
			ReadOnlySpan<ulong> two = MemoryMarshal.Cast<int, ulong>(read.AsSpan(0, count & ~1));
			foreach (ulong v in two)
			{
				// Without the byte that no drawing sets the same way twice.
				sum = (sum ^ (v & 0x00FFFFFF00FFFFFFUL)) * Odd;
				sum ^= sum >> 32;
			}
			if ((count & 1) != 0)
			{
				sum = (sum ^ (uint)(read[count - 1] & 0xFFFFFF)) * Odd;
				sum ^= sum >> 32;
			}
		}
		return (sum == 0) ? 1 : (long)sum;
	}

	private struct BITMAPINFO
	{
		public int Size, Width, Height;

		public short Planes, BitCount;

		public int Compression, SizeImage, X, Y, Used, Important, Red, Green, Blue;
	}

	[DllImport("gdi32")]
	private static extern int GetDIBits(nint dc, nint bitmap, int start, int lines, [Out] int[] bits, ref BITMAPINFO info, int usage);

	// While the picture of the next page is on the window, a control that is moved must not take along what the screen
	// shows where it was: SWP_NOCOPYBITS in the WINDOWPOS of WM_WINDOWPOSCHANGING.
	internal static void NoCopy(nint position)
	{
		int flags = 2 * IntPtr.Size + 16;
		Marshal.WriteInt32(position, flags, Marshal.ReadInt32(position, flags) | 0x0100);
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

// A control whose every look has a number. Look names all that its drawing shows but its size, its colours, its font and
// whether it is enabled; less than 0: it has no number just now. A look that was drawn before is then known again without
// drawing, and As draws the control in a look it is not in and leaves it as it was. Such a control has a colour of its
// own behind all of it, no controls inside it, and none lying over it.
internal interface ILooks
{
	long Look { get; }

	// How many pictures of looks it is not in are worth their memory. Of the other looks only the numbers are kept, which
	// tell that a picture of the window with the control in it is right.
	int Pictures { get; }

	void As(long look, Action draw);
}

// A panel of ours that is one colour and nothing else, though it is not a plain Panel.
internal interface IPlain
{
}

// A control whose drawing shows things that can change without the control being told. Showing names all of them: a kept
// picture is used only while it says the same.
internal interface IShowing
{
	string Showing();
}
