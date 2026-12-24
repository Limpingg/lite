using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Layout;
using static LiteSynapse.Theme;

namespace LiteSynapse;

internal class MainForm : AppWindow, IMessageFilter
{
	private readonly Service app;

	private readonly TopTabs top;

	private readonly Label lblTitle;

	private readonly Panel titleRow;

	private readonly Panel bar;

	// The line under the bar.
	private readonly LinePanel line;

	private readonly DarkCombo cbProfile;

	// What the rows on the Linked games page show (GamesState).
	private string gamesShown;

	private readonly IconBtn btnMore;

	private readonly PillTabs pills;

	private readonly Panel host;

	private readonly AssignPanel assign;

	private readonly Panel memPanel;

	private readonly IconBtn memBtn;

	private readonly DarkCombo[] memCombos;

	private readonly Label memStatus;

	private Dictionary<string, string> memSlots;

	private bool memBusy;

	private bool loading;

	private string lastMouse;

	private readonly Panel pHome;

	private readonly Panel pMacro;

	private readonly Panel pGames;

	private readonly Panel pSettings;

	private readonly Panel pNagaCustom;

	private readonly Panel pNagaPerf;

	private readonly Panel pNagaLight;

	private readonly Panel pNagaCalib;

	private readonly MouseTopView topView;

	private readonly MouseSideView sideView;

	private readonly ThumbButton thTop;

	private readonly ThumbButton thSide;

	private readonly Label lblCalibWarn;

	private readonly Label lblDpi;

	private readonly GreenSlider dpi;

	private readonly ChoiceButton[] polls;

	private readonly DataGridView gridCalib;

	private readonly Toggle nagaBrightOn;

	private readonly GreenSlider nagaBright;

	private readonly FlowLayoutPanel gamesList;

	private readonly Label gamesEmpty = Lbl("", Theme.Dim, 10.5f);

	private readonly TextBox txtSearch;

	private MacroPage macroPage;

	private readonly TextBox txtLog;

	private readonly Toggle tgAuto;

	private readonly Toggle tgStartup;

	private readonly Toggle tgLive;

	// Close the window when a linked game comes to the front, and the anti-cheat guard. Both were settable
	// from the old HTML window and had no home in this one.
	private readonly Toggle tgCloseOnGame;

	private readonly Toggle tgFastPages;

	private readonly Toggle tgMacrosEverywhere;

	// What the mouse is set to, side by side on the Home page's Naga card: profile, DPI, polling rate, buttons.
	private readonly HomeFact[] homeFacts = new HomeFact[4];

	// The status lines on the home page, filled by ShowStatus.
	private readonly Label[] statusLines = new Label[4];

	private readonly PillButton statusAutoOn = new PillButton { Text = "TURN ON" };

	// Shown under the profile picker while automatic switching is off: picking a profile there turns it off.
	private readonly Panel autoOff = new Panel { TabIndex = 9, Dock = DockStyle.Bottom, Height = Px(42), BackColor = Theme.Bg, Visible = false };

	private readonly int barHeight;

	private readonly ToolTip tips = new ToolTip();

	private readonly ChoiceButton[] dpiPresets = new int[5] { 400, 800, 1200, 1600, 3200 }
		.Select((int d) => new ChoiceButton { Text = d.ToString(), Tag = d, Size = new Size(Px(72), Px(30)) }).ToArray();

	private readonly PillButton findButton = new PillButton { Text = FindCaption };

	private readonly Label findNote = Lbl("", Theme.Text, 10.5f);

	private static readonly Color[] SlotColors = new Color[6]
	{
		Color.Black,
		Color.White,
		Color.FromArgb(235, 60, 60),
		Color.FromArgb(68, 214, 44),
		Color.FromArgb(70, 120, 255),
		Color.FromArgb(40, 220, 230)
	};

	private bool IsMouse => top.Selected == 3;

	// The page with the profile picker in its bar: the Naga's.
	private bool IsDevice => IsMouse;

	private MouseProfile MP => app.Store.Mouse.FirstOrDefault((MouseProfile p) => p.Name == app.ActiveMouse);

	private string StartingProfile => app.DefaultMouse;

	// The Performance tab's index in the top bar (the tray's "Performance" opens it).
	public const int PagePerf = 6;

	// Size, maximized state and "close when a game starts" (data/ui.json).
	private readonly UiPrefs prefs = UiPrefs.Load();


	// EVENT_SYSTEM_FOREGROUND, so the window can get out of the way when a game comes to the front.
	private const uint EventSystemForeground = 3u;

	private const uint WinEventSkipOwnProcess = 2u;

	private Native.WinEventProc foregroundProc;

	private nint foregroundHook;

	private FormWindowState shownState = FormWindowState.Normal;

	private bool closing;

	// Built on demand: its five pages read the PC, so nothing happens until the tab is opened.
	private PerfPage perf;

	private static Panel Page()
	{
		return new Panel
		{
			Dock = (DockStyle)5,
			BackColor = Theme.Bg
		};
	}

	public MainForm(Service app)
	{
		TopTabs topTabs = new TopTabs();
		((Control)topTabs).Dock = (DockStyle)1;
		((Control)topTabs).Height = Px(40);
		top = topTabs;
		lblTitle = new TitleLabel
		{
			Dock = (DockStyle)5,
			TextAlign = (ContentAlignment)32,
			ForeColor = Color.FromArgb(160, 160, 160),
			BackColor = Theme.Bg,
			Font = Theme.F(10f, (FontStyle)0)
		};
		titleRow = new Panel
		{
			Dock = (DockStyle)1,
			Height = Px(44),
			BackColor = Theme.Bg
		};
		bar = new Panel
		{
			Dock = (DockStyle)1,
			Height = Px(50),
			BackColor = Theme.Bg
		};
		DarkCombo darkCombo = new DarkCombo();
		((Control)darkCombo).Width = Px(230);
		((Control)darkCombo).Location = new Point(Px(24), Px(10));
		cbProfile = darkCombo;
		btnMore = new IconBtn
		{
			Glyph = "\u2022\u2022\u2022",
			Tip = "Profile menu",
			Location = new Point(Px(264), Px(8)),
			BackColor = Theme.Bg
		};
		PillTabs pillTabs = new PillTabs();
		((Control)pillTabs).Location = new Point(Px(400), Px(8));
		pills = pillTabs;
		host = new Panel
		{
			Dock = (DockStyle)5,
			BackColor = Theme.Bg
		};
		assign = new AssignPanel();
		memPanel = new DrawnPanel
		{
			Size = new Size(Px(430), Px(424)),
			BackColor = Color.FromArgb(24, 24, 24),
			Visible = false
		};
		IconBtn iconBtn = new IconBtn
		{
			Sd = true,
			SdDot = Theme.Green,
			Tip = "On-Board Memory"
		};
		((Control)iconBtn).Location = new Point(Px(306), Px(8));
		((Control)iconBtn).BackColor = Theme.Bg;
		memBtn = iconBtn;
		memCombos = new DarkCombo[6];
		memStatus = new SmoothLabel
		{
			ForeColor = Theme.Dim,
			BackColor = Color.Transparent,
			Font = Theme.F(9.5f, (FontStyle)0),
			Location = new Point(Px(20), Px(342)),
			Size = new Size(Px(390), Px(70))
		};
		memSlots = new Dictionary<string, string>();
		pHome = Page();
		pMacro = Page();
		pGames = Page();
		pSettings = Page();
		pNagaCustom = new Panel
		{
			Dock = (DockStyle)5,
			BackColor = Theme.Bg
		};
		pNagaPerf = Page();
		pNagaLight = Page();
		pNagaCalib = Page();
		MouseTopView mouseTopView = new MouseTopView();
		((Control)mouseTopView).Dock = (DockStyle)5;
		topView = mouseTopView;
		MouseSideView mouseSideView = new MouseSideView();
		((Control)mouseSideView).Dock = (DockStyle)5;
		((Control)mouseSideView).Visible = false;
		sideView = mouseSideView;
		thTop = new ThumbButton
		{
			Selected = true
		};
		thSide = new ThumbButton
		{
			Side = true
		};
		lblCalibWarn = new SmoothLabel
		{
			AutoSize = true,
			ForeColor = Theme.Amber,
			BackColor = Theme.Bg,
			Font = Theme.F(9.5f, (FontStyle)0),
			Cursor = Cursors.Hand
		};
		lblDpi = new SmoothLabel
		{
			AutoSize = true,
			ForeColor = Theme.Text,
			BackColor = Theme.Card,
			Font = Theme.F(10.5f, (FontStyle)0)
		};
		GreenSlider greenSlider = new GreenSlider
		{
			Min = 100,
			Max = 20000,
			Step = 100
		};
		((Control)greenSlider).Height = Px(28);
		dpi = greenSlider;
		ChoiceButton[] array = new ChoiceButton[3];
		ChoiceButton choiceButton = new ChoiceButton();
		((Control)choiceButton).Text = "125";
		((Control)choiceButton).Tag = 125;
		array[0] = choiceButton;
		ChoiceButton choiceButton2 = new ChoiceButton();
		((Control)choiceButton2).Text = "500";
		((Control)choiceButton2).Tag = 500;
		array[1] = choiceButton2;
		ChoiceButton choiceButton3 = new ChoiceButton();
		((Control)choiceButton3).Text = "1000";
		((Control)choiceButton3).Tag = 1000;
		array[2] = choiceButton3;
		polls = array;
		gridCalib = new SmoothGrid
		{
			Dock = (DockStyle)5
		};
		Toggle toggle = new Toggle();
		((Control)toggle).BackColor = Theme.Card;
		nagaBrightOn = toggle;
		GreenSlider greenSlider2 = new GreenSlider
		{
			Min = 0,
			Max = 100,
			Bubble = true,
			Labels = true
		};
		((Control)greenSlider2).Height = Px(54);
		nagaBright = greenSlider2;
		gamesList = new FlowLayoutPanel
		{
			Dock = (DockStyle)5,
			FlowDirection = (FlowDirection)1,
			WrapContents = false,
			AutoScroll = true,
			BackColor = Theme.Bg,
			Padding = new Padding(0, Px(4), 0, Px(4))
		};
		txtSearch = new TextBox
		{
			BorderStyle = (BorderStyle)0,
			BackColor = Color.FromArgb(45, 45, 45),
			ForeColor = Theme.Text,
			Font = Theme.F(10.5f, (FontStyle)0)
		};
		Smooth.Native(txtSearch);
		txtLog = new TextBox
		{
			Dock = (DockStyle)5,
			Multiline = true,
			ReadOnly = true,
			BackColor = Theme.Card,
			ForeColor = Color.FromArgb(200, 200, 200),
			BorderStyle = (BorderStyle)0,
			Font = new Font("Consolas", 9.5f),
			ScrollBars = (ScrollBars)2
		};
		Smooth.Native(txtLog);
		Toggle toggle4 = new Toggle();
		((Control)toggle4).BackColor = Theme.Card;
		tgAuto = toggle4;
		Toggle toggle5 = new Toggle();
		((Control)toggle5).BackColor = Theme.Card;
		tgStartup = toggle5;
		Toggle toggle6 = new Toggle();
		((Control)toggle6).BackColor = Theme.Card;
		tgLive = toggle6;
		Toggle toggle7 = new Toggle();
		((Control)toggle7).BackColor = Theme.Card;
		tgCloseOnGame = toggle7;
		tgFastPages = new Toggle { BackColor = Theme.Card };
		Toggle toggle9 = new Toggle();
		((Control)toggle9).BackColor = Theme.Card;
		tgMacrosEverywhere = toggle9;
		MainForm mainForm = this;
		this.app = app;
		base.Text = "LiteSynapse " + AppInfo.Version;
		// Remembered size, scaled for this display's DPI and clamped to the work area: at 125% on a 1366x768
		// laptop the old fixed 1180x780 opened taller than the screen every time.
		host.Resize += (object _, EventArgs _) => PlacePanels();
		base.MinimumSize = FitToScreen(Scaled(UiPrefs.MinWidth, UiPrefs.MinHeight));
		base.Size = FitToScreen(Scaled(prefs.Width, prefs.Height));
		base.StartPosition = (FormStartPosition)1;
		if (prefs.Maximized)
		{
			base.WindowState = FormWindowState.Maximized;
		}
		base.BackColor = Theme.Bg;
		base.ForeColor = Theme.Text;
		base.Font = Theme.F(10f, (FontStyle)0);
		base.DoubleBuffered = true;
		top.Items = TabOrder.Tabs;
		string tabsFile = Path.Combine(Cfg.Dir, "tabs.json");
		// A file from a version that still had the keyboard's tab names it too; a damaged one loads as empty.
		top.Order = TabOrder.Clean(Cfg.Load<List<int>>(tabsFile));
		top.OrderChanged += () =>
		{
			Cfg.Save(tabsFile, mainForm.top.Order);
		};
		((Control)titleRow).Controls.Add((Control)(object)lblTitle);
		BuildAutoOff();
		bar.Controls.AddRange(new Control[5] { cbProfile, btnMore, memBtn, pills, autoOff });
		barHeight = bar.Height;
		((Control)memBtn).Click += (object? _, EventArgs _) =>
		{
			mainForm.ToggleMemory();
		};
		((Control)bar).Resize += (object? _, EventArgs _) =>
		{
			mainForm.PlacePills();
		};
		base.Controls.Add((Control)(object)host);
		line = new LinePanel
		{
			Dock = (DockStyle)1,
			Height = Px(2),
			BackColor = Color.FromArgb(10, 10, 10)
		};
		base.Controls.Add(line);
		base.Controls.Add((Control)(object)bar);
		base.Controls.Add((Control)(object)titleRow);
		base.Controls.Add((Control)(object)top);
		// Keyboard tab order: top tabs -> sub-tab bar -> page body. Inside the bar, the sub-tabs come before the
		// profile picker and the memory/more buttons. Set explicitly - everything defaults to TabIndex 0 otherwise.
		top.TabIndex = 0;
		((Control)bar).TabIndex = 1;
		((Control)host).TabIndex = 2;
		pills.TabIndex = 0;
		cbProfile.TabIndex = 1;
		((Control)memBtn).TabIndex = 2;
		((Control)btnMore).TabIndex = 3;
		BuildHome();
		BuildMacro();
		BuildGames();
		BuildSettings();
		BuildNaga();
		BuildMemory();
		top.Changed += () =>
		{
			mainForm.PictureFirst(mainForm.top.Selected, 0);
			try
			{
				mainForm.HoldPage();
				mainForm.SetPills();
				mainForm.ShowPage();
			}
			finally
			{
				Retained.Settle(mainForm);
			}
		};
		pills.Changed += () =>
		{
			mainForm.PictureFirst(mainForm.top.Selected, mainForm.pills.Selected);
			try
			{
				mainForm.ShowPage();
			}
			finally
			{
				Retained.Settle(mainForm);
			}
		};
		cbProfile.SelectedIndexChanged += () =>
		{
			if (!mainForm.loading && mainForm.cbProfile.SelectedItem != null)
			{
				mainForm.SelectProfile((string)mainForm.cbProfile.SelectedItem);
			}
		};
		((Control)btnMore).Click += (object? _, EventArgs _) =>
		{
			mainForm.ShowMoreMenu();
		};
		assign.MacroNames = () => (app.Store.Macros ?? new List<Macro>()).Where((Macro m) => m?.Name != null).Select((Macro m) => m.Name).ToArray();
		// With a profile picked by hand macros run outside games too.
		assign.MacrosEverywhere = () => app.MacrosEverywhere || !app.Auto;
		assign.ProtectedGame = () => app.ProfileProtected(app.ActiveMouse);
		assign.OnSave = SaveButton;
		assign.Closed = () =>
		{
			if (IsMouse && pills.Selected == 0)
			{
				((Control)(((Control)sideView).Visible ? sideView : (Control)topView)).Focus();
			}
		};
		Action onChanged = () =>
		{
			if (((Control)mainForm).IsHandleCreated && !((Control)mainForm).IsDisposed)
			{
				((Control)mainForm).BeginInvoke((Action)(() =>
				{
					// What the pages show may be something else now.
					Retained.Touch();
					mainForm.NoPicturesInGame();
					mainForm.Sync();
					// Not while minimized: a profile switch in a game must not cost a log read.
					if (mainForm.top.Selected == 5 && ((Form)mainForm).WindowState != FormWindowState.Minimized && ((Control)mainForm).Visible)
					{
						mainForm.LoadLog();
					}
				}));
			}
		};
		app.Changed += onChanged;
		base.FormClosed += (object? _1, FormClosedEventArgs _2) =>
		{
			app.Changed -= onChanged;
			warm?.Dispose();
			Application.RemoveMessageFilter(this);
			Retained.Stirs(null);
			// One line about how the page changes went. Not as the window gets out of a game's way.
			string times = Retained.Times();
			if (times != null && !UiHost.ClosingForGame && !app.InGame)
			{
				Cfg.Log("window: " + times);
			}
			// Nothing of the pictures stays when the window is gone.
			Retained.ForgetAll();
			// Pages that were never opened do not belong to the window, which so does not dispose them.
			foreach (Panel page in new Panel[8] { pHome, pMacro, pGames, pSettings, pNagaCustom, pNagaPerf, pNagaLight, pNagaCalib })
			{
				if (page.Parent == null)
				{
					page.Dispose();
				}
			}
			perf?.Dispose();
			StopFinding();
			tips.Dispose();
		};
		Retained.Use(prefs.FastPages);
		foreach (Control part in new Control[11] { top, titleRow, bar, pHome, pMacro, pGames, pSettings, pNagaCustom, pNagaPerf, pNagaLight, pNagaCalib })
		{
			Retained.Attach(part);
		}
		// The window and the plain panels around the pages.
		foreach (Control panel in new Control[5] { this, titleRow, bar, autoOff, line })
		{
			Retained.Still(panel);
		}
		host.Controls.Add(assign);
		host.Controls.Add(memPanel);
		assign.Hide();
		SetPills();
		ShowPage();
		base.Activated += (object _, EventArgs _) => Retained.Touch();
		base.Resize += (object _, EventArgs _) => aheadTried.Clear();
		Application.AddMessageFilter(this);
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		Ui.DarkTitleBar((Form)(object)this);
	}

	protected override void OnShown(EventArgs e)
	{
		base.OnShown(e);
		shownState = base.WindowState;
		HookForeground();
		StartWarming();
		// Put focus on the top tab strip so there is a visible focus ring to Tab from - the window is usable
		// with no mouse (the user's fallback if the mouse breaks).
		if (top.CanFocus)
		{
			top.Focus();
		}
	}

	// The last state that was not minimized, so closing from the taskbar while minimized still remembers
	// "maximized" when the user maximized after the window first opened.
	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		if (base.WindowState != FormWindowState.Minimized)
		{
			shownState = base.WindowState;
		}
	}

	public void RestoreWindow()
	{
		if (base.WindowState == FormWindowState.Minimized)
		{
			base.WindowState = shownState;
		}
	}

	// Windows only asks at first when it shuts down, and the user can still cancel that: the window then goes on.
	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		closing = true;
		UnhookForeground();
		base.OnFormClosed(e);
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		if (macroPage?.HasUnsavedChanges == true && !e.Cancel)
		{
			if (e.CloseReason == CloseReason.UserClosing && !UiHost.Exiting)
			{
				DialogResult answer = MessageBox.Show(this, "The macro you were editing is not saved. Save it?", "LiteSynapse", MessageBoxButtons.YesNoCancel);
				if (answer == DialogResult.Cancel)
				{
					e.Cancel = true;
				}
				else if (answer == DialogResult.Yes)
				{
					macroPage.Save();
					e.Cancel = macroPage.HasUnsavedChanges;
				}
			}
			else
			{
				macroPage.KeepDraft();
			}
		}
		base.OnFormClosing(e);
		if (e.Cancel)
		{
			return;
		}
		if (e.CloseReason != CloseReason.WindowsShutDown)
		{
			closing = true;
			UnhookForeground();
		}
		// The size as the user left it, back in unscaled units so it means the same on another display.
		Rectangle bounds = (base.WindowState == FormWindowState.Normal) ? base.Bounds : base.RestoreBounds;
		if (bounds.Width > 0 && bounds.Height > 0)
		{
			prefs.Width = (int)Math.Round(bounds.Width / Theme.Scale);
			prefs.Height = (int)Math.Round(bounds.Height / Theme.Scale);
		}
		prefs.Maximized = base.WindowState == FormWindowState.Maximized
			|| (base.WindowState == FormWindowState.Minimized && shownState == FormWindowState.Maximized);
		prefs.Normalize();
		prefs.Save();
	}

	private Size Scaled(int width, int height)
	{
		return new Size(Theme.Px(width), Theme.Px(height));
	}

	private Size FitToScreen(Size size)
	{
		Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
		return new Size(Math.Min(size.Width, area.Width), Math.Min(size.Height, area.Height));
	}

	// ---- Pages made ready ahead ------------------------------------------------------------------------

	private System.Windows.Forms.Timer warm;

	// The first opening of a page is the slow one: Windows makes a window for every control on it. While nobody touches the
	// mouse or keyboard, the pages that were not opened yet get that behind them, one small step at a time.
	private void StartWarming()
	{
		if (warm != null)
		{
			return;
		}
		Queue<Action> steps = new Queue<Action>();
		foreach (Panel page in new Panel[7] { pMacro, pNagaCustom, pNagaPerf, pNagaLight, pNagaCalib, pSettings, pGames })
		{
			steps.Enqueue(() => Warm(page));
		}
		steps.Enqueue(FillCalibration);
		steps.Enqueue(() =>
		{
			MakeWindows(bar);
			Retained.Draw(bar);
		});
		steps.Enqueue(() => perf ??= new PerfPage(app, this));
		steps.Enqueue(() => Warm(perf.Page(0)));
		steps.Enqueue(() =>
		{
			if (shownLog == null)
			{
				LoadLog();
			}
		});
		steps.Enqueue(() =>
		{
			if (shownPage != pGames && gamesShown == null)
			{
				FillGames();
				foreach (GameRowPanel row in GameRows().Where((GameRowPanel r) => r.Fill != null && r.Top < 2 * gamesList.ClientSize.Height).ToList())
				{
					steps.Enqueue(() =>
					{
						if (!row.IsDisposed)
						{
							row.EnsureFilled();
							MakeWindows(row);
							Retained.Draw(row);
						}
					});
				}
			}
		});
		warm = new System.Windows.Forms.Timer { Interval = 60 };
		warm.Tick += (object _, EventArgs _) =>
		{
			if (closing)
			{
				warm.Stop();
				return;
			}
			// Never during a game, and not under someone's hands: it can wait.
			bool held = app.InGame || !base.Visible || base.WindowState == FormWindowState.Minimized || !base.CanFocus;
			if (held && steps.Count == 0)
			{
				// The pictures wait for the next thing that happens in the window (Stirred), not for a timer.
				warm.Stop();
				return;
			}
			// A game or a window put away can hold this up for hours: it then looks again once a second, not 16 times.
			int next = held ? 1000 : 60;
			try
			{
				// Not with a mouse button down either: a slider or a scroll bar held still is still being dragged.
				if (held || Control.MouseButtons != MouseButtons.None)
				{
				}
				else if (steps.Count > 0)
				{
					// Making a page takes long enough to be felt: only while the mouse and the keyboard rest.
					if (Native.InputIdleMs() >= 250)
					{
						steps.Dequeue()();
					}
				}
				else if (Environment.TickCount64 - touchedAt < 250)
				{
					// In the middle of clicking or typing.
				}
				else if (!PicturesAhead())
				{
					warm.Stop();
				}
				else if (!aheadWaits)
				{
					// More to do: in small pieces, between whatever else the window has to do (a timer comes last).
					next = 15;
				}
			}
			catch (Exception ex)
			{
				Cfg.Log("window: page made ready ahead: " + ex.Message);
				warm.Stop();
			}
			if (warm.Enabled && warm.Interval != next)
			{
				warm.Interval = next;
			}
		};
		warm.Start();
		Retained.Stirs(Stirred);
	}

	private void Warm(Panel page)
	{
		if (page.Parent != null)
		{
			return;
		}
		page.Visible = false;
		page.Bounds = host.ClientRectangle;
		host.Controls.Add(page);
		MakeWindows(page);
		page.PerformLayout();
		Retained.Draw(page);
	}

	// Asking for a control's handle is what makes its window.
	private static void MakeWindows(Control c)
	{
		_ = c.Handle;
		foreach (Control child in c.Controls)
		{
			MakeWindows(child);
		}
	}

	// ---- Close when a game comes to the front ----------------------------------------------------------

	// The whole point of this app is that nothing of it costs anything while you play, and a window sitting
	// on top of a game costs something. When a linked game comes to the front, the window closes.
	private void HookForeground()
	{
		if (foregroundHook != IntPtr.Zero)
		{
			return;
		}
		foregroundProc = OnForegroundChanged;
		foregroundHook = Native.SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero,
			foregroundProc, 0u, 0u, WinEventSkipOwnProcess);
	}

	private void UnhookForeground()
	{
		if (foregroundHook != IntPtr.Zero)
		{
			Native.UnhookWinEvent(foregroundHook);
			foregroundHook = IntPtr.Zero;
		}
		foregroundProc = null;
	}

	// Another program came to the front; this process's own windows are skipped by the hook.
	private void OnForegroundChanged(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
	{
		try
		{
			if (closing || !prefs.CloseOnGame || base.IsDisposed)
			{
				return;
			}
			string path = Native.ForegroundExePath(out uint pid);
			if (path == null || pid == (uint)Environment.ProcessId)
			{
				return;
			}
			string exe = Path.GetFileName(path);
			GameRule rule = app.FindGame(exe, path);
			if (rule == null)
			{
				return;
			}
			if (macroPage?.HasUnsavedChanges == true)
			{
				// Closing would throw the macro away, and a question has no place over a game. Minimized costs it nothing.
				BeginInvoke((Action)(() => base.WindowState = FormWindowState.Minimized));
				return;
			}
			Cfg.Log($"window closed: {exe} (\"{rule.Profile}\") came to the front");
			// No memory clean-up as this window goes: the game is starting to render right now.
			UiHost.ClosingForGame = true;
			// The hook runs on this thread's message loop, so closing is posted rather than done inline.
			if (((Control)this).IsHandleCreated)
			{
				((Control)this).BeginInvoke((Action)Close);
			}
		}
		catch (Exception ex)
		{
			Cfg.Log("window: foreground check: " + ex.Message);
		}
	}

	public void OpenMemory()
	{
		ToggleMemory();
	}

	public void Goto(int page, int tab)
	{
		if (!TabOrder.IsTab(page))
		{
			// A number that is no tab: 4 was the keyboard's up to 1.2.34, and --page takes anything.
			return;
		}
		PictureFirst(page, Math.Min(tab, Math.Max(0, PillsOf(page).Length - 1)));
		try
		{
			top.Selected = page;
			HoldPage();
			SetPills();
			pills.Selected = Math.Min(tab, Math.Max(0, pills.Items.Length - 1));
			ShowPage();
		}
		finally
		{
			Retained.Settle(this);
		}
	}

	private void PlacePills()
	{
		pills.Bounds = PillsAt(pills.Items, IsDevice, bar.Width);
	}

	// Centred, but never over the profile picker and its buttons on a narrow window.
	private Rectangle PillsAt(string[] items, bool device, int barWidth)
	{
		int w = pills.TotalWidth(items);
		int left = Math.Max((barWidth - w) / 2, device ? ((Control)memBtn).Right + Px(12) : 0);
		return new Rectangle(left, Px(8), w + Px(2), Px(34));
	}

	// Esc closes the on-board memory panel from anywhere in it.
	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if (keyData == Keys.Escape && memPanel.Visible && memPanel.ContainsFocus)
		{
			ToggleMemory();
			return true;
		}
		return base.ProcessCmdKey(ref msg, keyData);
	}

	private void BuildAutoOff()
	{
		Label text = Lbl("Automatic game switching is off. The profile picked here stays on in every game.", Theme.Amber, 9.5f);
		PillButton on = Ui.Fit(new PillButton { Text = "TURN ON", Primary = true });
		on.Click += (object _, EventArgs _) =>
		{
			// Before the button goes away with the row.
			cbProfile.Focus();
			TurnOnAuto();
		};
		autoOff.Controls.AddRange(new Control[2] { text, on });
		text.Location = new Point(Px(24), Px(11));
		on.Location = new Point(Px(24) + text.PreferredWidth + Px(16), Px(3));
	}

	private void TurnOnAuto()
	{
		app.SetAutoSaved(true);
		LoadAll();
	}

	// The same captions are the same array each time: the pills know a look they had before by it.
	private static readonly string[] NagaPills = new string[4] { "CUSTOMIZE", "PERFORMANCE", "LIGHTING", "CALIBRATION" };

	private static string[] PillsOf(int tab)
	{
		return tab switch
		{
			3 => NagaPills, 
			PagePerf => PerfPage.Pills, 
			_ => Array.Empty<string>(), 
		};
	}

	private static string TitleOf(int tab)
	{
		return tab switch
		{
			0 => "HOME", 
			1 => "MACRO", 
			2 => "LINKED GAMES", 
			3 => "RAZER NAGA LEFT-HANDED EDITION", 
			PagePerf => "PERFORMANCE", 
			_ => "SETTINGS", 
		};
	}

	// Null: that page is not made yet.
	private Panel PageOf(int tab, int pill)
	{
		return tab switch
		{
			0 => pHome, 
			1 => pMacro, 
			2 => pGames, 
			5 => pSettings, 
			PagePerf => perf?.Page(pill), 
			_ => pill switch
			{
				0 => pNagaCustom, 
				1 => pNagaPerf, 
				2 => pNagaLight, 
				_ => pNagaCalib, 
			}, 
		};
	}

	private void SetPills()
	{
		pills.Items = PillsOf(top.Selected);
		pills.Selected = 0;
		((Control)bar).Visible = IsDevice || top.Selected == PagePerf;
		// The profile picker and the on-board memory button belong to a device page only.
		((Control)cbProfile).Visible = IsDevice;
		((Control)btnMore).Visible = IsDevice;
		((Control)bar).Width = ((Control)bar).Width;
		PlacePills();
		lblTitle.Text = TitleOf(top.Selected);
	}

	// ---- The picture first -------------------------------------------------------------------------------

	private readonly Retained.Ahead plan = new Retained.Ahead();

	// The first thing in a page change: the finished picture of the page it leads to goes on the window at once, if
	// there is one that is known to be right (Retained.Early). The change itself follows as always.
	private void PictureFirst(int tab, int pill)
	{
		Retained.Begins();
		Retained.Ahead to = null;
		try
		{
#if UISTRESS
			Retained.Why = !Retained.On ? "off" : app.InGame ? "a game is in front" : (closing || pageHeld || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized || !host.Visible) ? "window not ready"
				: PageOf(tab, pill) == null ? "page not made" : PageOf(tab, pill) == shownPage ? "the page shows already" : (assign.Visible || memPanel.Visible) ? "a panel is open"
				: (tab == PagePerf && !perf.Steady(pill)) ? "a Performance page not read yet" : "the keyboard is on something that goes away";
#endif
			if (MayShowAhead(tab, pill))
			{
				// What the service found out by itself in the meantime, and tells nobody: a line that changes with it
				// is then known to need drawing, and its page gets no picture first.
				lblCalibWarn.Text = LiveLine();
				ShowStatus();
				if (tab == 5 && LogLength() != logLength)
				{
					// The log has lines that its box does not show yet.
					Retained.Touch();
				}
				if (Foresee(tab, pill, clicked: false))
				{
					to = plan;
				}
			}
		}
		catch (Exception ex)
		{
			Cfg.Log("window: picture first: " + ex.Message);
		}
		Retained.Early(to);
	}

	// Not while anything is going on that the picture could not have foreseen.
	private bool MayShowAhead(int tab, int pill)
	{
		if (!Retained.On || closing || pageHeld || app.InGame || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized || !host.Visible)
		{
			return false;
		}
		Panel page = PageOf(tab, pill);
		if (page == null || page == shownPage || assign.Visible || memPanel.Visible)
		{
			return false;
		}
		// The first time a Performance page shows it starts reading the PC, and that changes it.
		if (tab == PagePerf && !perf.Steady(pill))
		{
			return false;
		}
		// The keyboard on something that goes away with the old page moves on to something else, and that shows a ring.
		if (host.ContainsFocus)
		{
			return false;
		}
		return !bar.ContainsFocus || (pills.Focused && (tab == 3 || tab == PagePerf));
	}

	// Tells the plan what the window will show after a change to this page: what a page change does (SetPills,
	// SwitchPage, ShowAutoOff) and how the window then lays itself out, without doing any of it. clicked: with the
	// mouse and the keyboard on the tab or the pill, as a click leaves them, for the pictures made ahead; otherwise
	// where they are now.
	private bool Foresee(int tab, int pill, bool clicked)
	{
		Panel page = PageOf(tab, pill);
		if (page == null || !page.IsHandleCreated)
		{
			return false;
		}
		string[] items = PillsOf(tab);
		bool device = tab == 3, barShown = device || tab == PagePerf, off = device && !app.Auto;
		int w = ClientSize.Width, h = ClientSize.Height;
		// From the top: the tabs, the title, the bar if it shows, the line, and the page in what is left.
		int y = top.Height + titleRow.Height;
		int barTall = barShown ? barHeight + (off ? autoOff.Height : 0) : 0;
		int pageTop = y + barTall + line.Height;
		Size inside = new Size(w, Math.Max(0, h - pageTop));
		plan.Start(this, page);
		plan.Show(bar, barShown);
		if (barShown)
		{
			plan.Place(bar, new Rectangle(0, y, w, barTall), keepsInside: true);
			plan.Show(cbProfile, device);
			plan.Show(btnMore, device);
			plan.Show(memBtn, device);
			plan.Show(autoOff, off);
			if (off)
			{
				plan.Place(autoOff, new Rectangle(0, barHeight, w, autoOff.Height), keepsInside: true);
			}
			plan.Place(pills, PillsAt(items, device, w));
			plan.Look(pills, !clicked ? pills.LookWith(items, pill) : (pill == 0) ? pills.LookAlone(items, 0) : pills.LookClicked(items, pill));
		}
		plan.Place(line, new Rectangle(0, y + barTall, w, line.Height));
		plan.Place(host, new Rectangle(0, pageTop, inside.Width, inside.Height));
		if (shownPage != null && shownPage != page)
		{
			plan.Show(shownPage, false);
		}
		plan.Show(page, true);
		plan.Place(page, new Rectangle(Point.Empty, inside));
		plan.Show(assign, false);
		plan.Show(memPanel, false);
		plan.Look(top, !clicked ? top.LookWith(tab) : (pill == 0) ? top.LookClicked(tab) : top.LookAlone(tab));
		plan.Look(lblTitle, TitleLabel.LookOf(TitleOf(tab)));
		return true;
	}

	// When something in the window last changed, or asked to be drawn again.
	private long stirredAt;

	// Set while the pictures are made ahead: what that changes is its own doing.
	private bool composing;

	// The pages that could not be made ahead since the last page change: not tried again until the next.
	private readonly HashSet<Control> aheadTried = new HashSet<Control>();

	private long aheadTriedAt = -1;

	// The count of changes (Retained.Changes) at which each page was last filled ahead.
	private readonly Dictionary<Control, long> filledAhead = new Dictionary<Control, long>();

	// What Retained.Changes was when the page that shows was last filled.
	private long arrivedAt = -1;

	// A page that was touched while it showed holds things that filling it again may put back (a half-made change, a
	// place in a list): what arriving at it will show is not known until it has been filled ahead and looked at.
	private void LeavePage(Panel old)
	{
		if (old != null && Retained.Changes != arrivedAt)
		{
			Retained.Unsure(old);
			filledAhead.Remove(old);
		}
	}

	// The window can stay open while a game is in front (Settings): none of the pages' pictures stays in memory then.
	private void NoPicturesInGame()
	{
		if (app.InGame)
		{
			Retained.ForgetPages();
		}
	}

	// Something in the window changed (Retained.Stirs): the pictures are looked at again once it has been quiet.
	private void Stirred()
	{
		if (composing)
		{
			return;
		}
		stirredAt = Environment.TickCount64;
		if (warm != null && !warm.Enabled && !closing)
		{
			warm.Interval = 60;
			warm.Start();
		}
	}

	// A little of the work that gets the pictures ready for the page changes one click away: the tabs, and the pills of
	// this tab. Each page is filled with what arriving at it would fill it with, drawn, and put together with everything
	// around it as the change would leave the window. False: nothing is left to do until something changes.
	private bool PicturesAhead()
	{
		aheadWaits = false;
		if (!Retained.On || shownPage == null || pageHeld)
		{
			return false;
		}
		if (dpi.Unsaved || nagaBright.Unsaved)
		{
			// Filling a page ahead also fills what every page shares, and would put the slider back under the key.
			aheadWaits = true;
			return true;
		}
		// The page that shows is looked at once nothing on it has changed for a moment (the mouse moving over it lights
		// up one control after another). The pages a click leads to do not wait for that: they do not show it.
		bool still = Environment.TickCount64 - stirredAt >= 250;
		if (aheadTriedAt != Retained.Changes)
		{
			aheadTriedAt = Retained.Changes;
			aheadTried.Clear();
		}
		long until = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency * 8 / 1000;
		composing = true;
		try
		{
			// The page that shows first: coming back to it needs its picture as it is now.
			bool waits = false;
			if (!aheadTried.Contains(shownPage) && !Retained.UpToDate(this, shownPage))
			{
				if (still)
				{
					if (!Retained.Prepare(this, shownPage, null))
					{
						aheadTried.Add(shownPage);
					}
					return true;
				}
				waits = true;
			}
			int tabNow = top.Selected, pillNow = pills.Selected;
			int pillCount = pills.Items.Length;
			for (int i = 0; i < top.Order.Count + pillCount; i++)
			{
				int tab = (i < top.Order.Count) ? top.Order[i] : tabNow;
				int pill = (i < top.Order.Count) ? 0 : i - top.Order.Count;
				if (tab == tabNow && (i < top.Order.Count || pill == pillNow))
				{
					// The tab that shows leads nowhere, and its other pills come after the tabs.
					continue;
				}
				Panel page = PageOf(tab, pill);
				if (page == null || page == shownPage || aheadTried.Contains(page) || !page.IsHandleCreated || page.Parent != host)
				{
					continue;
				}
				if (tab == PagePerf && !perf.Steady(pill))
				{
					continue;
				}
				if (!Foresee(tab, pill, clicked: true))
				{
					continue;
				}
				if (Retained.Prepared(plan))
				{
					continue;
				}
				// As big as it is going to be: what is on it finds its place now, unseen.
				Rectangle place = plan.Where(page);
				if (page.Bounds != place)
				{
					page.Bounds = place;
				}
				if (!bar.Visible && (tab == 3 || tab == PagePerf))
				{
					// The pills can only be drawn at the size they are going to have.
					pills.Bounds = plan.Where(pills);
				}
				if (!filledAhead.TryGetValue(page, out long filled) || filled != Retained.Changes)
				{
					filledAhead[page] = Retained.Changes;
					LoadAll(tab, pill, ahead: true);
					if (tab == PagePerf)
					{
						perf.FillAhead(pill);
					}
					// What that put on the page has no window yet, and no place.
					MakeWindows(page);
					page.PerformLayout();
				}
				Retained.Draw(page);
				// Filling it may have changed the window around it.
				if (!Foresee(tab, pill, clicked: true) || !Retained.Prepare(this, page, plan))
				{
					aheadTried.Add(page);
				}
				if (System.Diagnostics.Stopwatch.GetTimestamp() > until)
				{
					return true;
				}
			}
			aheadWaits = waits;
			return waits;
		}
		finally
		{
			composing = false;
		}
	}

	// PicturesAhead has nothing to do but wait for the page that shows to be still.
	private bool aheadWaits;

	// When a key, a mouse button or the wheel was last used in the window.
	private long touchedAt;

#if UISTRESS
	// For the bench and the stress test: no picture is waiting to be made ahead.
	internal bool AheadIdle => warm != null && !warm.Enabled;

	// All the pictures that can be made ahead, now.
	internal void AheadNow()
	{
		for (int i = 0; i < 400; i++)
		{
			stirredAt = 0;
			if (!PicturesAhead())
			{
				break;
			}
		}
	}

	internal TopTabs Tabs => top;

	internal Control FastSwitch => tgFastPages;

	internal PillTabs Pills => pills;
#endif

	// A click, a key or the wheel anywhere but on the tabs and the pills may change what the pages show.
	public bool PreFilterMessage(ref Message m)
	{
		// WM_KEYDOWN, WM_SYSKEYDOWN, WM_LBUTTONDOWN to WM_MBUTTONDBLCLK, WM_MOUSEWHEEL, WM_MOUSEHWHEEL
		if (m.Msg is 0x0100 or 0x0104 or 0x020A or 0x020E || (m.Msg >= 0x0201 && m.Msg <= 0x0209))
		{
			touchedAt = Environment.TickCount64;
			if (top.IsHandleCreated && m.HWnd != top.Handle && !(pills.IsHandleCreated && m.HWnd == pills.Handle))
			{
				Retained.Touch();
			}
		}
		else if (m.Msg is 0x02A3 or 0x02A2)
		{
			// WM_MOUSELEAVE, WM_NCMOUSELEAVE: with the mouse gone from a list or a text box, it can be looked at.
			Retained.Retry(shownPage);
			Stirred();
		}
		return false;
	}

	// The page on screen.
	private Panel shownPage;

	// The page area is neither drawn nor laid out: from HoldPage until the new page is in place.
	private bool pageHeld;

	private bool pageUndrawn;

	// Before a page change that also shows or hides the bar above: the old page would be laid out for the new height just to
	// be hidden, and Windows works out what is visible again for every control that comes or goes.
	private void HoldPage()
	{
		if (pageHeld)
		{
			return;
		}
		pageHeld = true;
		host.SuspendLayout();
		pageUndrawn = host.IsHandleCreated && host.Visible;
		if (pageUndrawn)
		{
			Native.PauseDrawing(host.Handle);
		}
	}

	private void ShowPage()
	{
		HoldPage();
		try
		{
			try
			{
				SwitchPage();
			}
			finally
			{
				pageHeld = false;
				host.ResumeLayout(performLayout: true);
			}
			((Control)memBtn).Visible = IsMouse;
			if (top.Selected == PagePerf)
			{
				ShowAutoOff();
				perf.Show(pills.Selected);
			}
			else
			{
				LoadAll(top.Selected, pills.Selected, ahead: false);
			}
			arrivedAt = Retained.Changes;
		}
		finally
		{
			aheadTried.Clear();
			if (pageUndrawn)
			{
				pageUndrawn = false;
				try
				{
					Retained.ShowAll(this, host, shownPage);
				}
				catch (Exception ex)
				{
					Cfg.Log("window: page shown at once: " + ex.Message);
					Native.ResumeDrawing(host.Handle);
				}
			}
			// Whatever happened: no picture shown ahead is left standing for the page.
			Retained.Settle(this);
			NoPicturesInGame();
		}
	}

	private void SwitchPage()
	{
		if (top.Selected == PagePerf)
		{
			// First time in: build the five pages. Nothing is read from the PC until one of them is shown.
			perf ??= new PerfPage(app, (Form)(object)this);
		}
		Panel page = PageOf(top.Selected, pills.Selected);
		StopFinding();
		if (page != shownPage)
		{
			// Pages stay in the window and are only hidden: taking one out and putting it back makes Windows move and lay out
			// every control on it. The new one is there before the old one goes, so nothing shows through.
			Panel old = shownPage;
			LeavePage(old);
			shownPage = page;
			page.Visible = true;
			if (page.Parent != host)
			{
				host.Controls.Add(page);
			}
			old?.Hide();
		}
		((Control)assign).Hide();
		((Control)memPanel).Hide();
	}

	// Windows tools by full path: LiteSynapse runs as administrator, and a bare name is looked up in its own
	// (user-writable) folder first.
	private static string ExplorerPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

	private static Label Lbl(string t, Color? c = null, float size = 10f, bool bold = false)
	{
		return new SmoothLabel
		{
			Text = t,
			AutoSize = true,
			ForeColor = (c ?? Theme.Text),
			BackColor = Color.Transparent,
			Font = Theme.F(size, (FontStyle)(bold ? 1 : 0))
		};
	}

	// On a screen too small for the page, everything can still be scrolled to.
	private static void Scrolls(Panel page)
	{
		page.AutoScroll = true;
		page.AutoScrollMinSize = new Size(page.Controls.Cast<Control>().Max((Control c) => c.Right) + Px(2), page.Controls.Cast<Control>().Max((Control c) => c.Bottom) + Px(20));
		DarkScroll.Apply(page);
	}

	private void BuildHome()
	{
		Card status = new Card { Title = "Is everything working?", Bounds = new Rectangle(Px(24), Px(24), Px(1056), Px(264)) };
		for (int i = 0; i < statusLines.Length; i++)
		{
			statusLines[i] = Lbl("", Theme.Text, 11f);
			statusLines[i].Location = new Point(Px(40), Px(74 + i * 32));
			status.Controls.Add(statusLines[i]);
		}
		statusAutoOn.Click += (object _, EventArgs _) => TurnOnAuto();
		status.Controls.Add(Ui.Fit(statusAutoOn));
		PillButton buttons = Ui.Fit(new PillButton { Text = "CHANGE MOUSE BUTTONS", Primary = true });
		buttons.Click += (object _, EventArgs _) => Goto(3, 0);
		PillButton speed = Ui.Fit(new PillButton { Text = "MAKE GAMES RUN BETTER" });
		speed.Click += (object _, EventArgs _) => Goto(PagePerf, 0);
		status.Controls.AddRange(new Control[2] { buttons, speed });
		Ui.Line(Px(40), Px(210), Px(12), buttons, speed);
		pHome.Controls.Add(status);
		pHome.Controls.Add(NagaCard());
		Scrolls(pHome);
	}

	// The mouse at a glance, across the page: one fact a column. A click anywhere on it opens the Naga page.
	private Card NagaCard()
	{
		Card card = new Card { Title = "Naga Left-Handed Edition", Bounds = new Rectangle(Px(24), Px(304), Px(1056), Px(152)), Cursor = Cursors.Hand };
		(string caption, int x, int width)[] columns = new[] { ("PROFILE", 40, 380), ("DPI", 440, 180), ("POLLING RATE", 640, 180), ("BUTTONS REMAPPED", 840, 176) };
		for (int i = 0; i < homeFacts.Length; i++)
		{
			homeFacts[i] = new HomeFact { Caption = columns[i].caption, Bounds = new Rectangle(Px(columns[i].x), Px(76), Px(columns[i].width), Px(50)) };
			homeFacts[i].Click += (object _, EventArgs _) => Goto(3, 0);
			card.Controls.Add(homeFacts[i]);
		}
		card.Click += (object _, EventArgs _) => Goto(3, 0);
		return card;
	}

	// One fact on the Naga card: a small caption and its value below, drawn the way the card draws its title so the
	// three start on one line (a Label sets its text in by an amount that grows with the font). A value too long
	// for its column, a long profile name, ends in "...".
	private sealed class HomeFact : Control, IRetained
	{
		public string Caption = "";

		public HomeFact()
		{
			SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
			SetStyle(ControlStyles.Selectable, false);
			BackColor = Theme.Card;
		}

		protected override void OnTextChanged(EventArgs e)
		{
			base.OnTextChanged(e);
			Invalidate();
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			Tx.Left(e.Graphics, Caption, Theme.P(8f, FontStyle.Bold), Theme.Dim, new RectangleF(0f, 0f, Width, Theme.Px(16f)));
			// "&" is doubled: alone it would underline the next letter instead of showing.
			Tx.Left(e.Graphics, Text.Replace("&", "&&"), Theme.P(13f, FontStyle.Bold), Theme.Text, new RectangleF(0f, Theme.Px(18f), Width, Theme.Px(30f)));
		}
	}

	private void ShowStatus()
	{
		bool mouse = app.Mouse != null;
		bool synapse = app.Razer.SynapseRunning;
		Line(0, mouse && !app.LiveFailed, !mouse ? "Naga mouse: not found. Check that it is plugged in."
			: app.LiveFailed ? "Naga mouse: connected, but it did not take the profile. Press RESYNC MOUSE in Settings." : "Naga mouse: connected");
		Line(1, app.Auto, app.Auto ? "Automatic game switching: on" : "Automatic game switching: off");
		Line(2, !synapse, !app.Razer.Checked ? "Razer Synapse: not checked yet"
			: synapse ? "Razer Synapse: running at the last check. It can change the mouse buttons." : "Razer Synapse: not running at the last check");
		Line(3, true, "Macros are always off in CS2 and other anti-cheat games.");
		statusAutoOn.Visible = !app.Auto;
		statusAutoOn.Location = new Point(statusLines[1].Right + Px(16), statusLines[1].Top - Px(6));

		void Line(int i, bool good, string text)
		{
			statusLines[i].Text = (good ? "\u2713  " : "\u26A0  ") + text;
			statusLines[i].ForeColor = good ? Theme.Text : Theme.Amber;
		}
	}

	private void ShowAutoOff()
	{
		bool off = IsDevice && !app.Auto;
		autoOff.Visible = off;
		bar.Height = barHeight + (off ? autoOff.Height : 0);
	}

	private void BuildMacro()
	{
		// The whole MACRO page is MacroPage (new/edit/record/import/export). It fills pMacro.
		((Control)pMacro).Padding = new Padding(0);
		macroPage = new MacroPage(app, this);
		((Control)pMacro).Controls.Add((Control)(object)macroPage);
	}

	private void BuildGames()
	{
		((Control)pGames).Padding = new Padding(Px(28), Px(12), Px(20), Px(12));
		Panel bar2 = new Panel
		{
			Dock = (DockStyle)1,
			Height = Px(64),
			BackColor = Theme.Bg
		};
		Panel searchBox = new DrawnPanel
		{
			Location = new Point(0, Px(12)),
			Size = new Size(Px(320), Px(36)),
			BackColor = Color.FromArgb(45, 45, 45)
		};
		((Control)searchBox).Paint += (object _, PaintEventArgs pe) =>
		{
			pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			using Pen pen = new Pen(Color.FromArgb(80, 80, 80), Px(1.6f));
			pe.Graphics.DrawEllipse(pen, Px(11f), Px(10f), Px(11f), Px(11f));
			pe.Graphics.DrawLine(pen, Px(20f), Px(20f), Px(26f), Px(26f));
		};
		((Control)txtSearch).Location = new Point(Px(40), Px(8));
		((Control)txtSearch).Width = Px(270);
		gamesEmpty.Margin = new Padding(Px(24), Px(24), 0, 0);
		txtSearch.PlaceholderText = "Search games";
		((Control)txtSearch).TextChanged += (object? _, EventArgs _) =>
		{
			FilterGames();
			FillNearRows();
		};
		((Control)searchBox).Controls.Add((Control)(object)txtSearch);
		PillButton addGame = Ui.Fit(new PillButton { Text = "+  ADD GAME", Primary = true });
		addGame.Click += (object _, EventArgs _) => AddGame(addGame);
		Label hint = Lbl("When a game here starts, its profile loads by itself.", Theme.Dim, 9.5f);
		bar2.Controls.AddRange(new Control[3] { searchBox, addGame, hint });
		hint.Location = new Point(Ui.Line(Px(336), Px(13), Px(18), addGame), Px(22));
		gamesList.Controls.Add(gamesEmpty);
		((Control)pGames).Controls.Add((Control)(object)gamesList);
		((Control)pGames).Controls.Add((Control)(object)bar2);
		DarkScroll.Apply((Control)(object)gamesList);
		DarkScroll.Apply((Control)(object)txtLog);
		((Control)pGames).Resize += (object? _, EventArgs _) =>
		{
			int width = RowWidth();
			gamesList.SuspendLayout();
			foreach (Control row in GameRows())
			{
				row.Width = width;
			}
			gamesList.ResumeLayout();
		};
	}

	private int RowWidth()
	{
		return Math.Max(Px(500), ((Control)gamesList).ClientSize.Width - SystemInformation.VerticalScrollBarWidth - Px(6));
	}

	// A panel with a Paint handler.
	private sealed class DrawnPanel : Panel, IRetained
	{
	}

	// The line under the title and the bar: it moves when the bar comes and goes. It draws its colour when it is
	// painted, not in the erasing before that. A window that was erased while it waited to be painted and is moved
	// then is not always erased again where it lands (Wine does not), and the line would stay missing there.
	private sealed class LinePanel : Panel, IPlain
	{
		public LinePanel()
		{
			SetStyle(ControlStyles.AllPaintingInWmPaint, true);
		}

	}

	// A row of the games list. Its controls (five windows each, and there can be fifty games) are only made when the
	// row comes near the visible part, see FillNearRows.
	private sealed class GameRowPanel : Panel, IRetained
	{
		public Action Fill;

		public GameRowPanel()
		{
			DoubleBuffered = true;
		}

		public void EnsureFilled()
		{
			Action fill = Fill;
			Fill = null;
			fill?.Invoke();
			Retained.Attach(this);
		}
	}

	private bool fillQueued;

	// Gives the rows in view, and those within a page above and below, their controls.
	private void FillNearRows()
	{
		int page = gamesList.ClientSize.Height;
		// Not Visible: that is false for every row while the page is filled ahead of being shown.
		List<GameRowPanel> near = GameRows().Where((GameRowPanel r) => r.Fill != null && MatchesSearch((GameRule)r.Tag) && r.Bottom > -page && r.Top < 2 * page).ToList();
		foreach (GameRowPanel row in near)
		{
			row.EnsureFilled();
		}
	}

	// From a row's painting, which is no place to make controls.
	private void QueueFillNearRows()
	{
		if (fillQueued || !IsHandleCreated)
		{
			return;
		}
		int page = gamesList.ClientSize.Height;
		if (!GameRows().Any((GameRowPanel r) => r.Fill != null && r.Visible && r.Bottom > -r.Height && r.Top < page + r.Height))
		{
			return;
		}
		fillQueued = true;
		BeginInvoke(() =>
		{
			fillQueued = false;
			FillNearRows();
		});
	}

	private GameRowPanel GameRow(GameRule g)
	{
		GameRowPanel row = new GameRowPanel
		{
			Height = Px(94),
			Width = RowWidth(),
			Tag = g,
			BackColor = Color.FromArgb(24, 24, 24),
			Margin = new Padding(0, 0, 0, Px(8))
		};
		string name = g.Profile ?? "?";
		bool hasExe = g.Exes.Count > 0;
		string exes = hasExe ? string.Join("   •   ", g.Exes) : "No program yet: start the game, then press PICK GAME";
		// Where the controls start. A guess until they are made, for a row that is painted before.
		int controlsLeft = row.Width - Px(280);
		row.Fill = Fill;
		row.Paint += (object _, PaintEventArgs pe) =>
		{
			QueueFillNearRows();
			Graphics graphics = pe.Graphics;
			Theme.Quality(graphics);
			using (GraphicsPath edge = Theme.Round(Theme.Inside(row.Size, 1f), Px(6f)))
			using (Pen line = new Pen(Color.FromArgb(46, 46, 46)))
			{
				graphics.DrawPath(line, edge);
			}
			using (Pen ring = new Pen(Theme.Green, Px(1.6f)))
			{
				graphics.DrawEllipse(ring, Px(18f), Px(26f), Px(40f), Px(40f));
			}
			Tx.Center(graphics, name.Substring(0, Math.Min(1, name.Length)).ToUpperInvariant(), Theme.P(14f, FontStyle.Bold), Theme.Green, new RectangleF(Px(18f), Px(26f), Px(40f), Px(40f)));
			float textWidth = controlsLeft - Px(92f);
			Tx.Left(graphics, "MOUSE PROFILE", Theme.P(8f, FontStyle.Bold), Theme.Dim, new RectangleF(Px(76f), Px(10f), textWidth, Px(14f)));
			Tx.Left(graphics, name, Theme.P(11.5f, FontStyle.Bold), Theme.Text, new RectangleF(Px(76f), Px(26f), textWidth, Px(26f)));
			Tx.Left(graphics, exes, Theme.P(9.5f), hasExe ? Theme.Dim : Theme.Amber, new RectangleF(Px(76f), Px(56f), textWidth, Px(22f)));
		};
		return row;

		void Fill()
		{
			PillButton pick = Ui.Fit(new PillButton { Text = "PICK GAME" }, Px(24));
			PillButton edit = Ui.Fit(new PillButton { Text = "EDIT" }, Px(24));
			PillButton del = Ui.Fit(new PillButton { Text = "REMOVE" }, Px(24));
			// The window's one tooltip: one for each row is a window for each row.
			tips.SetToolTip(pick, "Add a game that is running now");
			tips.SetToolTip(edit, "Type the game's program files");
			tips.SetToolTip(del, "Stop loading this profile by itself");
			row.Disposed += (object _, EventArgs _) =>
			{
				// Or it would keep the buttons of rows that are gone.
				tips.SetToolTip(pick, null);
				tips.SetToolTip(edit, null);
				tips.SetToolTip(del, null);
			};
			pick.Click += (object _, EventArgs _) => PickProgram(g);
			edit.Click += (object _, EventArgs _) => EditPrograms(g);
			del.Click += (object _, EventArgs _) =>
			{
				if (MessageBox.Show(this, "Stop auto-switching to \"" + name + "\"?", "LiteSynapse", MessageBoxButtons.OKCancel) == DialogResult.OK)
				{
					RemoveGame(g);
				}
			};
			// Offered only while a program here is not one LiteSynapse already protects; those are always protected.
			bool known = AntiCheat.IsProtected(g.Profile) || (hasExe && g.Exes.All(AntiCheat.IsProtectedExe));
			Toggle antiCheat = new Toggle { Checked = g.HasAntiCheat, BackColor = row.BackColor, Visible = !known };
			antiCheat.CheckedChanged += () =>
			{
				app.Edit(() => g.HasAntiCheat = antiCheat.Checked);
				SaveGames();
				app.ForceRecheck();
				gamesShown = GamesState();
			};
			Label antiCheatText = Lbl(known ? "Anti-cheat game: macros are off" : "This game has anti-cheat", Theme.Dim, 9.5f);
			row.SuspendLayout();
			row.Controls.AddRange(new Control[5] { pick, edit, del, antiCheat, antiCheatText });
			row.Resize += (object _, EventArgs _) => Place();
			Place();
			row.ResumeLayout();

			void Place()
			{
				int right = Math.Max(pick.Width + edit.Width + del.Width + Px(12), antiCheatText.PreferredWidth + (known ? 0 : Px(50)));
				int x = row.Width - Px(16) - right;
				Ui.Line(x, Px(12), Px(6), pick, edit, del);
				antiCheat.Location = new Point(x, Px(57));
				antiCheatText.Location = new Point(known ? x : (x + Px(50)), Px(60));
				controlsLeft = x;
				row.Invalidate();
			}
		}
	}

	// Only its row goes, and the focus moves to the next one: with a long list the user stays where they were.
	private void RemoveGame(GameRule g)
	{
		List<Control> rows = GameRows().Where((Control r) => MatchesSearch((GameRule)r.Tag)).Cast<Control>().ToList();
		int i = rows.FindIndex((Control r) => r.Tag == g);
		app.Edit(() => app.Games.Remove(g));
		SaveGames();
		if (i >= 0)
		{
			Control next = (i + 1 < rows.Count) ? rows[i + 1] : (i > 0) ? rows[i - 1] : null;
			(next as GameRowPanel)?.EnsureFilled();
			(next?.Controls.OfType<PillButton>().First() ?? (Control)txtSearch).Focus();
			gamesList.Controls.Remove(rows[i]);
			rows[i].Dispose();
		}
		gamesShown = GamesState();
		FilterGames();
	}

	private void PickProgram(GameRule g)
	{
		string exe = PickRunning();
		if (exe != null)
		{
			LinkPrograms(g, new string[1] { exe });
		}
	}

	private void EditPrograms(GameRule g)
	{
		string text = Ui.Prompt(this, g.Profile, "Program files (.exe), separated by commas", string.Join(", ", g.Exes), allowEmpty: true);
		if (text == null)
		{
			return;
		}
		// "cs2", a quoted path pasted from Explorer, a full path: all become "cs2.exe", which is what the
		// game check compares - stored raw they never matched and the game was never detected.
		List<string> exes;
		try
		{
			exes = ProfileOps.CleanExes(text.Split(','));
		}
		catch (OpError ex)
		{
			MessageBox.Show(this, ex.Message, "LiteSynapse");
			return;
		}
		List<string> added = exes.Except(g.Exes, StringComparer.OrdinalIgnoreCase).ToList();
		app.Edit(() => g.Exes = exes.Except(added).ToList());
		app.ForceRecheck();
		LinkPrograms(g, added);
	}

	// A program can load only one profile: linking it here takes it out of the row that had it, and says so.
	private void LinkPrograms(GameRule g, IEnumerable<string> exes)
	{
		List<string> moved = new List<string>();
		foreach (string exe in exes)
		{
			string from = app.LinkExe(g, exe);
			if (from != null)
			{
				moved.Add($"{exe} moved from {from} to {g.Profile}.");
			}
		}
		SaveGames(g.Profile);
		FillGames(g);
		if (moved.Count > 0)
		{
			MessageBox.Show(this, string.Join("\n", moved), "LiteSynapse");
		}
	}

	private void AddGame(Control anchor)
	{
		HashSet<string> used = app.Games.Select((GameRule x) => x.Profile).ToHashSet();
		ContextMenuStrip menu = Ui.Menu();
		menu.Items.Add("New profile for a running game...", null, (object _, EventArgs _) => AddRunningGame());
		foreach (MouseProfile p in app.Store.Mouse.Where((MouseProfile mouseProfile) => !used.Contains(mouseProfile.Name)))
		{
			string name = p.Name;
			((ToolStrip)menu).Items.Add(name, (Image)null, (EventHandler)((object? _, EventArgs _) =>
			{
				GameRule item = new GameRule
				{
					Profile = name
				};
				app.Edit(() => app.Games.Add(item));
				SaveGames();
				// A search that hides the new game would look like nothing was added.
				txtSearch.Text = "";
				FillGames(item);
			}));
		}
		if (menu.Items.Count > 1)
		{
			menu.Items.Insert(1, new ToolStripSeparator());
		}
		menu.Closed += (object? _, ToolStripDropDownClosedEventArgs _) => BeginInvoke((Action)menu.Dispose);
		((ToolStripDropDown)menu).Show(anchor, new Point(0, anchor.Height));
	}

	private void AddRunningGame()
	{
		string exe = PickRunning();
		if (exe == null)
		{
			return;
		}
		txtSearch.Text = "";
		// A game that is here already keeps its profile.
		GameRule rule = app.Games.FirstOrDefault((GameRule g) => g.Exes.Contains(exe, StringComparer.OrdinalIgnoreCase));
		if (rule != null)
		{
			FillGames(rule);
			MessageBox.Show(this, $"{exe} is already in the list, with the profile \"{rule.Profile}\".", "LiteSynapse");
			return;
		}
		app.Edit(() => rule = ProfileOps.AddGameWithProfile(app.Store, app.Games, app.Store.Mouse.FirstOrDefault((MouseProfile p) => p.Name == app.DefaultMouse), exe));
		SaveProfiles();
		LinkPrograms(rule, new string[1] { exe });
	}

	private const string AntiCheatNote = "In CS2 and other anti-cheat games LiteSynapse sends and intercepts no keys at all: " +
		"your buttons come straight from the mouse.";

	private void BuildSettings()
	{
		((Control)pSettings).Padding = new Padding(Px(24));
		Card card = new Card
		{
			Title = "General"
		};
		((Control)card).Dock = (DockStyle)1;
		((Control)card).Height = Px(300);
		Card card2 = card;
		// Which build this is, beside the card's title.
		Label ver = Lbl("LiteSynapse " + AppInfo.Version, Theme.Dim, 9.5f);
		((Control)ver).BackColor = Theme.Card;
		((Control)ver).Location = new Point(Px(40) + (int)Tx.Measure("GENERAL", Theme.P(11f, (FontStyle)0)).Width + Px(18), Px(37));
		((Control)card2).Controls.Add((Control)(object)ver);
		int y = Px(84);
		Row("Run macros anywhere", (Control)(object)tgMacrosEverywhere,
			"OFF: macros run only while a linked game is in front. ON: they also run on the desktop and in work apps. " +
			"A macro runs from any Naga side button you set to it. " + AntiCheatNote);
		Row("Switch profiles automatically when a game starts", (Control)(object)tgAuto, "A game's profile loads when the game starts, and your normal one comes back after.");
		Row("Start LiteSynapse with Windows", (Control)(object)tgStartup, "Starts in the tray when you sign in, without asking for permission.");
		Row("Run selected profiles on the mouse itself", (Control)(object)tgLive, "Writes the profile into the mouse's memory (slots 1-2) and switches to it, so the mouse sends the keys. When LiteSynapse closes, the mouse goes back to your own slot (3-5) if you have used one.");
		Row("Close this window when a game starts", (Control)(object)tgCloseOnGame, "A window on top of a game costs frames. With this on, the window gets out of the way by itself when a linked game comes to the front.");
		tgCloseOnGame.CheckedChanged += () =>
		{
			if (!loading)
			{
				prefs.CloseOnGame = tgCloseOnGame.Checked;
				prefs.Save();
			}
		};
		Row("Fast pages", tgFastPages, "Pages are kept as finished pictures and copied to the screen, which makes changing pages quicker. " +
			"Turn this off if a page ever looks wrong.");
		tgFastPages.CheckedChanged += () =>
		{
			if (!loading)
			{
				prefs.FastPages = tgFastPages.Checked;
				prefs.Save();
				Retained.Use(prefs.FastPages);
				Cfg.Log("window: fast pages " + (prefs.FastPages ? "on" : "off: every page is drawn afresh"));
			}
		};
		tgMacrosEverywhere.CheckedChanged += () =>
		{
			if (!loading)
			{
				app.SetMacrosEverywhere(tgMacrosEverywhere.Checked);
			}
		};
		tgAuto.CheckedChanged += () =>
		{
			if (!loading)
			{
				// Remembered across restarts, and through the same path as the tray's switch.
				app.SetAutoSaved(tgAuto.Checked);
			}
		};
		tgStartup.CheckedChanged += () =>
		{
			if (!loading)
			{
				string error = Service.SetStartup(tgStartup.Checked);
				if (error != null)
				{
					// Show what is really set, and why the switch did not take.
					loading = true;
					try
					{
						tgStartup.Checked = Service.IsStartup();
					}
					finally
					{
						loading = false;
					}
					MessageBox.Show((IWin32Window)(object)this, "Windows would not change the sign-in task: " + error, "LiteSynapse");
				}
			}
		};
		tgLive.CheckedChanged += () =>
		{
			if (!loading)
			{
				app.SetLiveWrite(tgLive.Checked);
				LoadAll();
			}
		};
		Panel btns = new Panel
		{
			Dock = (DockStyle)1,
			Height = Px(54),
			BackColor = Theme.Bg
		};
		PillButton cfg = Ui.Fit(new PillButton { Text = "OPEN CONFIG FOLDER" });
		PillButton rel = Ui.Fit(new PillButton { Text = "RELOAD CONFIG" });
		tips.SetToolTip(cfg, "Shows the folder with your profiles and macros");
		tips.SetToolTip(rel, "Reads the files in that folder again, after you changed one by hand");
		((Control)cfg).Click += (object? _, EventArgs _) =>
		{
			Process.Start(ExplorerPath, Cfg.Dir)?.Dispose();
		};
		((Control)rel).Click += (object? _, EventArgs _) =>
		{
			app.Reload();
			app.Reapply();
			LoadAll();
		};
		PillButton resync = Ui.Fit(new PillButton { Text = "RESYNC MOUSE" });
		// After Razer Synapse ran (it writes its own profiles into the mouse - tilt left and right swapped, other
		// buttons): writes LiteSynapse's profile into the mouse again.
		((Control)resync).Click += async (object? _, EventArgs _) =>
		{
			((Control)resync).Enabled = false;
			((Control)resync).Text = "RESYNCING...";
			string msg;
			try
			{
				msg = await app.ResyncMouseAsync();
			}
			catch (Exception ex)
			{
				msg = "Could not resync: " + ex.Message;
			}
			if (!((Control)this).IsDisposed)
			{
				((Control)resync).Text = "RESYNC MOUSE";
				((Control)resync).Enabled = true;
				LoadLog();
				MessageBox.Show((IWin32Window)(object)this, msg ?? "Resync is already running.", "LiteSynapse");
			}
		};
		Label resyncNote = Lbl("Use this if the buttons do the wrong thing after Razer Synapse ran.", Theme.Dim, 9.5f);
		btns.Controls.AddRange(new Control[4] { cfg, rel, resync, resyncNote });
		resyncNote.Location = new Point(Ui.Line(0, Px(8), Px(12), cfg, rel, resync), Px(17));
		Card card3 = new Card
		{
			Title = "Log"
		};
		((Control)card3).Dock = (DockStyle)5;
		((Control)card3).Padding = new Padding(Px(30), Px(70), Px(30), Px(24));
		Card logCard = card3;
		((Control)logCard).Controls.Add((Control)(object)txtLog);
		((Control)pSettings).Controls.Add((Control)(object)logCard);
		((Control)pSettings).Controls.Add((Control)(object)btns);
		((Control)pSettings).Controls.Add((Control)(object)card2);
		// A window shorter than the switches plus a few lines of log scrolls instead of cutting the card off.
		((ScrollableControl)pSettings).AutoScroll = true;
		((ScrollableControl)pSettings).AutoScrollMinSize = new Size(0, ((Control)card2).Height + ((Control)btns).Height + Px(220));
		DarkScroll.Apply((Control)(object)pSettings);
		void Row(string label, Control c, string note = null)
		{
			Label l = Lbl(label, Theme.Text, 10.5f);
			// Cap the label so its (transparent) background can never reach the toggle column at x=420 and repaint
			// card colour over the switch's left edge - the bug that made the two long-labelled switches look thin.
			// A longer label wraps instead, and the note drops below it.
			((Control)l).MaximumSize = new Size(Px(360), 0);
			((Control)l).Location = new Point(Px(40), y + Px(3));
			c.Location = new Point(Px(420), y);
			((Control)card2).Controls.Add((Control)(object)l);
			((Control)card2).Controls.Add(c);
			// Keep the switch above the label in z-order so nothing is ever painted over it.
			c.BringToFront();
			int labelBottom = y + Px(3) + ((Control)l).PreferredSize.Height;
			int step = Px(62);
			if (note != null)
			{
				// Wrapped, and the row grows to fit: a long note on one line ran off the card, and five rows of
				// fixed height ran off the bottom of it, which hid the last two switches entirely.
				Label n = Lbl(note, Theme.Dim, 9f);
				((Control)n).MaximumSize = new Size(Px(620), 0);
				// The full width also when the text is narrower: sized to the text, the last letters could be cut off.
				((Control)n).MinimumSize = new Size(Px(620), 0);
				int noteY = Math.Max(y + Px(26), labelBottom + Px(4));
				((Control)n).Location = new Point(Px(40), noteY);
				((Control)card2).Controls.Add((Control)(object)n);
				step = Math.Max(step, noteY - y + ((Control)n).PreferredSize.Height + Px(14));
			}
			y += step;
			((Control)card2).Height = y + Px(10);
		}
	}

	private void BuildNaga()
	{
		Panel bottom = new Panel
		{
			Dock = (DockStyle)2,
			Height = Px(104),
			BackColor = Theme.Bg
		};
		((Control)bottom).Controls.AddRange(new Control[3]
		{
			thTop,
			thSide,
			(Control)lblCalibWarn
		});
		// Wide enough for either caption, so the button does not move under the pointer.
		findButton.Width = (int)Math.Max(Tx.Measure(FindCaption, findButton.Font).Width, Tx.Measure(StopCaption, findButton.Font).Width) + Px(40);
		findNote.BackColor = Theme.Bg;
		findButton.Click += (object _, EventArgs _) =>
		{
			if (watch != null)
			{
				StopFinding();
			}
			else
			{
				StartFinding();
			}
		};
		bottom.Controls.AddRange(new Control[2] { findButton, findNote });
		((Control)bottom).Resize += (object? _, EventArgs _) =>
		{
			((Control)thTop).Location = new Point(((Control)bottom).Width / 2 - Px(56), Px(6));
			((Control)thSide).Location = new Point(((Control)bottom).Width / 2 + Px(6), Px(6));
			((Control)lblCalibWarn).Location = new Point(Px(24), Px(72));
			Ui.Line(((Control)thSide).Right + Px(24), Px(14), Px(14), findButton);
			findNote.Location = new Point(findButton.Right + Px(14), Px(21));
			findNote.MaximumSize = new Size(Math.Max(Px(80), bottom.Width - findNote.Left - Px(12)), 0);
		};
		((Control)pNagaCustom).Controls.Add((Control)(object)topView);
		((Control)pNagaCustom).Controls.Add((Control)(object)sideView);
		((Control)pNagaCustom).Controls.Add((Control)(object)bottom);
		thTop.Click += (object _, EventArgs _) => ShowDrawing(side: false);
		thSide.Click += (object _, EventArgs _) => ShowDrawing(side: true);
		topView.EditRequested = OpenAssign;
		sideView.EditRequested = OpenAssign;
		((Control)lblCalibWarn).Click += (object? _, EventArgs _) =>
		{
			if (app.LiveFailed)
			{
				Goto(5, 0);
			}
			else
			{
				Goto(3, 3);
			}
		};
		((Control)pNagaPerf).Padding = new Padding(Px(20));
		Card card = new Card
		{
			Title = "Sensitivity"
		};
		((Control)card).Location = new Point(Px(20), Px(20));
		((Control)card).Size = new Size(Px(580), Px(244));
		Card sens = card;
		Label d1 = Lbl("The number of dots-per-inch (DPI) of mouse movement.", Theme.Text, 10.5f);
		((Control)d1).Location = new Point(Px(40), Px(78));
		Label hd = Lbl("DPI", Theme.Text);
		((Control)hd).Location = new Point(Px(70), Px(120));
		Label hmin = Lbl("100", Theme.Text);
		((Control)hmin).Location = new Point(Px(150), Px(120));
		Label hmax = Lbl("20000", Theme.Text);
		((Control)hmax).Location = new Point(Px(400), Px(120));
		Label badge = new SmoothLabel
		{
			Text = "1",
			Size = new Size(Px(30), Px(30)),
			Location = new Point(Px(40), Px(150)),
			TextAlign = (ContentAlignment)32,
			ForeColor = Color.Black,
			BackColor = Theme.Card,
			Font = Theme.F(10f, (FontStyle)1)
		};
		((Control)badge).Paint += (object _, PaintEventArgs pe) =>
		{
			pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			Theme.Type(pe.Graphics);
			using SolidBrush green = new SolidBrush(Theme.Green);
			pe.Graphics.FillEllipse(green, 0, 0, Px(30) - 1, Px(30) - 1);
			Tx.Center(pe.Graphics, "1", Theme.P(10f, FontStyle.Bold), Color.Black, new RectangleF(0f, 0f, Px(30f), Px(30f)));
		};
		((Control)badge).Text = "";
		((Control)lblDpi).Location = new Point(Px(80), Px(156));
		((Control)dpi).Location = new Point(Px(150), Px(150));
		((Control)dpi).Width = Px(300);
		((Control)dpi).BackColor = Theme.Card;
		ChoiceButton less = new ChoiceButton { Text = "\u2212", Size = new Size(Px(40), Px(30)), Location = new Point(Px(462), Px(149)) };
		less.Click += (object _, EventArgs _) => SetDpi(dpi.Value - dpi.Step);
		ChoiceButton more = new ChoiceButton { Text = "+", Size = new Size(Px(40), Px(30)), Location = new Point(Px(508), Px(149)) };
		more.Click += (object _, EventArgs _) => SetDpi(dpi.Value + dpi.Step);
		foreach (ChoiceButton b in dpiPresets)
		{
			b.Click += (object _, EventArgs _) => SetDpi((int)b.Tag);
		}
		Ui.Line(Px(40), Px(194), Px(8), dpiPresets);
		((Control)sens).Controls.AddRange(new Control[7]
		{
			(Control)d1,
			(Control)hd,
			(Control)hmin,
			(Control)hmax,
			(Control)badge,
			(Control)lblDpi,
			dpi
		});
		sens.Controls.AddRange(new Control[2] { less, more });
		sens.Controls.AddRange(dpiPresets);
		Card card2 = new Card
		{
			Title = "Wired polling rate"
		};
		((Control)card2).Location = new Point(Px(620), Px(20));
		((Control)card2).Size = new Size(Px(520), Px(150));
		Card poll = card2;
		Label d2 = Lbl("The frequency (Hz) of data updates in a second.", Theme.Text, 10.5f);
		((Control)d2).Location = new Point(Px(40), Px(78));
		((Control)poll).Controls.Add((Control)(object)d2);
		for (int i = 0; i < 3; i++)
		{
			((Control)polls[i]).Location = new Point(Px(40 + i * 70), Px(108));
			((Control)poll).Controls.Add((Control)(object)polls[i]);
			((Control)polls[i]).Click += (object? s, EventArgs _) =>
			{
				SetPolling((int)((Control)(ChoiceButton)s).Tag);
			};
		}
		Card card3 = new Card
		{
			Title = "Mouse properties"
		};
		((Control)card3).Location = new Point(Px(620), Px(186));
		((Control)card3).Size = new Size(Px(520), Px(130));
		Card props = card3;
		Panel win = new DrawnPanel
		{
			Location = new Point(Px(40), Px(74)),
			Size = new Size(Px(36), Px(36)),
			BackColor = Theme.Card
		};
		((Control)win).Paint += (object _, PaintEventArgs pe) =>
		{
			using SolidBrush grey = new SolidBrush(Color.FromArgb(190, 190, 190));
			pe.Graphics.FillRectangle(grey, 0, 0, Px(17), Px(17));
			pe.Graphics.FillRectangle(grey, Px(19), 0, Px(17), Px(17));
			pe.Graphics.FillRectangle(grey, 0, Px(19), Px(17), Px(17));
			pe.Graphics.FillRectangle(grey, Px(19), Px(19), Px(17), Px(17));
		};
		LinkLabel link = new SmoothLink
		{
			Text = "Open Windows Mouse Properties",
			AutoSize = true,
			Location = new Point(Px(92), Px(82)),
			LinkColor = Color.White,
			ActiveLinkColor = Theme.Green,
			VisitedLinkColor = Color.White,
			BackColor = Theme.Card,
			Font = Theme.F(10.5f, (FontStyle)0)
		};
		link.LinkClicked += (object _, LinkLabelLinkClickedEventArgs _) =>
		{
			try
			{
				Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "control.exe"), "main.cpl")
				{
					UseShellExecute = true
				})?.Dispose();
			}
			catch
			{
			}
		};
		((Control)props).Controls.AddRange(new Control[2]
		{
			(Control)win,
			(Control)link
		});
		((Control)pNagaPerf).Controls.AddRange(new Control[3]
		{
			(Control)sens,
			(Control)poll,
			(Control)props
		});
		Scrolls(pNagaPerf);
		dpi.Changing += () => ShowDpi(dpi.Value);
		dpi.Committed += () => SetDpi(dpi.Value);
		BuildNagaLighting();
		((Control)pNagaCalib).Padding = new Padding(Px(24));
		Panel cbar = new Panel
		{
			Dock = (DockStyle)1,
			Height = Px(62),
			BackColor = Theme.Bg
		};
		PillButton cbtn = Ui.Fit(new PillButton { Text = "CALIBRATE BUTTONS", Primary = true });
		cbtn.Location = new Point(0, Px(10));
		((Control)cbtn).Click += (object? _, EventArgs _) =>
		{
			UiHost.Calibrate(app, () =>
			{
				if (!closing && !base.IsDisposed)
				{
					LoadAll();
				}
			});
		};
		Label cnote = Lbl("Teach LiteSynapse which key each Naga button sends right now, so it can translate them per game.", Theme.Dim, 9.5f);
		((Control)cnote).Location = new Point(cbtn.Right + Px(20), Px(19));
		((Control)cbar).Controls.AddRange(new Control[2]
		{
			cbtn,
			(Control)cnote
		});
		Theme.StyleGrid(gridCalib);
		gridCalib.AllowUserToAddRows = false;
		gridCalib.ReadOnly = true;
		// Tab leaves the table instead of walking its cells.
		gridCalib.StandardTab = true;
		gridCalib.AutoSizeColumnsMode = (DataGridViewAutoSizeColumnsMode)16;
		gridCalib.Columns.Add("b", "BUTTON");
		gridCalib.Columns.Add("k", "KEY THE MOUSE SENDS");
		((Control)pNagaCalib).Controls.Add((Control)(object)gridCalib);
		((Control)pNagaCalib).Controls.Add((Control)(object)cbar);
		cbar.TabIndex = 0;
		gridCalib.TabIndex = 1;
		DarkScroll.Apply((Control)(object)gridCalib);
	}

	private void ShowDrawing(bool side)
	{
		topView.Visible = !side;
		sideView.Visible = side;
		thTop.Selected = !side;
		thSide.Selected = side;
		thTop.Invalidate();
		thSide.Invalidate();
		assign.Hide();
	}

	// The DPI the picker shows: its number and the preset that has it.
	private void ShowDpi(int value)
	{
		lblDpi.Text = value.ToString();
		foreach (ChoiceButton b in dpiPresets)
		{
			b.Selected = (int)b.Tag == value;
		}
	}

	private void SetDpi(int value)
	{
		MouseProfile p = MP;
		if (p == null)
		{
			return;
		}
		dpi.Value = value;
		ShowDpi(dpi.Value);
		app.Edit(() =>
		{
			p.Dpi = dpi.Value;
			if (p.DpiStages.Count > 0 && p.DpiActive >= 1 && p.DpiActive <= p.DpiStages.Count)
			{
				p.DpiStages[p.DpiActive - 1] = dpi.Value;
			}
		});
		// The service's path: saved under its lock, the live slot rewritten, and the DPI sent only to a slot
		// LiteSynapse may change (never to the user's own slot while live profiles are on).
		SaveProfiles(p.Name);
		app.ApplyMousePerformance();
	}

	// Mouse lighting: effect, colour and brightness for the whole mouse (wheel, logo and side buttons together), saved in
	// the profile and written with it into the mouse's memory.
	private readonly List<ChoiceButton> nagaEffects = new List<ChoiceButton>();

	private readonly List<ChoiceButton> nagaColors = new List<ChoiceButton>();

	private static readonly (string Name, string Color)[] NagaPalette = new (string, string)[]
	{
		("GREEN", "#00FF00"), ("RED", "#FF0000"), ("BLUE", "#0000FF"), ("WHITE", "#FFFFFF"),
		("PURPLE", "#8000FF"), ("ORANGE", "#FF6000"), ("CYAN", "#00FFFF")
	};

	private void BuildNagaLighting()
	{
		((Control)pNagaLight).Padding = new Padding(Px(20));
		Card effect = new Card { Title = "Effect" };
		((Control)effect).Location = new Point(Px(20), Px(20));
		((Control)effect).Size = new Size(Px(570), Px(140));
		Card color = new Card { Title = "Color" };
		((Control)color).Location = new Point(Px(20), Px(176));
		((Control)color).Size = new Size(Px(570), Px(180));
		Card bright = new Card { Title = "Brightness" };
		((Control)bright).Location = new Point(Px(610), Px(20));
		((Control)bright).Size = new Size(Px(530), Px(190));
		for (int i = 0; i < MouseLighting.Effects.Length; i++)
		{
			string id = MouseLighting.Effects[i];
			ChoiceButton b = new ChoiceButton { Text = id.ToUpperInvariant(), Tag = id, Size = new Size(Px(112), Px(32)), Location = new Point(Px(40 + i * 122), Px(78)) };
			((Control)b).Click += (object _, EventArgs _) => EditNagaLighting((MouseLightingSettings s) => s.Effect = id, zones: false);
			nagaEffects.Add(b);
			((Control)effect).Controls.Add((Control)(object)b);
		}
		for (int i = 0; i <= NagaPalette.Length; i++)
		{
			bool custom = i == NagaPalette.Length;
			ChoiceButton b = new ChoiceButton
			{
				Text = custom ? "CUSTOM" : NagaPalette[i].Name,
				Tag = custom ? "" : NagaPalette[i].Color,
				Size = new Size(Px(112), Px(32)),
				Location = new Point(Px(40 + i % 4 * 122), Px(78 + i / 4 * 42))
			};
			((Control)b).Click += (object s, EventArgs _) =>
			{
				string pick = (string)((Control)s).Tag;
				if (pick.Length == 0)
				{
					using ColorDialog dlg = new ColorDialog { FullOpen = true };
					if (MouseLighting.TryParseColor(MP?.Lighting?.Color, out byte r, out byte g, out byte bl))
					{
						dlg.Color = Color.FromArgb(r, g, bl);
					}
					if (dlg.ShowDialog(this) != DialogResult.OK)
					{
						return;
					}
					pick = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
				}
				EditNagaLighting((MouseLightingSettings l) => l.Color = pick, zones: false);
			};
			nagaColors.Add(b);
			((Control)color).Controls.Add((Control)(object)b);
		}
		((Control)nagaBrightOn).Location = new Point(Px(176), Px(32));
		((Control)nagaBright).Location = new Point(Px(36), Px(100));
		((Control)nagaBright).Width = Px(460);
		((Control)nagaBright).BackColor = Theme.Card;
		((Control)bright).Controls.Add((Control)(object)nagaBrightOn);
		((Control)bright).Controls.Add((Control)(object)nagaBright);
		nagaBright.Committed += () => EditNagaLighting((MouseLightingSettings s) => s.Brightness = nagaBright.Value, zones: true);
		nagaBrightOn.CheckedChanged += () =>
		{
			if (!loading)
			{
				EditNagaLighting((MouseLightingSettings s) => s.SwitchLight(nagaBrightOn.Checked), zones: true);
			}
		};
		((Control)pNagaLight).Controls.AddRange(new Control[3] { effect, color, bright });
		Scrolls(pNagaLight);
	}

	// zones: the change also applies to a zone with settings of its own (brightness). Otherwise the whole mouse gets one look.
	private void EditNagaLighting(Action<MouseLightingSettings> change, bool zones)
	{
		MouseProfile p = MP;
		if (p == null || loading)
		{
			return;
		}
		app.Edit(() =>
		{
			// A changed copy, swapped in: the device worker may be reading the old one.
			MouseLightingSettings s = p.Lighting?.Snapshot() ?? new MouseLightingSettings();
			change(s);
			if (!zones)
			{
				s.Zones = null;
			}
			else if (s.Zones != null)
			{
				foreach (string zone in s.Zones.Keys.ToList())
				{
					MouseLightingSettings z = s.Zones[zone]?.Snapshot();
					if (z != null)
					{
						change(z);
					}
					s.Zones[zone] = z;
				}
			}
			p.Lighting = s;
		});
		SaveProfiles();
		string error = app.ApplyMouseLighting(p);
		if (error != null)
		{
			MessageBox.Show((IWin32Window)(object)this, error, "LiteSynapse");
		}
		bool was = loading;
		loading = true;
		try
		{
			ShowNagaLighting(p);
		}
		finally
		{
			loading = was;
		}
	}

	private void ShowNagaLighting(MouseProfile p)
	{
		MouseLightingSettings s = p.Lighting ?? new MouseLightingSettings();
		foreach (ChoiceButton b in nagaEffects)
		{
			b.Selected = string.Equals((string)((Control)b).Tag, s.Effect, StringComparison.OrdinalIgnoreCase);
		}
		bool colored = MouseLighting.NeedsColor(s.Effect);
		bool known = NagaPalette.Any(((string Name, string Color) c) => string.Equals(c.Color, s.Color, StringComparison.OrdinalIgnoreCase));
		foreach (ChoiceButton b in nagaColors)
		{
			string tag = (string)((Control)b).Tag;
			b.Selected = colored && (tag.Length == 0 ? !known : string.Equals(tag, s.Color, StringComparison.OrdinalIgnoreCase));
			((Control)b).Enabled = colored;
		}
		nagaBright.Value = s.Brightness;
		nagaBrightOn.Checked = s.Brightness > 0;
	}

	private void BuildMemory()
	{
		memSlots = SafeOnboardNames();
		((Control)memPanel).Paint +=(object? _, PaintEventArgs pe) =>
		{
			Graphics graphics = pe.Graphics;
			Theme.Quality(graphics);
			Pen val = new Pen(Color.FromArgb(90, 90, 90));
			try
			{
				Theme.Frame(graphics, val, ((Control)memPanel).Width, ((Control)memPanel).Height);
			}
			finally
			{
				((IDisposable)val)?.Dispose();
			}
			SolidBrush val2 = new SolidBrush(Color.FromArgb(34, 34, 34));
			try
			{
				graphics.FillRectangle((Brush)(object)val2, 1, 1, ((Control)memPanel).Width - 2, Px(42));
			}
			finally
			{
				((IDisposable)val2)?.Dispose();
			}
			Font val3 = Theme.P(10f, (FontStyle)0);
			try
			{
				Tx.Center(graphics, "On-Board Memory", val3, Color.Silver, new RectangleF(0f, 0f, ((Control)memPanel).Width, Px(44f)));
			}
			finally
			{
			}
			Pen val4 = new Pen(Color.Silver, Px(1.6f));
			try
			{
				graphics.DrawLine(val4, ((Control)memPanel).Width - Px(30), Px(15), ((Control)memPanel).Width - Px(18), Px(27));
				graphics.DrawLine(val4, ((Control)memPanel).Width - Px(18), Px(15), ((Control)memPanel).Width - Px(30), Px(27));
			}
			finally
			{
				((IDisposable)val4)?.Dispose();
			}
			for (int i = 1; i <= 5; i++)
			{
				float num = Px(60 + (i - 1) * 56) + Px(14);
				Icons.SdCard(graphics, Px(22f), num - Px(9f), Px(1f), (i <= 2) ? Color.FromArgb(120, 120, 120) : Color.FromArgb(215, 215, 215), SlotColors[i]);
			}
		};
		((Control)memPanel).MouseClick += (object? _, MouseEventArgs me) =>
		{
			if (me.Y < Px(44) && me.X > ((Control)memPanel).Width - Px(44))
			{
				ToggleMemory();
			}
		};
		for (int s = 1; s <= 5; s++)
		{
			DarkCombo darkCombo = new DarkCombo();
			((Control)darkCombo).Location = new Point(Px(64), Px(60 + (s - 1) * 56));
			((Control)darkCombo).Width = Px(340);
			((Control)darkCombo).BackColor = Color.FromArgb(24, 24, 24);
			((Control)darkCombo).Enabled = s > 2;
			DarkCombo c = darkCombo;
			memCombos[s] = c;
			((Control)memPanel).Controls.Add((Control)(object)c);
			int slot = s;
			c.SelectedIndexChanged += () =>
			{
				if (!loading)
				{
					MemoryPick(slot);
				}
			};
		}
		((Control)memPanel).Controls.Add((Control)(object)memStatus);
		((Control)memPanel).Height = Px(424);
	}

	private void ToggleMemory()
	{
		if (((Control)memPanel).Visible)
		{
			((Control)memPanel).Hide();
			memBtn.Focus();
			return;
		}
		memSlots = SafeOnboardNames();
		loading = true;
		try
		{
			for (int s = 1; s <= 5; s++)
			{
				DarkCombo c = memCombos[s];
				c.Items.Clear();
				if (s <= 2)
				{
					c.Items.Add("LiteSynapse live slot");
					c.SelectedIndex = 0;
					continue;
				}
				c.Items.Add(NoSlotProfile);
				c.Items.AddRange(app.Store.Mouse.Select((MouseProfile p) => p.Name).Cast<object>().ToList());
				ShowSlot(s);
			}
		}
		finally
		{
			loading = false;
		}
		if (!memBusy)
		{
			memStatus.ForeColor = Theme.Dim;
			memStatus.Text = "Pick a profile to write it into that slot. The mouse's Cycle Up Profile button switches between slots. This replaces whatever is stored in the slot.";
		}
		PlacePanels();
		memPanel.BringToFront();
		memPanel.Show();
		memCombos[3].Focus();
	}

	// Puts a slot's dropdown back to what is really stored there: it has already moved to the pick when a write is
	// refused, cancelled or fails.
	private void ShowSlot(int slot)
	{
		bool was = loading;
		loading = true;
		try
		{
			DarkCombo c = memCombos[slot];
			c.SelectedItem = (memSlots.TryGetValue(slot.ToString(), out string stored) && c.Items.Contains(stored)) ? stored : NoSlotProfile;
		}
		finally
		{
			loading = was;
		}
	}

	private void SetMemoryBusy(bool busy)
	{
		memBusy = busy;
		for (int slot = 3; slot <= 5; slot++)
		{
			memCombos[slot].Enabled = !busy;
		}
	}

	private const string NoSlotProfile = "Select a profile";

	private void MemoryPick(int slot)
	{
		string name = memCombos[slot].SelectedItem as string;
		if (memBusy || !app.Store.Mouse.Any((MouseProfile x) => x.Name == name))
		{
			ShowSlot(slot);
			return;
		}
		if (app.Mouse == null)
		{
			ShowSlot(slot);
			memStatus.ForeColor = Theme.Amber;
			memStatus.Text = "Naga not found. Check that it is plugged in.";
			return;
		}
		if (MessageBox.Show(this, $"Write \"{name}\" into slot {slot} ({OnboardMemory.SlotNames[slot]})?\n\nThis replaces what is stored in that slot on the mouse.", "On-Board Memory", MessageBoxButtons.OKCancel) != DialogResult.OK)
		{
			ShowSlot(slot);
			return;
		}
		SetMemoryBusy(true);
		memStatus.ForeColor = Theme.Dim;
		memStatus.Text = "Writing...";
		// The service writes on its device worker (never alongside a profile switch) and records the slot's
		// content in data/onboard.json; it also logs the result.
		app.WriteOnboardSlot(slot, name, (string s) => SafeBeginInvoke(() => memStatus.Text = s + "...")).ContinueWith((Task<string> t) =>
		{
			string err = t.IsFaulted ? t.Exception.GetBaseException().Message : t.Result;
			SafeBeginInvoke(() =>
			{
				SetMemoryBusy(false);
				memSlots = SafeOnboardNames();
				ShowSlot(slot);
				if (memPanel.Visible)
				{
					memCombos[slot].Focus();
				}
				memStatus.ForeColor = (err == null) ? Theme.Green : Theme.Amber;
				memStatus.Text = (err == null)
					? $"Wrote \"{name}\" to slot {slot} ({OnboardMemory.SlotNames[slot]}). Press Cycle Up Profile on the mouse to use it."
					: "Failed: " + err;
			});
		}, TaskScheduler.Default);
	}

	// What data/onboard.json records for each slot (slot number -> profile name).
	private Dictionary<string, string> SafeOnboardNames()
	{
		try
		{
			return app.OnboardNames ?? new Dictionary<string, string>();
		}
		catch (Exception ex)
		{
			Cfg.Log("onboard slots: " + ex.Message);
			return new Dictionary<string, string>();
		}
	}

	// For callbacks from the device worker: the window may have closed in the meantime.
	private void SafeBeginInvoke(Action action)
	{
		try
		{
			if (base.IsHandleCreated && !base.IsDisposed)
			{
				base.BeginInvoke(action);
			}
		}
		catch (InvalidOperationException)
		{
		}
	}

	// changedMouse: the mouse profile that was edited, for the service to put on the mouse again.
	private void SaveProfiles(string changedMouse = null)
	{
		Ui.TrySave(this, "profiles", () => app.SaveProfiles(changedMouse));
	}

	private void SaveGames(string changedProfile = null)
	{
		Ui.TrySave(this, "games", () => app.SaveGames(changedProfile));
	}

	private void SelectProfile(string name)
	{
		app.SelectMouse(name);
		LoadAll();
	}

	private void SetPolling(int hz)
	{
		MouseProfile p = MP;
		if (p != null)
		{
			p.PollingRate = hz;
			SaveProfiles(p.Name);
			LoadAll();
			app.ApplyMousePerformance();
		}
	}

	private static string ButtonName(string id)
	{
		return MouseTopView.Items.FirstOrDefault((Callout x) => x.Id == id)?.Default ?? ("Side button " + id.Substring(4));
	}

	private bool assignRight;

	// The button editor and the on-board memory panel, inside the window at any size.
	private void PlacePanels()
	{
		if (base.WindowState == FormWindowState.Minimized)
		{
			return;
		}
		assign.Height = Math.Min(AssignPanel.PanelHeight, host.Height - Px(24));
		assign.Location = new Point(assignRight ? (host.Width - assign.Width - Px(24)) : Px(24), Px(12));
		memPanel.Location = new Point(Math.Max(Px(10), host.Width - memPanel.Width - Px(24)), Px(12));
	}

	private void OpenAssign(string id)
	{
		MouseProfile p = MP;
		if (p == null)
		{
			return;
		}
		StopFinding();
		Callout c = MouseTopView.Items.FirstOrDefault((Callout x) => x.Id == id);
		// On the other side of the drawing, so the labels next to the clicked one stay in view.
		assignRight = c?.Left ?? (int.Parse(id.Substring(4)) <= 6);
		PlacePanels();
		assign.Open(id, ButtonName(id), p.Buttons.TryGetValue(id, out KeyTarget t) ? t : null, BaseLabel(id), c == null || c.Editable);
	}

	// ---- Find a button ---------------------------------------------------------------------------------------

	private const string FindCaption = "FIND A BUTTON";

	private const string StopCaption = "STOP";

	// Set only while FIND A BUTTON waits for a press. The window losing the focus ends it, so never with a game in front.
	private ButtonWatch watch;

	private void StartFinding()
	{
		assign.Hide();
		if (app.Mouse == null)
		{
			findNote.Text = "Naga not found. Check that it is plugged in.";
			return;
		}
		watch = new ButtonWatch(app.Engine, SafeBeginInvoke)
		{
			Pressed = ShowPressed,
			MiddleClicked = () => ShowFound(InputEngine.ButtonIds.Where((string id) => ButtonFinder.Sends(MP, id)?.Key == KeyTarget.MouseMiddle).ToList(), "a middle click"),
			Cancelled = StopFinding,
			TimedOut = () =>
			{
				StopFinding();
				findNote.Text = "No key arrived. A button that sends no key cannot be found.";
			}
		};
		watch.Start();
		findButton.Text = StopCaption;
		findNote.Text = "Press the button on the mouse. Esc stops.";
	}

	private void StopFinding()
	{
		if (watch != null)
		{
			watch.Stop();
			watch = null;
			findButton.Text = FindCaption;
			findNote.Text = "";
		}
	}

	protected override void OnDeactivate(EventArgs e)
	{
		base.OnDeactivate(e);
		StopFinding();
	}

	private void ShowPressed(IReadOnlySet<(int Sc, bool Ext)> down)
	{
		// The mouse sends the profile's keys while it runs the profile itself, and its calibrated ones otherwise.
		List<string> ids = (app.LiveWrite && !app.LiveFailed)
			? ButtonFinder.Match(InputEngine.ButtonIds, (string id) => ButtonFinder.Sends(MP, id), Scan, down)
			: InputEngine.ButtonIds.Where((string id) => app.Base.TryGetValue(id, out BaseKey b) && down.Contains((b.Sc, b.Ext))).ToList();
		ShowFound(ids, string.Join(" + ", down.Select(((int Sc, bool Ext) k) => Program.KeyName(k.Sc, k.Ext))));

		static (int, bool) Scan(string key)
		{
			int vk = Keys2.Vk(key);
			Native.KEYBDINPUT k = Native.KeyInput(vk, Keys2.IsExt(vk), down: true).u.ki;
			return (k.sc, (k.flags & 1) != 0);
		}
	}

	private void ShowFound(List<string> ids, string sent)
	{
		StopFinding();
		if (ids.Count == 0)
		{
			findNote.Text = $"The mouse sent {sent}, but no button in this profile does.";
			return;
		}
		bool side = ids[0].StartsWith("Side");
		ShowDrawing(side);
		MouseView view = side ? sideView : topView;
		view.Focus();
		view.ShowFound(ids);
		findNote.Text = "It is " + string.Join(" or ", ids.Select(ButtonName)) + ".";
	}

	private void SaveButton(string id, KeyTarget target)
	{
		MouseProfile p = MP;
		if (p != null)
		{
			// Under the lock: the device worker clones the profile under this same lock, so the button map can't be
			// mutated while it is being enumerated for an onboard write.
			app.Edit(delegate
			{
				if (target == null)
				{
					p.Buttons.Remove(id);
				}
				else
				{
					p.Buttons[id] = target;
				}
			});
			SaveProfiles();
			app.ApplyNames(app.ActiveMouse, app.InGame);
			LoadAll();
		}
	}

	private void ShowMoreMenu()
	{
		string cur = (string)cbProfile.SelectedItem;
		ContextMenuStrip menu = Ui.Menu();
		// Disposed once closed (after its item's click has run): a new menu per click used to stay behind.
		menu.Closed += (object? _, ToolStripDropDownClosedEventArgs _) => BeginInvoke((Action)menu.Dispose);
		((ToolStrip)menu).Items.Add("Add", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			AddProfile();
		}));
		((ToolStrip)menu).Items.Add("Import", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			ImportProfiles();
		}));
		if (cur == null)
		{
			((ToolStripDropDown)menu).Show((Control)(object)btnMore, new Point(0, ((Control)btnMore).Height));
			return;
		}
		((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripSeparator());
		ToolStripMenuItem lg = new ToolStripMenuItem("Linked Games")
		{
			Enabled = false,
			ForeColor = Color.White
		};
		((ToolStrip)menu).Items.Add((ToolStripItem)(object)lg);
		List<GameRule> rules = app.Games.Where((GameRule g) => g.Profile == cur).ToList();
		foreach (GameRule r in rules)
		{
			((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripMenuItem((r.Exes.Count > 0) ? string.Join(", ", r.Exes) : "(no program set)", (Image)null, (EventHandler)((object? _, EventArgs _) =>
			{
				Goto(2, 0);
			}))
			{
				ForeColor = Theme.Green
			});
		}
		if (rules.Count == 0)
		{
			((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripMenuItem("(none)")
			{
				Enabled = false
			});
		}
		((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripSeparator());
		bool isStart = cur == StartingProfile;
		((ToolStrip)menu).Items.Add((ToolStripItem)(isStart ? new ToolStripMenuItem("✓  Starting profile")
		{
			Enabled = false
		} : new ToolStripMenuItem("Set as starting profile", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			SetStartingProfile(cur);
		}))));
		((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripSeparator());
		((ToolStrip)menu).Items.Add("Rename", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			RenameProfile(cur);
		}));
		((ToolStrip)menu).Items.Add("Duplicate", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			DuplicateProfile(cur);
		}));
		((ToolStrip)menu).Items.Add("Export", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			ExportProfile(cur);
		}));
		((ToolStrip)menu).Items.Add((ToolStripItem)new ToolStripSeparator());
		((ToolStrip)menu).Items.Add("Reset", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			ResetProfile(cur);
		}));
		((ToolStrip)menu).Items.Add("Delete", (Image)null, (EventHandler)((object? _, EventArgs _) =>
		{
			DeleteProfile(cur);
		}));
		((ToolStripDropDown)menu).Show((Control)(object)btnMore, new Point(0, ((Control)btnMore).Height));
	}

	private bool TellIfTaken(string n)
	{
		if (!NameTaken(n))
		{
			return false;
		}
		MessageBox.Show((IWin32Window)(object)this, $"There is already a profile called \"{n}\".", "LiteSynapse");
		return true;
	}

	private bool NameTaken(string n)
	{
		return app.Store.Mouse.Any((MouseProfile p) => p.Name == n);
	}

	private void SetStartingProfile(string name)
	{
		app.SetDefaults(name);
		if (!app.InGame)
		{
			app.ForceRecheck();
			app.ApplyNames(name, inGame: false);
		}
		LoadAll();
	}

	private void AddProfile()
	{
		string n = Ui.Prompt((IWin32Window)(object)this, "New profile", "Profile name", "New profile");
		if (n != null && TellIfTaken(n))
		{
			return;
		}
		if (n != null)
		{
			MouseProfile added = new MouseProfile
			{
				Name = n,
				Dpi = (MP?.Dpi ?? 800),
				PollingRate = (MP?.PollingRate ?? 1000),
				// Without its own the mouse would keep the light of the profile that was in that slot before.
				Lighting = MP?.Lighting?.Snapshot() ?? new MouseLightingSettings()
			};
			app.Edit(() => app.Store.Mouse.Add(added));
			SaveProfiles();
			SelectProfile(n);
		}
	}

	private void ImportProfiles()
	{
		OpenFileDialog dlg = new OpenFileDialog
		{
			Filter = "Profiles (*.synapse4;*.xml;*.json)|*.synapse4;*.xml;*.json",
			Multiselect = true
		};
		try
		{
			if ((int)((CommonDialog)dlg).ShowDialog((IWin32Window)(object)this) != 1)
			{
				return;
			}
			try
			{
				string result = Importer.Run(((FileDialog)dlg).FileNames);
				app.Reload();
				app.Reapply();
				LoadAll();
				MessageBox.Show((IWin32Window)(object)this, result, "LiteSynapse");
			}
			catch (Exception ex)
			{
				MessageBox.Show((IWin32Window)(object)this, "Import failed: " + ex.Message, "LiteSynapse");
			}
		}
		finally
		{
			((IDisposable)dlg)?.Dispose();
		}
	}

	private void RenameProfile(string cur)
	{
		string n = Ui.Prompt((IWin32Window)(object)this, "Rename profile", "New name", cur);
		if (n == null || n == cur || TellIfTaken(n))
		{
			return;
		}
		try
		{
			app.RenameMouse(cur, n);
		}
		catch (Exception ex) when (ex is OpError || ex is IOException || ex is UnauthorizedAccessException)
		{
			MessageBox.Show((IWin32Window)(object)this, ex.Message, "LiteSynapse");
		}
		LoadAll();
	}

	private void DuplicateProfile(string cur)
	{
		string n = cur + " copy";
		int i = 2;
		while (NameTaken(n))
		{
			n = $"{cur} copy {i++}";
		}
		MouseProfile c = ProfileOps.Clone(app.Store.Mouse.First((MouseProfile p) => p.Name == cur));
		c.Name = n;
		app.Edit(() => app.Store.Mouse.Add(c));
		SaveProfiles();
		SelectProfile(n);
	}

	private void ExportProfile(string cur)
	{
		SaveFileDialog dlg = new SaveFileDialog
		{
			FileName = ProfileOps.SafeFileName(cur) + ".json",
			Filter = "JSON (*.json)|*.json"
		};
		try
		{
			if ((int)((CommonDialog)dlg).ShowDialog((IWin32Window)(object)this) == 1)
			{
				MouseProfile p = app.Store.Mouse.First((MouseProfile x) => x.Name == cur);
				File.WriteAllText(((FileDialog)dlg).FileName, JsonSerializer.Serialize(p, new JsonSerializerOptions
				{
					WriteIndented = true,
					TypeInfoResolver = AppJsonContext.Default
				}));
			}
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "Export failed: " + ex.Message, "LiteSynapse");
		}
		finally
		{
			((IDisposable)dlg)?.Dispose();
		}
	}

	private void ResetProfile(string cur)
	{
		if ((int)MessageBox.Show((IWin32Window)(object)this, "Reset \"" + cur + "\"? Button changes in this profile will be cleared.", "LiteSynapse", (MessageBoxButtons)1) != 1)
		{
			return;
		}
		// Under the lock, so the device worker (which clones the profile under the same lock) never enumerates the
		// map while it is being cleared.
		app.Edit(delegate
		{
			app.Store.Mouse.First((MouseProfile p) => p.Name == cur).Buttons.Clear();
		});
		SaveProfiles();
		app.ApplyNames(app.ActiveMouse, app.InGame);
		LoadAll();
	}

	private void DeleteProfile(string cur)
	{
		if (cur == StartingProfile)
		{
			MessageBox.Show((IWin32Window)(object)this, "\"" + cur + "\" is the starting profile (used when LiteSynapse starts and when no game is running). Choose another starting profile first, then delete this one.", "LiteSynapse");
		}
		else
		{
			if ((int)MessageBox.Show((IWin32Window)(object)this, "Delete \"" + cur + "\"?", "LiteSynapse", (MessageBoxButtons)1) != 1)
			{
				return;
			}
			app.Edit(() =>
			{
				app.Store.Mouse.RemoveAll((MouseProfile p) => p.Name == cur);
				app.Games.RemoveAll((GameRule g) => g.Profile == cur);
			});
			if (app.ActiveMouse == cur)
			{
				app.ApplyNames(app.DefaultMouse, inGame: false);
			}
			SaveProfiles();
			SaveGames();
			app.ForceRecheck();
			LoadAll();
		}
	}

	// What a button with nothing set in the profile sends: the factory key a slot write puts there, or with live profiles
	// off the key the mouse was calibrated with. null when that is not known.
	private string BaseLabel(string id)
	{
		return app.LiveWrite ? KeyLabels.Factory(id) : CalibratedLabel(id);
	}

	private string CalibratedLabel(string id)
	{
		return app.Base.TryGetValue(id, out BaseKey b) ? Program.KeyName(b.Sc, b.Ext) : null;
	}

	private string LiveLine()
	{
		if (!app.LiveWrite)
		{
			if (app.Base.Count != 0)
			{
				return "";
			}
			return "\u26A0  Buttons aren't calibrated yet, so remapping is off. Click here to calibrate.";
		}
		if (app.LiveStatus.Length <= 0)
		{
			return "";
		}
		return app.LiveFailed ? ("\u26A0  " + app.LiveStatus + ". Press RESYNC MOUSE in Settings.") : ("\u2713  " + app.LiveStatus);
	}

	private void Sync()
	{
		if (app.ActiveMouse != lastMouse)
		{
			LoadAll();
		}
		else
		{
			// Switching turned on or off, or a device that came or went: no profile change goes with it.
			lblCalibWarn.Text = LiveLine();
			ShowStatus();
			ShowAutoOff();
			if (top.Selected == 5)
			{
				ShowSettingsState();
			}
		}
	}

	// The switches the tray can change too, or that cost nothing to read.
	private void ShowSettingsState()
	{
		bool was = loading;
		loading = true;
		try
		{
			tgAuto.Checked = app.Auto;
			tgLive.Checked = app.LiveWrite;
			tgCloseOnGame.Checked = prefs.CloseOnGame;
			tgFastPages.Checked = prefs.FastPages;
			tgMacrosEverywhere.Checked = app.MacrosEverywhere;
			tgStartup.Checked = Service.IsStartup();
		}
		finally
		{
			loading = was;
		}
	}

	// After something was changed: what the pages show may be something else now.
	private void LoadAll()
	{
		Retained.Touch();
		LoadAll(top.Selected, pills.Selected, ahead: false);
	}

	// The count of changes (Retained.Changes) at which what every page shares was last filled.
	private long sharedAt = -1;

	// Fills the page that shows; or, ahead, a page that does not show yet with what arriving at it would fill it with.
	private void LoadAll(int tab, int pill, bool ahead)
	{
		loading = true;
		try
		{
			if (!ahead || sharedAt != Retained.Changes)
			{
				sharedAt = Retained.Changes;
				LoadShared();
			}
			// Only when it is on screen: this runs on every page and profile change, and filling the table is slow.
			if (tab == 3 && pill == 3)
			{
				FillCalibration();
			}
			// The profile's own values, not HID reads: this runs on the UI thread on every profile change (also
			// while a game is in front), and every device transfer belongs to the Service's device worker.
			MouseProfile mpNow = app.Store.Mouse.FirstOrDefault((MouseProfile x) => x.Name == app.ActiveMouse);
			string dpiNow = (mpNow != null) ? mpNow.Dpi.ToString() : "?";
			string hz = (mpNow != null) ? mpNow.PollingRate.ToString() : "?";
			if (tab == 0)
			{
				homeFacts[0].Text = app.ActiveMouse;
				homeFacts[1].Text = dpiNow;
				homeFacts[2].Text = hz + " Hz";
				homeFacts[3].Text = (mpNow?.Buttons.Count ?? 0).ToString();
			}
			if (tab == 5)
			{
				ShowSettingsState();
				if (!ahead && shownLog == null && IsHandleCreated)
				{
					// The first time Windows has to wrap all of it: after the page is on screen.
					BeginInvoke(() =>
					{
						Update();
						LoadLog();
					});
				}
				else
				{
					LoadLog();
				}
			}
			if (tab == 2)
			{
				FillGames();
			}
			if (tab != 1)
			{
				return;
			}
			macroPage?.Reload();
		}
		finally
		{
			loading = false;
		}
	}

	// What every page shares: the profile picker, the mouse's buttons and settings, the status lines.
	private void LoadShared()
	{
		{
			if (lastMouse != app.ActiveMouse)
			{
				// The open button editor belongs to the profile that was shown: SAVE would change the new one.
				((Control)assign).Hide();
				StopFinding();
				findNote.Text = "";
			}
			lastMouse = app.ActiveMouse;
			List<object> names = app.Store.Mouse.Select((MouseProfile p) => p.Name).Cast<object>().ToList();
			cbProfile.Items.Clear();
			cbProfile.Items.AddRange(names);
			cbProfile.SelectedItem = app.ActiveMouse;
			MouseProfile mp = MP;
			topView.Profile = mp;
			sideView.Profile = mp;
			topView.BaseLabel = (sideView.BaseLabel = BaseLabel);
			topView.ProtectedGame = sideView.ProtectedGame = app.ProfileProtected(app.ActiveMouse);
			topView.ShowChanges();
			sideView.ShowChanges();
			((Control)lblCalibWarn).Text = LiveLine();
			ShowStatus();
			ShowAutoOff();
			if (mp != null)
			{
				dpi.Value = mp.Dpi;
				ShowDpi(mp.Dpi);
				ChoiceButton[] array = polls;
				foreach (ChoiceButton obj in array)
				{
					obj.Selected = (int)((Control)obj).Tag == mp.PollingRate;
				}
				ShowNagaLighting(mp);
			}
		}
	}

	private string GamesState()
	{
		return ProfileOps.GamesState(app.Games);
	}

	// focus: the game whose row gets the focus, which also scrolls it into view.
	private void FillGames(GameRule focus = null)
	{
		gamesList.SuspendLayout();
		string state = GamesState();
		// Rows that already show this stay: building them is slow, and loses the place in the list. RELOAD CONFIG makes
		// new rules with the same contents, and rows of the old ones would edit nothing.
		if (state != gamesShown || !GameRows().Select((Control r) => r.Tag).SequenceEqual(app.Games))
		{
			foreach (Control c in GameRows().ToList())
			{
				gamesList.Controls.Remove(c);
				c.Dispose();
			}
			foreach (GameRule g in app.Games)
			{
				GameRowPanel row = GameRow(g);
				Retained.Attach(row);
				gamesList.Controls.Add(row);
			}
			gamesShown = state;
		}
		FilterGames();
		gamesList.ResumeLayout();
		FillNearRows();
		GameRowPanel focusRow = (focus == null) ? null : GameRows().FirstOrDefault((GameRowPanel r) => r.Tag == focus);
		if (focusRow != null)
		{
			focusRow.EnsureFilled();
			focusRow.Controls.OfType<PillButton>().First().Focus();
			// The whole row, not just the button.
			gamesList.ScrollControlIntoView(focusRow);
		}
	}

	// One per game; the list also holds gamesEmpty.
	private IEnumerable<GameRowPanel> GameRows()
	{
		return gamesList.Controls.OfType<GameRowPanel>();
	}

	private bool MatchesSearch(GameRule g)
	{
		string q = txtSearch.Text.Trim();
		return q.Length == 0 || (g.Profile ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || g.Exes.Any((string e) => e.Contains(q, StringComparison.OrdinalIgnoreCase));
	}

	// Shows the rows the search matches.
	private void FilterGames()
	{
		gamesList.SuspendLayout();
		int shown = 0;
		foreach (Control row in GameRows())
		{
			bool match = MatchesSearch((GameRule)row.Tag);
			row.Visible = match;
			shown += match ? 1 : 0;
		}
		// Blank space reads as broken on a fresh install or an empty search: say what to do instead.
		gamesEmpty.Text = (app.Games.Count == 0) ? "No games linked yet - click + ADD GAME to map a profile to a game." : "No games match your search.";
		gamesEmpty.Visible = shown == 0;
		gamesList.ResumeLayout();
		// Rows that moved up can keep pixels of the row that was there.
		gamesList.Invalidate(invalidateChildren: true);
	}

	private void FillCalibration()
	{
		List<object[]> want = new List<object[]>();
		string[] buttonIds = InputEngine.ButtonIds;
		foreach (string id in buttonIds)
		{
			string text2 = ((!id.StartsWith("Side")) ? (id switch
			{
				"TiltL" => "Wheel tilt left", 
				"TiltR" => "Wheel tilt right", 
				"Scroll" => "Scroll click", 
				"M1" => "M1 (upper)", 
				_ => "M2 (lower)", 
			}) : ("Side " + id.Substring(4)));
			want.Add(new object[2]
			{
				text2,
				CalibratedLabel(id) ?? "not calibrated"
			});
		}
		// Usually it already says all this, and making the rows again is slow.
		if (gridCalib.Rows.Count != want.Count)
		{
			gridCalib.Rows.Clear();
			want.ForEach((object[] r) => gridCalib.Rows.Add(r));
		}
		for (int i = 0; i < want.Count; i++)
		{
			if (!Equals(gridCalib.Rows[i].Cells[1].Value, want[i][1]))
			{
				gridCalib.Rows[i].Cells[1].Value = want[i][1];
			}
		}
	}

	// What the log box holds.
	private string shownLog;

	// How long the log file was when the log box was last filled from it.
	private long logLength = -1;

	// The length of the log file. -2: lines are still on their way into it, or it cannot be told.
	private static long LogLength()
	{
		try
		{
			if (Cfg.LogWaiting)
			{
				return -2;
			}
			FileInfo file = new FileInfo(Cfg.LogFile);
			return file.Exists ? file.Length : -3;
		}
		catch
		{
			return -2;
		}
	}

	private void LoadLog()
	{
		// Not while minimised, hidden or with a game in front: a game starting raises several changes at once,
		// and each used to read the log on this thread.
		if (!base.Visible || base.WindowState == FormWindowState.Minimized || app.InGame)
		{
			return;
		}
		// Before reading, with the lines that are on their way given a moment to get there (reading waits for them
		// too): a line that comes in meanwhile then counts as not shown.
		Cfg.FlushLog(20);
		long length = LogLength();
		try
		{
			if (!File.Exists(Cfg.LogFile))
			{
				((Control)txtLog).Text = "(empty)";
				shownLog = null;
				logLength = length;
				return;
			}
			// Only the last lines, not the whole file (it grows to 1 MB): this is the UI thread.
			string text = Cfg.ReadLogTail(200).Replace("\n", Environment.NewLine);
			// Usually nothing or a few lines are new. Now and then from scratch, so the box does not grow for ever.
			string added = (shownLog?.Length < 300000) ? LogTail.Added(shownLog, text) : null;
			logLength = length;
			if (added == "")
			{
				return;
			}
			if (added != null)
			{
				txtLog.AppendText(added);
				shownLog += added;
			}
			else
			{
				((Control)txtLog).Text = text;
				shownLog = text;
				((TextBoxBase)txtLog).SelectionStart = ((TextBoxBase)txtLog).TextLength;
				((TextBoxBase)txtLog).ScrollToCaret();
			}
		}
		catch
		{
		}
	}

	private string PickRunning()
	{
		using Form dlg = new Form
		{
			Text = "Pick the running game",
			ClientSize = new Size(Px(520), Px(440)),
			StartPosition = FormStartPosition.CenterParent,
			FormBorderStyle = FormBorderStyle.FixedDialog,
			MaximizeBox = false,
			MinimizeBox = false,
			ShowInTaskbar = false,
			KeyPreview = true,
			BackColor = Theme.Bg,
			ForeColor = Theme.Text
		};
		Ui.Dialog(dlg);
		ListBox list = new ListBox
		{
			Dock = DockStyle.Fill,
			BackColor = Theme.Card,
			ForeColor = Theme.Text,
			BorderStyle = BorderStyle.None,
			Font = Theme.P(11f)
		};
		DarkScroll.Apply(list);
		Smooth.Native(list);
		Label note = Lbl("Looking for running games...", Theme.Dim, 9.5f);
		note.AutoSize = false;
		note.Dock = DockStyle.Top;
		note.Height = Px(34);
		note.TextAlign = ContentAlignment.MiddleLeft;
		PillButton add = Ui.Fit(new PillButton { Text = "ADD", Primary = true, Enabled = false }, Px(60));
		PillButton cancel = Ui.Fit(new PillButton { Text = "CANCEL" });
		cancel.Click += (object _, EventArgs _) => dlg.DialogResult = DialogResult.Cancel;
		Panel buttons = new Panel { Dock = DockStyle.Bottom, Height = Px(46) };
		buttons.Controls.AddRange(new Control[2] { add, cancel });
		Ui.Line(Px(488) - add.Width - cancel.Width - Px(8), Px(12), Px(8), add, cancel);
		dlg.Controls.AddRange(new Control[3] { list, note, buttons });
		dlg.Padding = new Padding(Px(16), Px(6), Px(16), Px(12));
		void Pick()
		{
			if (list.SelectedItem != null)
			{
				dlg.DialogResult = DialogResult.OK;
			}
		}
		add.Click += (object _, EventArgs _) => Pick();
		list.DoubleClick += (object _, EventArgs _) => Pick();
		list.SelectedIndexChanged += (object _, EventArgs _) => add.Enabled = list.SelectedItem != null;
		dlg.KeyDown += (object _, KeyEventArgs e) =>
		{
			if (e.KeyCode == Keys.Escape)
			{
				dlg.DialogResult = DialogResult.Cancel;
			}
			else if (e.KeyCode == Keys.Enter && list.Focused)
			{
				e.Handled = true;
				Pick();
			}
		};
		dlg.Shown += async (object _, EventArgs _) =>
		{
			List<RunningGame> games = await Task.Run(() => RunningGames.Read(app.LastGameExe));
			if (dlg.IsDisposed)
			{
				return;
			}
			list.Items.AddRange(games.ToArray());
			note.Text = (games.Count > 0) ? "Double-click the game, or pick it and press ADD." : "No game is running. Start it first, then come back here.";
			if (games.Count > 0)
			{
				list.SelectedIndex = 0;
				list.Focus();
			}
		};
		return (dlg.ShowDialog(this) == DialogResult.OK) ? ((RunningGame)list.SelectedItem)?.Exe : null;
	}
}
