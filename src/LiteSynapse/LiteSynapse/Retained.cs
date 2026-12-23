using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

// Keeps the finished picture of a control that draws itself. Windows forgets what a control looks like the moment its page
// is hidden, and asks for all of it again when the page comes back: every curve and every word, for a hundred controls. With
// this a control draws only after something about it changed (it was told to Invalidate); otherwise its picture is copied.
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

	// The picture is what the control looks like now.
	private bool current;

	private Retained(Control control)
	{
		this.control = control;
		control.Invalidated += (object _, InvalidateEventArgs _) => current = false;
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

	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Retained> all = new();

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
		// Not the cards: they are quick to draw and big to keep.
		if (c is not Card && all.TryGetValue(c, out Retained r) && !r.current)
		{
			r.Render();
		}
		foreach (Control child in c.Controls)
		{
			Draw(child);
		}
	}

	protected override void WndProc(ref Message m)
	{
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
			if (picture == 0 || w != width || h != height)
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
			if (!same)
			{
				drawing = System.Threading.Interlocked.Increment(ref drawings);
			}
			Message erase = Message.Create(Handle, WmEraseBackground, memory, 0);
			base.WndProc(ref erase);
			Message paint = Message.Create(Handle, WmPaint, memory, 0);
			base.WndProc(ref paint);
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
		int w = area.ClientSize.Width, h = area.ClientSize.Height;
		nint screen = (w > 0 && h > 0) ? GetDCEx(area.Handle, 0, FromCache) : 0;
		if (screen == 0)
		{
			Native.ResumeDrawing(area.Handle);
			return;
		}
		pages.TryGetValue(shown, out Page page);
		HashCode look = new HashCode();
		look.Add(w);
		look.Add(h);
		Look(area, ref look);
		int looks = look.ToHashCode();
		bool same = page != null && page.Looks == looks && page.Width == w && page.Height == h;
		nint memory = CreateCompatibleDC(screen);
		if (page == null || page.Width != w || page.Height != h)
		{
			page?.Forget();
			page = new Page { Picture = CreateCompatibleBitmap(screen, w, h), Width = w, Height = h };
		}
		List<Control> others = page.Others;
		nint before = SelectObject(memory, page.Picture);
		try
		{
			if (!same)
			{
				others.Clear();
				Compose(area, memory, Memory(screen), new Rectangle(0, 0, w, h), Point.Empty, others);
				page.Looks = looks;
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

		public int Looks;

		public long Used;

		public readonly List<Control> Others = new List<Control>();

		public void Forget()
		{
			DeleteObject(Picture);
			Picture = 0;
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

	// Which picture each control has now, where it is, and whether it shows.
	private static void Look(Control c, ref HashCode look)
	{
		if (all.TryGetValue(c, out Retained r))
		{
			if (!r.Unchanged())
			{
				r.Render();
			}
			look.Add(r.drawing);
		}
		else
		{
			look.Add(c.BackColor.ToArgb());
		}
		foreach (Control child in c.Controls)
		{
			if (child.Visible)
			{
				look.Add(child);
				look.Add(child.Bounds);
				Look(child, ref look);
			}
		}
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

	// c with everything in it, at a place in the page; clip is the part of the page it may touch.
	private static void Compose(Control c, nint page, nint from, Rectangle clip, Point at, List<Control> others)
	{
		if (all.TryGetValue(c, out Retained r) && r.Ready())
		{
			nint before = SelectObject(from, r.picture);
			BitBlt(page, clip.X, clip.Y, clip.Width, clip.Height, from, clip.X - at.X, clip.Y - at.Y, SourceCopy);
			SelectObject(from, before);
		}
		else if (c.GetType() == typeof(Panel) || c is FlowLayoutPanel or MacroPage)
		{
			RECT area = new RECT { Left = clip.Left, Top = clip.Top, Right = clip.Right, Bottom = clip.Bottom };
			SetDCBrushColor(page, c.BackColor.R | (c.BackColor.G << 8) | (c.BackColor.B << 16));
			FillRect(page, ref area, GetStockObject(DcBrush));
		}
		else
		{
			others.Add(c);
			return;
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
				Compose(child, page, from, part, place, others);
			}
		}
	}

	private bool Ready()
	{
		return (picture != 0 && Unchanged()) || Render();
	}

	private bool Unchanged()
	{
		return current && width == control.Width && height == control.Height;
	}

	// The page has them now, and keeping them twice is most of the memory. A big one that is asked for on its own is drawn again.
	private static void DropBig(Control c)
	{
		if (all.TryGetValue(c, out Retained r) && r.picture != 0 && r.width * r.height > 20000)
		{
			r.Drop();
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
	// Controls in c whose picture is not what they would draw now.
	public static IEnumerable<string> Stale(Control c)
	{
		if (all.TryGetValue(c, out Retained r) && r.picture != 0 && r.current && r.width == c.Width && r.height == c.Height)
		{
			using Bitmap kept = Image.FromHbitmap(r.picture);
			long number = r.drawing;
			r.current = false;
			if (r.Render())
			{
				using Bitmap now = Image.FromHbitmap(r.picture);
				int different = Different(kept, now);
				if (different == 0)
				{
					r.drawing = number;
				}
				else
				{
					string at = Environment.GetEnvironmentVariable("STALE_DIR");
					if (at != null)
					{
						kept.Save(at + "-kept.png");
						now.Save(at + "-now.png");
					}
					yield return $"{c.GetType().Name} \"{(c.Text.Length > 24 ? c.Text.Substring(0, 24) : c.Text)}\" in {c.Parent?.GetType().Name}, enabled {c.Enabled}, {different} pixels";
				}
			}
		}
		foreach (Control child in c.Controls)
		{
			foreach (string s in Stale(child))
			{
				yield return s;
			}
		}
	}

	private static int Different(Bitmap a, Bitmap b)
	{
		Rectangle all = new Rectangle(Point.Empty, a.Size);
		var x = a.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		var y = b.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
		int n = 0;
		for (int i = 0; i < a.Width * a.Height; i++)
		{
			n += ((Marshal.ReadInt32(x.Scan0, i * 4) ^ Marshal.ReadInt32(y.Scan0, i * 4)) & 0xFFFFFF) != 0 ? 1 : 0;
		}
		a.UnlockBits(x);
		b.UnlockBits(y);
		return n;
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
