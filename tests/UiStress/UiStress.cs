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
		int kind = rnd.Next(100);
		if (kind < 4)
		{
			// What the background service does while the window is open.
			string p = svc.Store.Mouse.Count > 0 ? svc.Store.Mouse[rnd.Next(svc.Store.Mouse.Count)].Name : "";
			where = "a game switches to " + p;
			svc.ApplyNames(p, inGame: rnd.Next(2) == 0);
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
	public static int Bench(int times)
	{
		Service svc = new Service { DryRun = true };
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
		new Thread(Answer) { IsBackground = true }.Start();
		Retained.Judging = true;
		int acts = 0, scaling = 0;
		Console.WriteLine("round   ms    GDI  managed KB  resident MB");
		for (int r = first; r < first + rounds; r++)
		{
			rnd = new Random(r);
			Stopwatch sw = Stopwatch.StartNew();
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
			Console.WriteLine($"{r,5} {sw.ElapsedMilliseconds,5} {GdiObjects(),6} {GC.GetTotalMemory(true) / 1024,11} {ResidentMb(),12}");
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
		Console.WriteLine($"\n{problems.Count} different problem(s)");
		foreach (KeyValuePair<string, int> p in problems.OrderByDescending((KeyValuePair<string, int> p) => p.Value))
		{
			Console.WriteLine($"{p.Value,6}x {p.Key}");
		}
		return problems.Count == 0 ? 0 : 1;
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
