using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LiteSynapse;

// Random use of the real window, for the build container only (tests/UiStress/README.md). Not in the released exe.
// It presses APPLY and everything else, so never run it on a PC that is in use.
internal static class UiStress
{
	[DllImport("user32")]
	private static extern bool RedrawWindow(nint h, nint area, nint region, uint flags);

	[DllImport("user32")]
	private static extern bool PostMessage(nint h, int msg, nint w, nint l);

	[DllImport("user32", EntryPoint = "SendMessageW")]
	private static extern nint SendMessage(nint h, int msg, nint w, nint l);

	[DllImport("gdi32")]
	private static extern uint GetObjectType(nint h);

	// Wine does not implement GetGuiResources, but accepts a handle without its generation part: count them all.
	private static int GdiObjects()
	{
		int n = 0;
		for (int i = 1; i < 65536; i++)
		{
			if (GetObjectType(i) != 0)
			{
				n++;
			}
		}
		return n;
	}

	private static long ResidentMb()
	{
		using Process p = Process.GetCurrentProcess();
		return p.WorkingSet64 / 1048576;
	}

	private delegate bool EnumProc(nint h, nint l);

	[DllImport("user32")]
	private static extern bool EnumWindows(EnumProc p, nint l);

	[DllImport("user32")]
	private static extern uint GetWindowThreadProcessId(nint h, out uint pid);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint h, System.Text.StringBuilder s, int max);

	[DllImport("user32")]
	private static extern bool IsWindowVisible(nint h);

	[DllImport("user32", CharSet = CharSet.Unicode)]
	private static extern int GetWindowText(nint h, System.Text.StringBuilder s, int max);

	// These start another program.
	private static readonly string[] Skip = { "OPEN CONFIG FOLDER", "Open Windows Mouse Properties", "DISPLAY SETTINGS" };

	private static Random rnd;

	private static readonly Random boxRnd = new Random(1);

	private static readonly Dictionary<string, int> problems = new Dictionary<string, int>();

	private static readonly Dictionary<string, List<double>> times = new Dictionary<string, List<double>>();

	private static readonly Dictionary<string, int> boxes = new Dictionary<string, int>();

	private static string where = "";

	private static int menuPicks;

	private static void Problem(string text)
	{
		lock (problems)
		{
			problems.TryGetValue(text, out int n);
			problems[text] = n + 1;
			if (n == 0)
			{
				Console.WriteLine("PROBLEM " + text);
				if (trail.Count > 0)
				{
					Console.WriteLine("   the actions before it, oldest first: " + string.Join(" > ", trail));
				}
			}
		}
	}

	// The last actions with the page and the size of the window after each: printed with a problem, to find it again.
	private static readonly Queue<string> trail = new Queue<string>();

	private static void Trail(string after, MainForm m)
	{
		lock (problems)
		{
			trail.Enqueue($"{Short(after)} [{(m == null ? "no window" : PageName(m) + " " + m.ClientSize.Width + "x" + m.ClientSize.Height)}]");
			while (trail.Count > 8)
			{
				trail.Dequeue();
			}
		}
	}

	private static void Time(string what, double ms)
	{
		if (!times.TryGetValue(what, out List<double> l))
		{
			times[what] = l = new List<double>();
		}
		l.Add(ms);
	}

	// Native menus do not work in the container: an opening menu presses one of its items instead.
	internal static ContextMenuStrip Watch(ContextMenuStrip menu)
	{
		menu.Opening += (object _, System.ComponentModel.CancelEventArgs e) =>
		{
			e.Cancel = true;
			List<ToolStripItem> items = new List<ToolStripItem>();
			void Add(ToolStripItemCollection c)
			{
				foreach (ToolStripItem i in c)
				{
					if (i is ToolStripMenuItem m && m.DropDownItems.Count > 0)
					{
						Add(m.DropDownItems);
					}
					else if (i is ToolStripMenuItem && i.Enabled)
					{
						items.Add(i);
					}
				}
			}
			Add(menu.Items);
			if (items.Count == 0)
			{
				return;
			}
			ToolStripItem pick = items[rnd.Next(items.Count)];
			menuPicks++;
			where += " > menu \"" + pick.Text + "\"";
			// A real menu closes when anything else is clicked, so its item never runs on another page.
			Form f = TopForm();
			string page = f == null ? "" : PageName(f);
			UiHost.Post(() =>
			{
				if (TopForm() is Form now && PageName(now) == page)
				{
					pick.PerformClick();
				}
			});
		};
		return menu;
	}

	// Runs on the window's thread and waits. A long wait is a frozen window.
	private static bool OnUi(string what, Action a)
	{
		using ManualResetEventSlim done = new ManualResetEventSlim();
		Exception err = null;
		Stopwatch sw = Stopwatch.StartNew();
		UiHost.Post(() =>
		{
			done.Set();
			try
			{
				a();
			}
			catch (Exception ex)
			{
				err = ex;
			}
		});
		if (!done.Wait(20000))
		{
			Problem("the window did not answer for 20 s after: " + where);
			return false;
		}
		// Opening or closing a window or a dialog takes Wine about two seconds, whatever the app does.
		if (sw.ElapsedMilliseconds > 3500)
		{
			Problem($"the window was busy for over 3.5 s after: {Short(where)}");
		}
		Thread.Sleep(6);
		if (err != null)
		{
			Problem(what + ": " + err.GetType().Name + " " + err.Message);
		}
		return true;
	}

	private static string Short(string s)
	{
		return s.Length > 160 ? s.Substring(0, 160) : s;
	}

	private static string Name(Control c)
	{
		string t = (c.Text ?? "").Replace("\r", " ").Replace("\n", " ");
		return c.GetType().Name + (t.Length > 0 ? " \"" + (t.Length > 44 ? t.Substring(0, 44) + "…" : t) + "\"" : "");
	}

	private static Form TopForm()
	{
		return Application.OpenForms.Cast<Form>().LastOrDefault((Form f) => f.Visible && f.Enabled && f.CanFocus)
			?? Application.OpenForms.Cast<Form>().LastOrDefault((Form f) => f.Visible);
	}

	private static IEnumerable<Control> All(Control root)
	{
		foreach (Control c in root.Controls)
		{
			if (!c.Visible)
			{
				continue;
			}
			yield return c;
			foreach (Control d in All(c))
			{
				yield return d;
			}
		}
	}

	private static string PageName(Form f)
	{
		Control top = All(f).FirstOrDefault((Control c) => c is TopTabs);
		return f is MainForm && top is TopTabs t ? "page " + t.Selected : f.GetType().Name + " " + f.Text;
	}

	private static void Look(Form f)
	{
		if (f.WindowState == FormWindowState.Minimized)
		{
			return;
		}
		string page = PageName(f);
		if (AppIcon.Check(f) is string icon)
		{
			Problem($"[{page}] {icon} (window \"{f.Text}\")");
		}
		foreach (Control parent in All(f).Append(f).ToList())
		{
			List<Control> kids = parent.Controls.Cast<Control>().Where((Control c) => c.Visible && c.Width > 1 && c.Height > 1).ToList();
			bool scrolls = parent is ScrollableControl { AutoScroll: true };
			foreach (Control c in kids)
			{
				if (!scrolls && c.Dock == DockStyle.None && c is not Panel && parent.ClientSize.Width > 0
					&& (c.Right > parent.ClientSize.Width + 2 || c.Bottom > parent.ClientSize.Height + 2 || c.Left < -2 || c.Top < -2))
				{
					Problem($"[{page}] cut off by its parent: {Name(c)} in {parent.GetType().Name}");
				}
				if (c is Label { AutoSize: false } l && l.Text.Length > 0)
				{
					int h = TextRenderer.MeasureText(l.Text, l.Font, new Size(Math.Max(1, l.ClientSize.Width - l.Padding.Horizontal), int.MaxValue),
						TextFormatFlags.WordBreak).Height;
					if (!l.AutoEllipsis && h > l.ClientSize.Height - l.Padding.Vertical + 3)
					{
						Problem($"[{page}] text does not fit: {Name(l)}");
					}
				}
				if (c is PillButton or ChoiceButton && c.Text.Length > 0
					&& TextRenderer.MeasureText(c.Text, c.Font).Width > c.Width + 4)
				{
					Problem($"[{page}] text does not fit: {Name(c)}");
				}
			}
			for (int i = 0; i < kids.Count; i++)
			{
				for (int j = i + 1; j < kids.Count; j++)
				{
					Control a = kids[i];
					Control b = kids[j];
					// Panels lie over the page on purpose.
					if (a is Panel || b is Panel || a is ScrollBar || b is ScrollBar || a.Dock != DockStyle.None || b.Dock != DockStyle.None
						|| a is AssignPanel || b is AssignPanel)
					{
						continue;
					}
					Rectangle o = Rectangle.Intersect(a.Bounds, b.Bounds);
					if (o.Width > 3 && o.Height > 3)
					{
						Problem($"[{page}] overlap {o.Width}x{o.Height}: {Name(a)} and {Name(b)}");
					}
				}
			}
		}
	}

	private static Control Focused(Form f)
	{
		Control c = f;
		while (c is ContainerControl k && k.ActiveControl != null)
		{
			c = k.ActiveControl;
		}
		return c;
	}

	private static readonly Keys[] keys =
	{
		Keys.Tab, Keys.Tab, Keys.Tab, Keys.Tab, Keys.Up, Keys.Down, Keys.Down, Keys.Left, Keys.Right, Keys.Enter, Keys.Space, Keys.Escape,
		Keys.Home, Keys.End, Keys.PageDown, Keys.PageUp, Keys.Delete, Keys.Back, Keys.A, Keys.D5, Keys.F2, Keys.OemMinus
	};

	// The top tabs by number; 4 is not one (see TabOrder).
	private static readonly int[] pages = { 0, 1, 2, 3, 5, 6 };

	private static void Step(Service svc)
	{
		Step(svc, rnd.Next(100));
	}

	private static void Step(Service svc, int kind)
	{
		Retained.From = "";
		if (kind < 4)
		{
			// What the background service does while the window is open.
			string p = svc.Store.Mouse.Count > 0 ? svc.Store.Mouse[rnd.Next(svc.Store.Mouse.Count)].Name : "";
			where = "a game switches to " + p;
			svc.ApplyNames(p, inGame: rnd.Next(4) == 0);
			return;
		}
		OnUi("action", () =>
		{
			Form f = TopForm();
			if (f == null)
			{
				return;
			}
			if (!f.CanFocus)
			{
				// A question is open: only the tray can still reach the window.
				where = "tray opens a page during a question";
				if (kind < 16)
				{
					UiHost.ShowWindow(svc, pages[rnd.Next(pages.Length)], rnd.Next(5));
				}
				return;
			}
			if (f is MainForm m && kind < 16)
			{
				int page = pages[rnd.Next(pages.Length)];
				int tab = rnd.Next(5);
				where = $"open page {page} tab {tab}";
				Stopwatch sw = Stopwatch.StartNew();
				m.Goto(page, tab);
				double built = sw.Elapsed.TotalMilliseconds;
				m.Refresh();
				Time($"page {page}: open", built);
				Time($"page {page}: draw", sw.Elapsed.TotalMilliseconds - built);
				return;
			}
			if (f is MainForm && kind < 22)
			{
				int what = rnd.Next(6);
				where = "resize " + what;
				Rectangle area = Screen.FromControl(f).WorkingArea;
				if (what == 0)
				{
					f.WindowState = FormWindowState.Maximized;
				}
				else if (what == 1)
				{
					f.WindowState = FormWindowState.Minimized;
					f.WindowState = FormWindowState.Normal;
				}
				else
				{
					f.WindowState = FormWindowState.Normal;
					f.Size = new Size(rnd.Next(f.MinimumSize.Width, area.Width), rnd.Next(f.MinimumSize.Height, area.Height));
				}
				return;
			}
			if (kind < 50)
			{
				Control t = Focused(f);
				Keys k = keys[rnd.Next(keys.Length)];
				where = $"key {k} on {Name(t)}, {PageName(f)}";
				if (Skip.Contains(t.Text) && k is Keys.Enter or Keys.Space && Skip.Contains(t.Text))
				{
					return;
				}
				PostMessage(t.Handle, 0x100, (nint)(int)k, 1);
				PostMessage(t.Handle, 0x101, (nint)(int)k, unchecked((nint)0xC0000001));
				return;
			}
			if (f is MainForm w && kind >= 80)
			{
				Control on, other = null;
				Point p;
				if (kind == 80)
				{
					// The switch in Settings, wherever the window is.
					on = w.FastSwitch;
					p = new Point(on.Width / 2, on.Height / 2);
					where = "click on the fast pages switch";
				}
				else
				{
					bool pill = w.Pills.Visible && w.Pills.Items.Length > 1 && rnd.Next(2) == 0;
					int to = pill ? rnd.Next(w.Pills.Items.Length) : pages[rnd.Next(pages.Length)];
					// Mostly as after a moment's rest, when the pictures for the next click are made.
					bool rested = rnd.Next(4) > 0;
					if (rested)
					{
						w.AheadNow();
					}
					on = pill ? w.Pills : w.Tabs;
					other = pill ? w.Tabs : w.Pills;
					p = pill ? w.Pills.Middle(to) : w.Tabs.Middle(to);
					where = $"click on {(pill ? "pill" : "tab")} {to}{(rested ? " after a rest" : "")}, {PageName(f)}";
					Retained.From = rested ? "click after a rest" : "click at once";
				}
				nint spot = (nint)((p.Y << 16) | (p.X & 0xFFFF));
				// The mouse is where the click is; it left the other row to get there.
				Cursor.Position = on.PointToScreen(p);
				if (other != null && other.IsHandleCreated)
				{
					PostMessage(other.Handle, 0x02A3, 0, 0);
				}
				PostMessage(on.Handle, 0x200, 0, spot);
				PostMessage(on.Handle, 0x201, 1, spot);
				PostMessage(on.Handle, 0x202, 0, spot);
				return;
			}
			List<Control> hit = All(f).Where((Control c) => c.Enabled && c.Width > 4 && c.Height > 4 && c is not Label && !Skip.Contains(c.Text)).ToList();
			if (hit.Count == 0)
			{
				return;
			}
			// Real controls more often than the panels around them.
			List<Control> leaf = hit.Where((Control c) => c.Controls.Count == 0).ToList();
			Control target = (leaf.Count > 0 && rnd.Next(10) > 0) ? leaf[rnd.Next(leaf.Count)] : hit[rnd.Next(hit.Count)];
			int x = rnd.Next(target.ClientSize.Width);
			int y = rnd.Next(target.ClientSize.Height);
			nint at = (nint)((y << 16) | (x & 0xFFFF));
			if (kind < 56)
			{
				where = $"wheel on {Name(target)}, {PageName(f)}";
				Point s = target.PointToScreen(new Point(x, y));
				PostMessage(target.Handle, 0x20A, (nint)((rnd.Next(2) == 0 ? -120 : 120) << 16), (nint)((s.Y << 16) | (s.X & 0xFFFF)));
				return;
			}
			where = $"click {Name(target)} at {x},{y}, {PageName(f)}";
			PostMessage(target.Handle, 0x200, 0, at);
			PostMessage(target.Handle, 0x201, 1, at);
			if (kind < 62)
			{
				// Drag.
				nint to = (nint)((rnd.Next(target.ClientSize.Height) << 16) | (rnd.Next(target.ClientSize.Width) & 0xFFFF));
				PostMessage(target.Handle, 0x200, 1, to);
				PostMessage(target.Handle, 0x202, 0, to);
			}
			else
			{
				PostMessage(target.Handle, 0x202, 0, at);
				if (kind < 68)
				{
					PostMessage(target.Handle, 0x203, 1, at);
					PostMessage(target.Handle, 0x202, 0, at);
				}
			}
		});
		if (kind % 3 == 0)
		{
			OnUi("look", () =>
			{
				Form f = TopForm();
				if (f != null)
				{
					Look(f);
				}
			});
		}
	}

	// Answers message boxes and closes file and color dialogs, which are native windows.
	private static void Answer()
	{
		uint me = (uint)Environment.ProcessId;
		while (true)
		{
			EnumWindows((nint h, nint _) =>
			{
				GetWindowThreadProcessId(h, out uint pid);
				System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
				GetClassName(h, cls, 64);
				if (pid == me && cls.ToString() == "#32770" && IsWindowVisible(h))
				{
					System.Text.StringBuilder title = new System.Text.StringBuilder(128);
					GetWindowText(h, title, 128);
					lock (boxes)
					{
						boxes.TryGetValue(title.ToString(), out int n);
						boxes[title.ToString()] = n + 1;
					}
					if (title.ToString() == "LiteSynapse")
					{
						int[] ids = { 1, 6, 7, 2 };
						PostMessage(h, 0x111, ids[boxRnd.Next(ids.Length)], 0);
					}
					else
					{
						PostMessage(h, 0x111, 2, 0);
					}
				}
				return true;
			}, 0);
			Thread.Sleep(25);
		}
	}

	// How long each page takes to open and draw, on its own: the first time, and the middle of the next ones.
	// option: "off" turns the fast pages off first; "judge" holds every picture shown first against the window (slow:
	// its times are not for reading); "trust" uses the prints of what Windows draws without having seen them match the
	// screen, which the app never does (Wine prints no scroll bars at all); "trustjudge" both; "quick" clicks every
	// 80 ms from the third round on, as someone flicking through the tabs does, and counts those clicks apart.
	// Wine has no Task Scheduler. The app asks it whether it starts with Windows each time the Settings page shows,
	// until it gets an answer: under Wine that is every time, on the window's thread in the middle of the page change,
	// with a line in the log each time (which the log box on that page then shows) and, while the call runs, one black
	// pixel drawn at the corner of the title row. Windows answers once, off that thread, when the app starts. So the
	// app is told the answer here, as Windows would have told it.
	private static void NoTaskScheduler()
	{
		typeof(Service).GetField("startupState", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, 0);
	}

	// The window open and left alone: once the pictures for the next click are made, nothing may wake it up any more.
	// Then every page once, each left alone again, and the window closed: nothing of the pictures may be left.
	private static int Idle(Service svc)
	{
		Console.WriteLine($"before the window: {GdiObjects()} GDI objects, pictures {Retained.Alive}");
		UiHost.ShowWindow(svc, 0, 0);
		Thread.Sleep(1500);
		Quiet(20000);
		Watch("window open, 10 s");
		foreach ((int page, int tab) in new[] { (1, 0), (2, 0), (3, 0), (3, 3), (5, 0), (6, 0), (0, 0) })
		{
			OnUi("idle walk", () => Application.OpenForms.OfType<MainForm>().First().Goto(page, tab));
			Thread.Sleep(1500);
			Quiet(20000);
			Watch($"page {page}.{tab}, 4 s", 40);
		}
		OnUi("left", () => Console.WriteLine($"in memory with the window open: {Retained.Left()}; {GdiObjects()} GDI objects"));
		// A linked game comes to the front while the window stays open: no page picture may stay, none may be made,
		// and a page change goes today's way.
		svc.ApplyNames(svc.ActiveMouse, inGame: true);
		Thread.Sleep(1000);
		OnUi("left", () => Console.WriteLine($"a game in front, 1 s later: {Retained.Left()}"));
		Watch("a game in front, 4 s", 40);
		foreach ((int page, int tab) in new[] { (1, 0), (3, 0), (5, 0), (0, 0) })
		{
			bool early = false;
			string why = "";
			OnUi("game walk", () =>
			{
				long before = Retained.Earlies;
				Application.OpenForms.OfType<MainForm>().First().Goto(page, tab);
				early = Retained.Earlies > before;
				why = Retained.Why;
			});
			Thread.Sleep(700);
			OnUi("left", () => Console.WriteLine($"a game in front, to page {page}.{tab}: {(early ? "PICTURE FIRST" : "no picture first (" + why + ")")}; {Retained.Left()}"));
		}
		Watch("a game in front, after the page changes, 4 s", 40);
		svc.ApplyNames(svc.ActiveMouse, inGame: false);
		Thread.Sleep(1500);
		Quiet(20000);
		OnUi("left", () => Console.WriteLine($"the game left: {Retained.Left()}"));
		OnUi("close", () => Application.OpenForms.OfType<MainForm>().First().Close());
		Thread.Sleep(4000);
		GC.Collect();
		GC.WaitForPendingFinalizers();
		OnUi("left", () => Console.WriteLine($"after the window closed: {Retained.Left()}; pictures {Retained.Alive}; {GdiObjects()} GDI objects"));
		return 0;

		static void Watch(string what, int samples = 100)
		{
			int awake = 0;
			long made = Retained.Drawings;
			for (int i = 0; i < samples; i++)
			{
				Thread.Sleep(100);
				OnUi("watch", () => awake += Application.OpenForms.OfType<MainForm>().First().AheadIdle ? 0 : 1);
			}
			Console.WriteLine($"{what}: the timer that makes pictures ahead was running in {awake} of {samples} looks; drawings made meanwhile: {Retained.Drawings - made}");
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MouseInput
	{
		public int Dx, Dy;

		public uint Data, Flags, Time;

		public nint Extra;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Input
	{
		public uint Type;

		public MouseInput Mouse;
	}

	[DllImport("user32")]
	private static extern uint SendInput(uint count, Input[] inputs, int size);

	[DllImport("user32")]
	private static extern bool SetCursorPos(int x, int y);

	[DllImport("user32")]
	private static extern nint WindowFromPoint(Point p);

	// A click of the left button where the mouse is, as Windows gets it from a mouse: it goes to whatever window is
	// under the mouse when the window's thread takes it from its queue.
	private static void RealClick(Point at)
	{
		SetCursorPos(at.X, at.Y);
		Input[] both = new Input[2];
		both[0].Mouse.Flags = 0x0002;
		both[1].Mouse.Flags = 0x0004;
		SendInput(2, both, Marshal.SizeOf<Input>());
	}

	private sealed class Followed : IMessageFilter
	{
		public readonly List<nint> Down = new List<nint>();

		public nint Tabs, Pills;

		public bool PreFilterMessage(ref Message m)
		{
			if (m.Msg is 0x0201 or 0x0202 or 0x0203)
			{
				if (m.Msg != 0x0202)
				{
					Down.Add(m.HWnd);
				}
				// A click on the page itself is only looked at: it changes nothing there.
				return m.HWnd != Tabs && m.HWnd != Pills;
			}
			return false;
		}
	}

	// A click on a tab, and 5 to 30 ms later a click where a control of the page it leads to is going to be: the second
	// click has to reach that control, whatever the window shows in between.
	public static int Follow(int seed, int times, string option)
	{
		Service svc = new Service { DryRun = true };
		NoTaskScheduler();
		if (option == "off")
		{
			UiPrefs prefs = UiPrefs.Load();
			prefs.FastPages = false;
			prefs.Save();
		}
		Retained.NoFirst = option == "nofirst";
		rnd = new Random(seed);
		UiHost.ShowWindow(svc, 0, 0);
		Thread.Sleep(1500);
		Quiet(20000);
		Followed seen = new Followed();
		int right = 0, lost = 0, old = 0, elsewhere = 0, first = 0, done = 0, skipped = 0;
		void Go(int tab)
		{
			OnUi("follow: go", () =>
			{
				MainForm m = Application.OpenForms.OfType<MainForm>().First();
				Point p = m.Tabs.Middle(tab);
				nint spot = (nint)((p.Y << 16) | (p.X & 0xFFFF));
				Cursor.Position = m.Tabs.PointToScreen(p);
				PostMessage(m.Tabs.Handle, 0x200, 0, spot);
				PostMessage(m.Tabs.Handle, 0x201, 1, spot);
				PostMessage(m.Tabs.Handle, 0x202, 0, spot);
			});
		}
		for (int i = 0; i < times; i++)
		{
			int to = pages[rnd.Next(pages.Length)];
			int from = pages.Where((int p) => p != to).ElementAt(rnd.Next(pages.Length - 1));
			Go(to);
			Thread.Sleep(700);
			Quiet(8000);
			Point target = Point.Empty, tab = Point.Empty;
			nint control = 0;
			string name = "";
			OnUi("follow: pick", () =>
			{
				MainForm m = Application.OpenForms.OfType<MainForm>().First();
				List<Control> can = All(m).Where((Control c) => c.Enabled && c.Controls.Count == 0 && c.IsHandleCreated && c.Width > 8 && c.Height > 8
					&& c is not TopTabs && c is not PillTabs && c.PointToScreen(Point.Empty).Y > m.Tabs.PointToScreen(Point.Empty).Y + m.Tabs.Height + 60
					&& WindowFromPoint(c.PointToScreen(new Point(c.Width / 2, c.Height / 2))) == c.Handle).ToList();
				if (can.Count > 0)
				{
					Control c = can[rnd.Next(can.Count)];
					target = c.PointToScreen(new Point(c.Width / 2, c.Height / 2));
					control = c.Handle;
					name = Name(c) + " in " + c.Parent?.GetType().Name;
				}
			});
			Go(from);
			Thread.Sleep(600 + rnd.Next(900));
			Quiet(8000);
			if (control == 0)
			{
				skipped++;
				continue;
			}
			long before = 0;
			nint leaving = 0;
			OnUi("follow: ready", () =>
			{
				MainForm m = Application.OpenForms.OfType<MainForm>().First();
				seen.Tabs = m.Tabs.Handle;
				seen.Pills = m.Pills.IsHandleCreated ? m.Pills.Handle : 0;
				seen.Down.Clear();
				Application.AddMessageFilter(seen);
				before = Retained.Earlies;
				tab = m.Tabs.PointToScreen(m.Tabs.Middle(to));
				leaving = WindowFromPoint(target);
			});
			int wait = 5 + rnd.Next(26);
			RealClick(tab);
			Stopwatch sw = Stopwatch.StartNew();
			while (sw.Elapsed.TotalMilliseconds < wait)
			{
				Thread.SpinWait(50);
			}
			RealClick(target);
			Thread.Sleep(500);
			OnUi("follow: look", () =>
			{
				MainForm m = Application.OpenForms.OfType<MainForm>().First();
				Application.RemoveMessageFilter(seen);
				bool early = Retained.Earlies > before;
				List<nint> page = seen.Down.Where((nint h) => h != seen.Tabs && h != seen.Pills).ToList();
				nint now = WindowFromPoint(target);
				string how;
				if (m.Tabs.Selected != to)
				{
					how = "the tab click did not change the page";
					skipped++;
				}
				else
				{
					done++;
					first += early ? 1 : 0;
					if (page.Count == 0)
					{
						how = "LOST";
						lost++;
					}
					else if (page[0] == now && now == control)
					{
						how = "reached the control";
						right++;
					}
					else if (page[0] == now)
					{
						how = "reached what is there now, which is not what was there before: " + Name(Control.FromHandle(now));
						right++;
					}
					else if (page[0] == leaving && leaving != now)
					{
						how = "WENT TO THE OLD PAGE: " + Name(Control.FromHandle(page[0]));
						old++;
					}
					else
					{
						how = "WENT ELSEWHERE: " + (Control.FromHandle(page[0]) is Control c ? Name(c) : "no control");
						elsewhere++;
					}
				}
				Console.WriteLine($"{from} to {to}, second click after {wait} ms on {name}: {(early ? "picture first" : "no picture first")}, {how}");
			});
		}
		Console.WriteLine($"{done} tab clicks followed by a click 5 to 30 ms later ({(option.Length > 0 ? option : "normal")}): the picture came first on {first}; the second click reached the control {right} times, was lost {lost} times, went to the old page {old} times, went elsewhere {elsewhere} times; {skipped} skipped");
		OnUi("close", () => Application.OpenForms.OfType<MainForm>().First().Close());
		Thread.Sleep(2500);
		return (lost + old + elsewhere > 0) ? 1 : 0;
	}

	[DllImport("gdi32", EntryPoint = "GetObjectW")]
	private static extern int GetObject(nint h, int size, byte[] into);

	private static readonly List<List<WeakReference>> closedWindows = new List<List<WeakReference>>();

	private static readonly Dictionary<int, string> fontsLeft = new Dictionary<int, string>();

	private static Dictionary<int, string> FontsNow()
	{
		Dictionary<int, string> found = new Dictionary<int, string>();
		byte[] about = new byte[128];
		for (int i = 1; i < 65536; i++)
		{
			if (GetObjectType(i) == 6)
			{
				Array.Clear(about);
				GetObject(i, about.Length, about);
				found[i] = $"{System.Text.Encoding.Unicode.GetString(about, 28, 64).Split('\0')[0]} {BitConverter.ToInt32(about, 0)} weight {BitConverter.ToInt32(about, 16)} quality {about[26]}";
			}
		}
		return found;
	}

	// Opens and closes the window in one process and counts what stays: GDI objects by kind, fonts that outlive two
	// windows, and controls of a closed window the memory still holds. "only" names the pages to click ("2.0,5.0");
	// the window closes on the last of them.
	public static int Gdi(int times, string only = "")
	{
		Service svc = new Service { DryRun = true };
		Console.WriteLine($"GDI objects before the first window: {GdiObjects()}");
		for (int n = 0; n < times; n++)
		{
			Dictionary<int, string> before = FontsNow();
			UiHost.ShowWindow(svc, 0, 0);
			Thread.Sleep(2500);
			foreach ((int page, int tab) in new[] { (1, 0), (2, 0), (3, 0), (3, 1), (3, 2), (3, 3), (5, 0), (6, 0), (6, 1), (0, 0), (3, 0), (1, 0), (5, 0), (0, 0) })
			{
				if (only.Length > 0 && !only.Split(',').Contains(page + "." + tab))
				{
					continue;
				}
				OnUi("gdi", () => Application.OpenForms.OfType<MainForm>().First().Goto(page, tab));
				Thread.Sleep(150);
			}
			Thread.Sleep(1500);
			int open = GdiObjects();
			List<WeakReference> controls = new List<WeakReference>();
			OnUi("gdi controls", () =>
			{
				void Walk(Control c)
				{
					controls.Add(new WeakReference(c));
					foreach (Control child in c.Controls)
					{
						Walk(child);
					}
				}
				Walk(Application.OpenForms.OfType<MainForm>().First());
			});
			closedWindows.Add(controls);
			OnUi("gdi close", () => Application.OpenForms.OfType<MainForm>().First().Close());
			Thread.Sleep(3500);
			int closed = GdiObjects();
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			Thread.Sleep(300);
			Console.WriteLine($"window {n + 1}: GDI objects with the window open {open}, after it closed {closed}, after the memory was tidied {GdiObjects()}, pictures left {Retained.Alive}");
			List<int> kinds = new List<int>();
			for (int i = 1; i < 65536; i++)
			{
				uint type = GetObjectType(i);
				if (type != 0)
				{
					kinds.Add((int)type);
				}
			}
			Console.WriteLine("   by kind (1 pen, 2 brush, 3 drawing context, 6 font, 7 bitmap, 8 region): " + string.Join(", ", kinds.GroupBy(k => k).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}")));
			Console.WriteLine("   controls of closed windows still in memory: " + string.Join(", ", Enumerable.Range(0, closedWindows.Count)
				.Select(w => (w, closedWindows[w].Count(c => c.IsAlive))).Where(x => x.Item2 > 0).Select(x => $"window {x.w + 1}: {x.Item2} of {closedWindows[x.w].Count}").DefaultIfEmpty("none")));
			Dictionary<int, string> now = FontsNow();
			foreach (int gone in fontsLeft.Keys.Where(h => !now.ContainsKey(h)).ToList())
			{
				fontsLeft.Remove(gone);
			}
			Console.WriteLine("   fonts of earlier windows still there: " + string.Join("; ", fontsLeft.Values.GroupBy(v => v).Select(g => $"{g.Count()}x {g.Key}").DefaultIfEmpty("none")));
			foreach (KeyValuePair<int, string> font in now)
			{
				if (n > 0 && !before.ContainsKey(font.Key))
				{
					fontsLeft[font.Key] = font.Value;
				}
			}
		}
		return 0;
	}

	public static int Bench(int times, string option = "")
	{
		Service svc = new Service { DryRun = true };
		NoTaskScheduler();
		if (option == "off")
		{
			UiPrefs prefs = UiPrefs.Load();
			prefs.FastPages = false;
			prefs.Save();
		}
		if (option == "idle")
		{
			return Idle(svc);
		}
		Retained.TrustAll = option is "trust" or "trustjudge";
		Retained.NoFirst = option == "nofirst";
		Retained.Judging = option is "judge" or "trustjudge";
		// The whole window, from nothing to painted: the first is what a click on the tray icon costs after sign-in.
		for (int n = 0; n < times; n++)
		{
			UiHost.ShowWindow(svc);
			OnUi("open", () => Application.OpenForms.OfType<MainForm>().First().Close());
			Thread.Sleep(300);
			OpenOnce(svc, n);
			Thread.Sleep(300);
		}
		UiHost.ShowWindow(svc, 0, 0);
		// The pages are made ready while nobody touches the mouse: "first" is what a person gets after that.
		Thread.Sleep(5000);
		Dictionary<string, List<double>> go = new Dictionary<string, List<double>>();
		Dictionary<string, List<double>> paint = new Dictionary<string, List<double>>();
		Dictionary<string, List<double>> all = new Dictionary<string, List<double>>();
		Dictionary<string, List<double>> drawn = new Dictionary<string, List<double>>();
		for (int n = 0; n < times; n++)
		{
			foreach ((int page, int tab) in new[] { (0, 0), (1, 0), (2, 0), (3, 0), (3, 1), (3, 2), (3, 3), (5, 0), (6, 0), (6, 1) })
			{
				OnUi("bench", () =>
				{
					MainForm m = Application.OpenForms.OfType<MainForm>().First();
					long drawings = Retained.Drawings;
					Stopwatch sw = Stopwatch.StartNew();
					m.Goto(page, tab);
					double went = sw.Elapsed.TotalMilliseconds;
					// Everything that still has to be drawn, now: RDW_UPDATENOW | RDW_ALLCHILDREN.
					RedrawWindow(m.Handle, 0, 0, 0x0100 | 0x0080);
					string key = page + "." + tab;
					if (!drawn.ContainsKey(key))
					{
						drawn[key] = new List<double>();
					}
					drawn[key].Add(Retained.Drawings - drawings);
					if (!go.ContainsKey(key))
					{
						go[key] = new List<double>();
					}
					go[key].Add(went);
					if (!all.ContainsKey(key))
					{
						all[key] = new List<double>();
					}
					all[key].Add(sw.Elapsed.TotalMilliseconds);
					sw.Restart();
					m.Refresh();
					if (!paint.ContainsKey(key))
					{
						paint[key] = new List<double>();
					}
					paint[key].Add(sw.Elapsed.TotalMilliseconds);
				});
				Thread.Sleep(60);
			}
		}
		foreach (KeyValuePair<string, List<double>> t in all)
		{
			Console.WriteLine($"page {t.Key}  first {t.Value[0],7:0.0} ms   then {Later(t.Value),6:0.0} ms   (switch {Later(go[t.Key]),6:0.0}, first {go[t.Key][0],6:0.0})   repaint {paint[t.Key].OrderBy((double d) => d).ElementAt(paint[t.Key].Count / 2),6:0.0} ms   drawn again {Later(drawn[t.Key]),3:0}");
		}
		OnUi("corrections", () =>
		{
			if (Retained.Corrections > 0)
			{
				Console.WriteLine($"corrected in the first window: {Retained.Corrections}: " + string.Join(" | ", Retained.Stale().Where((string f) => f.Contains("shown ahead"))));
			}
		});
		Clicks(svc, times, Retained.Judging, option == "quick");
		Console.WriteLine($"changes of Windows' settings seen: {Retained.Settings}");
		OnUi("scaling", () => Console.WriteLine($"scaling {Application.OpenForms.OfType<MainForm>().First().DeviceDpi * 100 / 96} %"));
		OnUi("windows", () => Console.WriteLine("controls on the games page: " + Count(Application.OpenForms.OfType<MainForm>().First())));
		return 0;

		int Count(MainForm m)
		{
			m.Goto(2, 0);
			return All(m).Count();
		}

		// The middle of all visits but the first; of one visit, that one.
		static double Later(List<double> visits)
		{
			List<double> later = visits.Skip(visits.Count > 1 ? 1 : 0).OrderBy((double d) => d).ToList();
			return later[later.Count / 2];
		}
	}

	// The same pages by clicks on the tabs and the pills, in a window opened afresh. For each: how long from the click
	// until the picture of the page was on the window (until everything was drawn, when no picture went ahead), and
	// until nothing was left to draw. Between two clicks the window is left alone as a person reading the page leaves
	// it, until the pictures for the next click are made (at most three seconds).
	private static void Clicks(Service svc, int times, bool judge, bool quick)
	{
		List<double> quickPicture = new List<double>(), quickReady = new List<double>();
		int quickAhead = 0;
		OnUi("close", () => Application.OpenForms.OfType<MainForm>().First().Close());
		Thread.Sleep(2500);
		UiHost.ShowWindow(svc, 0, 0);
		Thread.Sleep(1500);
		Quiet(15000);
		Dictionary<string, List<double>> picture = new Dictionary<string, List<double>>();
		Dictionary<string, List<double>> ready = new Dictionary<string, List<double>>();
		Dictionary<string, int> ahead = new Dictionary<string, int>();
		for (int n = 0; n < times; n++)
		{
			foreach ((int page, int tab) in new[] { (0, 0), (1, 0), (2, 0), (3, 0), (3, 1), (3, 2), (3, 3), (5, 0), (6, 0), (6, 1) })
			{
				if (n == 0 && page == 0)
				{
					// The window opened on it.
					continue;
				}
				OnUi("bench click", () =>
				{
					MainForm m = Application.OpenForms.OfType<MainForm>().First();
					Control on = (tab == 0) ? m.Tabs : m.Pills;
					Point at = (tab == 0) ? m.Tabs.Middle(page) : m.Pills.Middle(tab);
					nint where = (nint)((at.Y << 16) | (at.X & 0xFFFF));
					// The mouse is where the click is, and comes from the other row: WM_MOUSELEAVE there, as Windows sends it.
					Cursor.Position = on.PointToScreen(at);
					SendMessage(((tab == 0) ? (Control)m.Pills : m.Tabs).Handle, 0x02A3, 0, 0);
					SendMessage(on.Handle, 0x200, 0, where);
					SendMessage(on.Handle, 0x201, 1, where);
					long start = Stopwatch.GetTimestamp();
					SendMessage(on.Handle, 0x202, 0, where);
					long shown = Retained.LastShownAt;
					// Everything that still has to be drawn, now: RDW_UPDATENOW | RDW_ALLCHILDREN.
					RedrawWindow(m.Handle, 0, 0, 0x0100 | 0x0080);
					double done = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
					string key = page + "." + tab;
					if (!picture.ContainsKey(key))
					{
						picture[key] = new List<double>();
						ready[key] = new List<double>();
						ahead[key] = 0;
					}
					bool first = shown != 0 && shown >= start;
					if (quick && n >= 2)
					{
						quickPicture.Add(first ? (shown - start) * 1000.0 / Stopwatch.Frequency : done);
						quickReady.Add(done);
						quickAhead += first ? 1 : 0;
					}
					else
					{
						picture[key].Add(first ? (shown - start) * 1000.0 / Stopwatch.Frequency : done);
						ready[key].Add(done);
						ahead[key] += first ? 1 : 0;
					}
					if (!first)
					{
						Console.WriteLine($"   {key} visit {n + 1}: no picture first: {Retained.Why}");
					}
					if (judge)
					{
						foreach (string s in Retained.Stale())
						{
							Console.WriteLine($"   {key} visit {n + 1}: FOUND {s}");
						}
						if (Retained.Shown(m) is string wrong)
						{
							Console.WriteLine($"   {key} visit {n + 1}: FOUND wrong on the window: {wrong}");
						}
					}
					if (m.Tabs.Selected != page || (tab > 0 && m.Pills.Selected != tab))
					{
						Console.WriteLine($"the click for page {key} did not get there");
					}
				});
				if (quick && n >= 1 && !(n == 1 && page == 6 && tab == 1))
				{
					Thread.Sleep(80);
				}
				else
				{
					Quiet(3000);
				}
			}
		}
		if (quickPicture.Count > 0)
		{
			Console.WriteLine($"one click every 80 ms: picture first on {quickAhead} of {quickPicture.Count} clicks; picture on the window {Later(quickPicture),6:0.00} ms (worst {quickPicture.Max():0.0}); fully ready {Later(quickReady),6:0.0} ms (worst {quickReady.Max():0.0})");
		}
		foreach (KeyValuePair<string, List<double>> t in picture)
		{
			Console.WriteLine($"click {t.Key}  picture on the window: first {t.Value[0],6:0.00} ms, then {Later(t.Value),6:0.00} ms   fully ready: first {ready[t.Key][0],6:0.0} ms, then {Later(ready[t.Key]),6:0.0} ms   picture first on {ahead[t.Key]} of {t.Value.Count} visits");
		}
		OnUi("counts", () => Console.WriteLine($"pictures shown first {Retained.Earlies}, corrected {Retained.Corrections}; prints held against the screen {Retained.Checks}, {Retained.ChecksWrong} differed; parts taken from the window {Retained.Takes}, put into a picture later {Retained.TakenUsed} times"
			+ (Retained.Untrusted.Count > 0 ? ", not used: " + string.Join("; ", Retained.Untrusted) : "") + $"; in memory {Retained.Left()}"));

		static double Later(List<double> visits)
		{
			List<double> later = visits.Skip(visits.Count > 1 ? 1 : 0).OrderBy((double d) => d).ToList();
			return later[later.Count / 2];
		}
	}

	// Waits until the window has made the pictures it makes ahead.
	private static void Quiet(int most)
	{
		Stopwatch sw = Stopwatch.StartNew();
		bool idle = false;
		while (!idle && sw.ElapsedMilliseconds < most)
		{
			Thread.Sleep(50);
			OnUi("quiet", () => idle = Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.AheadIdle ?? true);
		}
	}

	private static void OpenOnce(Service svc, int n)
	{
		using ManualResetEventSlim done = new ManualResetEventSlim();
		Thread t = new Thread(() =>
		{
			long a0 = GC.GetAllocatedBytesForCurrentThread();
			Stopwatch sw = Stopwatch.StartNew();
			MainForm m = new MainForm(svc);
			double built = sw.Elapsed.TotalMilliseconds;
			m.Show();
			m.Refresh();
			double shown = sw.Elapsed.TotalMilliseconds;
			int controls = All(m).Count();
			long kb = (GC.GetAllocatedBytesForCurrentThread() - a0) / 1024;
			sw.Restart();
			m.Close();
			m.Dispose();
			Console.WriteLine($"window {n}: built {built,6:0.0} ms, on screen {shown,6:0.0} ms, closed {sw.Elapsed.TotalMilliseconds,5:0.0} ms, {controls} controls, {kb} KB");
			done.Set();
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		done.Wait(20000);
	}

	public static int Run(int first, int rounds, int steps)
	{
		Service svc = new Service { DryRun = true };
		NoTaskScheduler();
		new Thread(Answer) { IsBackground = true }.Start();
		Retained.Judging = true;
		int acts = 0, scaling = 0, off = 0;
		Console.WriteLine($"GDI objects before the first window: {GdiObjects()}");
		Console.WriteLine("round   ms    GDI  managed KB  resident MB  fast pages  pictures left");
		for (int r = first; r < first + rounds; r++)
		{
			rnd = new Random(r);
			Stopwatch sw = Stopwatch.StartNew();
			// The switch stays as the last round left it (the walk clicks it too): set for each round, off in one of four.
			bool fast = r % 4 != 3;
			UiPrefs prefs = UiPrefs.Load();
			prefs.FastPages = fast;
			prefs.Save();
			off += fast ? 0 : 1;
			if (svc.InGame)
			{
				// The game of the round before was left. (The walk starts one now and then: nothing is shown ahead then.)
				svc.ApplyNames(svc.ActiveMouse, inGame: false);
			}
			where = "open the window";
			UiHost.ShowWindow(svc, pages[rnd.Next(pages.Length)], rnd.Next(4));
			OnUi("scaling", () => scaling = Application.OpenForms.OfType<MainForm>().First().DeviceDpi * 100 / 96);
			// The pages nobody opened yet get their pictures while the window is left alone: until no more come.
			where = "pages made ready ahead";
			for (int i = 0, last = -1, same = 0; i < 40 && same < 3; i++)
			{
				Thread.Sleep(150);
				int n = 0;
				OnUi("count pictures", () => n = Retained.Pictures());
				same = (n == last) ? same + 1 : 0;
				last = n;
			}
			StalePictures();
			for (int i = 0; i < steps; i++)
			{
				Step(svc);
				acts++;
				StalePictures();
				WindowAsDrawn();
			}
			EveryPage();
			where = "close";
			// Dialogs first, then the window.
			for (int i = 0; i < 300 && Open(); i++)
			{
				Thread.Sleep(40);
			}
			if (Open())
			{
				Problem($"round {r}: the window did not close");
			}
			if (rnd.Next(3) == 0)
			{
				where = "tray panel";
				UiHost.ToggleFlyout(svc, 600, 500);
				Thread.Sleep(150);
				UiHost.ToggleFlyout(svc, 600, 500);
				Thread.Sleep(450);
			}
			GC.Collect();
			GC.WaitForPendingFinalizers();
			Console.WriteLine($"{r,5} {sw.ElapsedMilliseconds,5} {GdiObjects(),6} {GC.GetTotalMemory(true) / 1024,11} {ResidentMb(),12}  {(fast ? "on" : "off"),10}  {Retained.Alive,13}");
			if (Retained.Alive != 0)
			{
				Problem($"pictures left after the window closed");
			}
			CheckData(svc, r);
		}
		svc.Shutdown();
		Cfg.FlushLog(3000);
		using StreamReader log = new StreamReader(new FileStream(Cfg.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
		string[] lines = log.ReadToEnd().Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			if (lines[i].Contains("UI error") || lines[i].Contains(" ui: "))
			{
				// With the first places in our own code it passed through.
				Problem("log: " + lines[i].Substring(9).Trim() + string.Concat(lines.Skip(i + 1).TakeWhile((string l) => l.StartsWith("   at"))
					.Where((string l) => l.Contains("LiteSynapse.")).Take(3).Select((string l) => " | " + l.Trim())));
			}
		}
		Console.WriteLine($"\nmenu items picked: {menuPicks}; dialogs answered: " + string.Join(", ", boxes.Select((KeyValuePair<string, int> b) => $"{b.Key} x{b.Value}")));
		foreach (KeyValuePair<string, List<double>> t in times.OrderBy((KeyValuePair<string, List<double>> t) => t.Key))
		{
			List<double> s = t.Value.OrderBy((double d) => d).ToList();
			Console.WriteLine($"{t.Key,-16} n={s.Count,4}  median {s[s.Count / 2],6:0.0} ms  95% {s[(int)(s.Count * 0.95)],6:0.0} ms  worst {s[^1],6:0.0} ms");
		}
		Console.WriteLine($"kept pictures compared with a fresh drawing after each of {acts} actions: {Retained.Judged} of controls, {Retained.JudgedPages} of pages, at {scaling} % scaling");
		Console.WriteLine($"the window compared with a plain drawing of all of it: {Retained.JudgedWindows} times, {swept} of them on a walk through every page");
		Console.WriteLine($"page changes: {Retained.PageChanges}, with the picture first: {Retained.Earlies}, of those held against the window after the change: {Retained.JudgedEarly}, corrected: {Retained.Corrections}; fast pages off in {off} of {rounds} rounds");
		Console.WriteLine("clicks on tabs: " + string.Join("; ", Retained.Froms.Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")));
		Console.WriteLine("no picture first: " + string.Join("; ", Retained.Whys.Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")));
		Console.WriteLine($"what Windows draws: prints held against the window {Retained.Checks}, {Retained.ChecksWrong} differed; parts taken from the window {Retained.Takes}, put into a picture later {Retained.TakenUsed} times");
		Console.WriteLine($"\n{problems.Count} different problem(s)");
		foreach (KeyValuePair<string, int> p in problems.OrderByDescending((KeyValuePair<string, int> p) => p.Value))
		{
			Console.WriteLine($"{p.Value,6}x {p.Key}");
		}
		return problems.Count == 0 ? 0 : 1;
	}

	// ---- A walk as a person makes it --------------------------------------------------------------------

	private sealed class Visits
	{
		public int Clicks, First, Changed, FirstChanged;

		public readonly List<double> Picture = new List<double>(), Ready = new List<double>(), Slow = new List<double>();

		public readonly SortedDictionary<string, int> Why = new SortedDictionary<string, int>();
	}

	private static double Middle(List<double> of)
	{
		return of.Count == 0 ? 0 : of.OrderBy((double d) => d).ElementAt(of.Count / 2);
	}

	// Opens the window, leaves it alone until its pages are ready, and then clicks from tab to tab and pill to pill with
	// a rest of 0.3 to 3 s before each click, the mouse on its way over the window in the last part of it. Before one
	// click in four something is changed first: one to three clicks, keys or turns of the wheel on what the page
	// shows, or another profile. After every click and every change both judges look at everything; every picture that
	// went on the window first is held against the window as the page change left it.
	public static int Person(int seed, int clicks)
	{
		Service svc = new Service { DryRun = true };
		NoTaskScheduler();
		new Thread(Answer) { IsBackground = true }.Start();
		Retained.Judging = true;
		rnd = new Random(seed);
		int scaling = 0, changes = 0, nothing = 0;
		Console.WriteLine($"GDI objects before the window: {GdiObjects()}");
		where = "open the window";
		UiHost.ShowWindow(svc, 0, 0);
		OnUi("scaling", () => scaling = Application.OpenForms.OfType<MainForm>().First().DeviceDpi * 100 / 96);
		Thread.Sleep(1500);
		Quiet(20000);
		StalePictures();
		WindowAsDrawn();
		SortedDictionary<string, Visits> pagesSeen = new SortedDictionary<string, Visits>();
		for (int i = 0; i < clicks; i++)
		{
			bool changed = false;
			if (rnd.Next(4) == 0)
			{
				for (int n = 1 + rnd.Next(3); n > 0; n--)
				{
					if (rnd.Next(6) == 0 && svc.Store.Mouse.Count > 1)
					{
						string name = svc.Store.Mouse[rnd.Next(svc.Store.Mouse.Count)].Name;
						where = "the profile changes to " + name;
						svc.ApplyNames(name, inGame: false);
					}
					else
					{
						// A key, the wheel, a click or a drag on something in the window.
						Step(svc, 22 + rnd.Next(58));
					}
					changes++;
					changed = true;
					StalePictures();
					WindowAsDrawn();
				}
				OnlyTheWindow();
				// A change that turned the fast pages off (the switch in Settings) is taken back at once: this walk is
				// about them. The random walk has them off in one round of four.
				OnUi("fast pages back on", () =>
				{
					if (!Retained.On && TopForm() is MainForm m && m.CanFocus && m.FastSwitch.Visible)
					{
						where = "the fast pages switch back on";
						nint spot = (nint)(((m.FastSwitch.Height / 2) << 16) | (m.FastSwitch.Width / 2));
						PostMessage(m.FastSwitch.Handle, 0x201, 1, spot);
						PostMessage(m.FastSwitch.Handle, 0x202, 0, spot);
					}
				});
			}
			else if (rnd.Next(30) == 0)
			{
				// The window made bigger, smaller or as big as the screen. A person mostly keeps it on the screen; one time
				// in eight it is sized the way the random walk does it, which can leave part of it off the screen.
				OnUi("person resizes", () =>
				{
					if (TopForm() is not MainForm m || !m.CanFocus)
					{
						return;
					}
					int what = rnd.Next(8);
					where = "a person resizes the window " + what;
					Rectangle area = Screen.FromControl(m).WorkingArea;
					if (what < 2)
					{
						m.WindowState = FormWindowState.Maximized;
					}
					else if (what == 2)
					{
						m.WindowState = FormWindowState.Minimized;
						m.WindowState = FormWindowState.Normal;
					}
					else
					{
						m.WindowState = FormWindowState.Normal;
						Size size = new Size(rnd.Next(m.MinimumSize.Width, area.Width), rnd.Next(m.MinimumSize.Height, area.Height));
						if (what > 3)
						{
							m.Location = new Point(area.X + rnd.Next(Math.Max(1, area.Width - size.Width)), area.Y + rnd.Next(Math.Max(1, area.Height - size.Height)));
						}
						m.Size = size;
					}
				});
				StalePictures();
				WindowAsDrawn();
			}
			int rest = 300 + rnd.Next(2701);
			int travel = Math.Min(rest / 2, 150 + rnd.Next(300));
			Thread.Sleep(rest - travel);
			// On its way to the tab the mouse crosses the window.
			nint last = 0;
			for (int moved = 0; moved < travel; moved += 50)
			{
				OnUi("mouse on its way", () =>
				{
					if (TopForm() is MainForm m && m.CanFocus)
					{
						List<Control> over = All(m).Where((Control c) => c.Enabled && c.Controls.Count == 0 && c.Width > 4 && c.Height > 4).ToList();
						if (over.Count > 0)
						{
							Control c = over[rnd.Next(over.Count)];
							if (last != 0 && last != c.Handle)
							{
								PostMessage(last, 0x02A3, 0, 0);
							}
							last = c.Handle;
							PostMessage(last, 0x200, 0, (nint)((rnd.Next(c.Height) << 16) | rnd.Next(c.Width)));
						}
					}
				});
				Thread.Sleep(44);
			}
			string key = null;
			long before = 0, shownFirst = 0;
			OnUi("person clicks", () =>
			{
				Retained.From = "";
				if (TopForm() is not MainForm m || !m.CanFocus || m.WindowState == FormWindowState.Minimized)
				{
					return;
				}
				bool pill = m.Pills.Visible && m.Pills.Items.Length > 1 && rnd.Next(2) == 0;
				int to;
				if (pill)
				{
					to = (m.Pills.Selected + 1 + rnd.Next(m.Pills.Items.Length - 1)) % m.Pills.Items.Length;
				}
				else
				{
					int[] others = pages.Where((int p) => p != m.Tabs.Selected).ToArray();
					to = others[rnd.Next(others.Length)];
				}
				key = pill ? $"{m.Tabs.Selected}.{to}" : $"{to}.0";
				Control on = pill ? m.Pills : m.Tabs;
				Control other = pill ? m.Tabs : m.Pills;
				Point p = pill ? m.Pills.Middle(to) : m.Tabs.Middle(to);
				nint spot = (nint)((p.Y << 16) | (p.X & 0xFFFF));
				where = $"a person clicks on {(pill ? "pill" : "tab")} {to}{(changed ? " after a change" : "")}, {PageName(m)}";
				before = Retained.PageChanges;
				shownFirst = Retained.Earlies;
				Cursor.Position = on.PointToScreen(p);
				if (last != 0)
				{
					PostMessage(last, 0x02A3, 0, 0);
				}
				if (other.IsHandleCreated)
				{
					PostMessage(other.Handle, 0x02A3, 0, 0);
				}
				PostMessage(on.Handle, 0x200, 0, spot);
				PostMessage(on.Handle, 0x201, 1, spot);
				PostMessage(on.Handle, 0x202, 0, spot);
			});
			OnUi("person clicked", () =>
			{
				if (key == null || Retained.PageChanges == before)
				{
					// A question was open, or the click changed nothing.
					nothing++;
					return;
				}
				if (!pagesSeen.TryGetValue(key, out Visits v))
				{
					pagesSeen[key] = v = new Visits();
				}
				bool first = Retained.Earlies > shownFirst;
				v.Clicks++;
				v.Changed += changed ? 1 : 0;
				v.Ready.Add(Retained.LastReady);
				if (first)
				{
					v.First++;
					v.FirstChanged += changed ? 1 : 0;
					v.Picture.Add(Retained.LastPicture);
				}
				else
				{
					v.Slow.Add(Retained.LastReady);
					string why = Retained.Why;
					int colon = why.IndexOf(": ", why.StartsWith("the window said no: ") ? 20 : 0);
					why = (colon > 0 && !why.StartsWith("something Windows draws") && !why.StartsWith("something would have")) ? why.Substring(0, colon) : why.Replace("something Windows draws on it is not known to be right in the picture", "native");
					why = System.Text.RegularExpressions.Regex.Replace(why, " \\(now .*\\)$", "");
					v.Why[why] = v.Why.TryGetValue(why, out int n) ? n + 1 : 1;
				}
			});
			StalePictures();
			WindowAsDrawn();
		}
		string left = "";
		OnUi("left", () => left = $"{Retained.Left()}; {GdiObjects()} GDI objects");
		where = "close";
		for (int i = 0; i < 300 && Open(); i++)
		{
			Thread.Sleep(40);
		}
		GC.Collect();
		GC.WaitForPendingFinalizers();
		svc.Shutdown();
		Cfg.FlushLog(3000);
		using StreamReader log = new StreamReader(new FileStream(Cfg.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
		string[] lines = log.ReadToEnd().Split('\n');
		foreach (string line in lines)
		{
			if (line.Contains("UI error") || line.Contains(" ui: "))
			{
				Problem("log: " + line.Substring(9).Trim());
			}
			if (line.Contains("window: ") && line.Contains("page change"))
			{
				Console.WriteLine("the app's own line in the log: " + line.Trim());
			}
		}
		Console.WriteLine($"a person's walk at {scaling} % scaling: {clicks} clicks, {nothing} of them led nowhere; {changes} changes made in between");
		Visits all = new Visits();
		List<double> everyPicture = new List<double>(), everyReady = new List<double>(), everySlow = new List<double>();
		foreach (KeyValuePair<string, Visits> p in pagesSeen)
		{
			Visits v = p.Value;
			all.Clicks += v.Clicks;
			all.First += v.First;
			all.Changed += v.Changed;
			all.FirstChanged += v.FirstChanged;
			everyPicture.AddRange(v.Picture);
			everyReady.AddRange(v.Ready);
			everySlow.AddRange(v.Slow);
			foreach (KeyValuePair<string, int> y in v.Why)
			{
				all.Why[y.Key] = all.Why.TryGetValue(y.Key, out int n) ? n + y.Value : y.Value;
			}
			Console.WriteLine($"to page {p.Key}: {v.Clicks,3} clicks, picture first {v.First,3} ({Share(v.First, v.Clicks)}), after a change {v.FirstChanged} of {v.Changed}; to the picture {Middle(v.Picture),5:0.00} ms (worst {(v.Picture.Count > 0 ? v.Picture.Max() : 0):0.0}), fully ready {Middle(v.Ready),5:0.0} ms, without the picture {Middle(v.Slow),5:0.0} ms"
				+ (v.Why.Count > 0 ? "; no picture: " + string.Join("; ", v.Why.OrderByDescending((KeyValuePair<string, int> y) => y.Value).Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")) : ""));
		}
		Console.WriteLine($"all pages: {all.Clicks} page changes by a click, picture first {all.First} ({Share(all.First, all.Clicks)}), after a change {all.FirstChanged} of {all.Changed}, without one {all.First - all.FirstChanged} of {all.Clicks - all.Changed}; to the picture {Middle(everyPicture):0.00} ms (worst {(everyPicture.Count > 0 ? everyPicture.Max() : 0):0.0}), fully ready {Middle(everyReady):0.0} ms, without the picture {Middle(everySlow):0.0} ms");
		Console.WriteLine("no picture first: " + string.Join("; ", all.Why.OrderByDescending((KeyValuePair<string, int> y) => y.Value).Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")));
		Console.WriteLine($"pictures shown first in all (walk and changes): {Retained.Earlies}, held against the window after the change: {Retained.JudgedEarly}, corrected: {Retained.Corrections}");
		Console.WriteLine($"kept pictures compared with a fresh drawing: {Retained.Judged} of controls, {Retained.JudgedPages} of pages; the window compared with a plain drawing of all of it: {Retained.JudgedWindows} times");
		Console.WriteLine("what Windows draws, print the same as the window: " + string.Join("; ", Retained.PrintsRight.Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")));
		Console.WriteLine("what Windows draws, print not the same: " + string.Join("; ", Retained.PrintsWrong.Select((KeyValuePair<string, int> y) => $"{y.Value}x {y.Key}")));
		Console.WriteLine($"parts taken from the window {Retained.Takes}, put into a picture later {Retained.TakenUsed} times");
		Console.WriteLine($"in memory before the window closed: {left}; after: {Retained.Alive} pictures, {GdiObjects()} GDI objects");
		if (Retained.Alive != 0)
		{
			Problem("pictures left after the window closed");
		}
		Console.WriteLine($"\n{problems.Count} different problem(s)");
		foreach (KeyValuePair<string, int> p in problems.OrderByDescending((KeyValuePair<string, int> p) => p.Value))
		{
			Console.WriteLine($"{p.Value,6}x {p.Key}");
		}
		return problems.Count == 0 ? 0 : 1;

		static string Share(int part, int of)
		{
			return of == 0 ? "-" : (part * 100 / of) + " %";
		}
	}

	// A question or another window that is still open is closed, as a person would before going on.
	private static void OnlyTheWindow()
	{
		bool ready = false;
		for (int i = 0; i < 100 && !ready; i++)
		{
			OnUi("end questions", () =>
			{
				Form f = TopForm();
				ready = f is MainForm && f.CanFocus;
				if (!ready && f != null && f is not MainForm && f.CanFocus)
				{
					f.Close();
				}
			});
			if (!ready)
			{
				Thread.Sleep(40);
			}
		}
	}

	// What is on the main window against all of it drawn the plain way.
	private static void WindowAsDrawn()
	{
		OnUi("window as drawn", () =>
		{
			// Taken first: the judging is still at work when the next action is already named.
			string after = where;
			MainForm m = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
			Trail(after, m);
			string s = (m == null) ? null : Retained.Shown(m);
			if (s != null)
			{
				Problem("wrong on the window: " + s + " after: " + System.Text.RegularExpressions.Regex.Replace(after, "[0-9]+", "#"));
			}
		});
	}

	private static int swept;

	// At the end of a round: every page and every tab of it once, each judged. Not while a question is open.
	private static void EveryPage()
	{
		bool ready = false;
		// A question that is still open is closed first, as it is when the round ends.
		for (int i = 0; i < 100 && !ready; i++)
		{
			OnUi("end questions", () =>
			{
				Form f = TopForm();
				ready = f is MainForm && f.CanFocus;
				if (!ready && f != null && f is not MainForm && f.CanFocus)
				{
					f.Close();
				}
			});
			if (!ready)
			{
				Thread.Sleep(40);
			}
		}
		foreach (int page in ready ? pages : Array.Empty<int>())
		{
			for (int tab = 0, tabs = 1; tab < tabs; tab++)
			{
				where = $"walk to page {page} tab {tab}";
				OnUi("walk", () =>
				{
					if (TopForm() is MainForm m && m.CanFocus)
					{
						m.Goto(page, tab);
						tabs = Math.Max(1, All(m).OfType<PillTabs>().FirstOrDefault()?.Items.Length ?? 0);
					}
				});
				StalePictures();
				WindowAsDrawn();
				swept++;
			}
		}
	}

	// Every kept picture, of shown and of hidden controls, against a fresh drawing.
	private static void StalePictures()
	{
		OnUi("stale pictures", () =>
		{
			string after = where;
			foreach (string s in Retained.Stale())
			{
				Problem("old picture: " + s + " after: " + System.Text.RegularExpressions.Regex.Replace(after, "[0-9]+", "#"));
			}
		});
	}

	private static bool Open()
	{
		bool open = false;
		OnUi("close", () =>
		{
			Form f = TopForm();
			open = f != null;
			// Windows does not let a window with a question open be closed either.
			if (f?.CanFocus == true)
			{
				f.Close();
			}
		});
		return open;
	}

	// What is saved must still be complete and readable.
	private static void CheckData(Service svc, int round)
	{
		if (svc.Store.Mouse.Count == 0 || svc.Store.Mouse.All((MouseProfile p) => p.Name != svc.DefaultMouse))
		{
			Problem("the starting mouse profile does not exist: " + svc.DefaultMouse);
		}
		foreach (IGrouping<string, MouseProfile> g in svc.Store.Mouse.GroupBy((MouseProfile p) => p.Name).Where((IGrouping<string, MouseProfile> g) => g.Count() > 1))
		{
			Problem("two mouse profiles with one name");
		}
		foreach (GameRule g in svc.Games.Where((GameRule g) => !string.IsNullOrEmpty(g.Profile) && svc.Store.Mouse.All((MouseProfile p) => p.Name != g.Profile)))
		{
			Problem("a linked game points to a profile that does not exist");
		}
		foreach (string file in new[] { Cfg.Profiles, Cfg.Games })
		{
			try
			{
				System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).Dispose();
			}
			catch (Exception ex)
			{
				Problem($"{Path.GetFileName(file)} is not readable: {ex.Message}");
			}
		}
	}
}
