using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal sealed class TrayFlyout : Form
{
	private static int W => Theme.Px(360);

	private static int H => Theme.Px(428);

	private readonly Service svc;

	private readonly DarkCombo cbMouse;

	private readonly DarkCombo cbKb;

	private readonly Toggle auto;

	private readonly IconBtn gear;

	private string status;

	private int devices;

	private bool loading;

	private bool popupOpen;

	private readonly long shownAt;

	private Bitmap logo;

	internal DarkCombo MouseCombo => cbMouse;

	internal DarkCombo KeyboardCombo => cbKb;

	protected override CreateParams CreateParams
	{
		get
		{
			CreateParams createParams = base.CreateParams;
			createParams.ClassStyle |= 0x20000;
			createParams.ExStyle |= 0x80;
			return createParams;
		}
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		Ui.RoundCorners(this);
	}

	internal void TestDeactivate()
	{
		base.OnDeactivate(EventArgs.Empty);
	}

	public TrayFlyout(Service svc, Point cursor)
	{
		//IL_0398: Unknown result type (might be due to invalid IL or missing references)
		//IL_03a2: Expected Obj, but got Unknown
		DarkCombo darkCombo = new DarkCombo();
		((Control)darkCombo).Location = new Point(Theme.Px(78), Theme.Px(116));
		((Control)darkCombo).Width = Theme.Px(252);
		((Control)darkCombo).BackColor = Theme.Top;
		darkCombo.Inline = true;
		cbMouse = darkCombo;
		DarkCombo darkCombo2 = new DarkCombo();
		((Control)darkCombo2).Location = new Point(Theme.Px(78), Theme.Px(192));
		((Control)darkCombo2).Width = Theme.Px(252);
		((Control)darkCombo2).BackColor = Theme.Top;
		darkCombo2.Inline = true;
		cbKb = darkCombo2;
		Toggle toggle = new Toggle();
		((Control)toggle).Location = new Point(Theme.Px(300), Theme.Px(306));
		((Control)toggle).BackColor = Color.FromArgb(30, 30, 30);
		auto = toggle;
		IconBtn iconBtn = new IconBtn
		{
			Glyph = "⚙",
			Tip = "Settings"
		};
		((Control)iconBtn).Location = new Point(Theme.Px(304), Theme.Px(20));
		((Control)iconBtn).BackColor = Theme.Top;
		gear = iconBtn;
		status = "";
		shownAt = Environment.TickCount64;
		TrayFlyout trayFlyout = this;
		this.svc = svc;
		base.FormBorderStyle = (FormBorderStyle)0;
		base.ShowInTaskbar = false;
		base.TopMost = true;
		base.StartPosition = (FormStartPosition)0;
		base.BackColor = Theme.Top;
		base.ClientSize = new Size(W, H);
		base.DoubleBuffered = true;
		base.Font = Theme.F(10f, (FontStyle)0);
		Rectangle area = Screen.FromPoint(cursor).WorkingArea;
		int x = Math.Clamp(cursor.X - W / 2, area.Left + Theme.Px(8), area.Right - W - Theme.Px(8));
		int y = ((cursor.Y > area.Top + area.Height / 2) ? (area.Bottom - H - Theme.Px(8)) : (area.Top + Theme.Px(8)));
		base.Location = new Point(x, y);
		logo = AppIcon.Make(Theme.Px(40));
		base.Controls.AddRange(new Control[4] { cbMouse, cbKb, auto, gear });
		cbMouse.SelectedIndexChanged += () =>
		{
			if (!trayFlyout.loading && trayFlyout.cbMouse.SelectedItem is string text)
			{
				Cfg.Log("flyout: mouse profile picked: " + text);
				svc.SelectMouse(text);
			}
		};
		cbKb.SelectedIndexChanged += () =>
		{
			if (!trayFlyout.loading && trayFlyout.cbKb.SelectedItem is string text)
			{
				Cfg.Log("flyout: keyboard profile picked: " + text);
				svc.SelectKeyboard(text);
			}
		};
		DarkCombo[] array = new DarkCombo[2] { cbMouse, cbKb };
		foreach (DarkCombo obj in array)
		{
			obj.PopupOpened += () =>
			{
				trayFlyout.popupOpen = true;
			};
			obj.PopupClosed += () =>
			{
				trayFlyout.popupOpen = false;
				if (((Control)trayFlyout).IsHandleCreated && !((Control)trayFlyout).IsDisposed)
				{
					((Control)trayFlyout).BeginInvoke((Action)trayFlyout.Reload);
				}
			};
		}
		auto.CheckedChanged += () =>
		{
			if (!trayFlyout.loading)
			{
				svc.SetAutoSaved(trayFlyout.auto.Checked);
			}
		};
		((Control)gear).Click += (object? _, EventArgs _) =>
		{
			UiHost.ShowWindow(svc, 5);
			((Form)trayFlyout).Close();
		};
		base.Deactivate += (object? _, EventArgs _) =>
		{
			if (Environment.TickCount64 - trayFlyout.shownAt > 200 && ((Control)trayFlyout).IsHandleCreated && !((Control)trayFlyout).IsDisposed)
			{
				((Control)trayFlyout).BeginInvoke((Action)((Form)trayFlyout).Close);
			}
		};
		Action changed = () =>
		{
			if (((Control)trayFlyout).IsHandleCreated && !((Control)trayFlyout).IsDisposed)
			{
				((Control)trayFlyout).BeginInvoke((Action)trayFlyout.Reload);
			}
		};
		svc.Changed += changed;
		base.FormClosed += (object? _, FormClosedEventArgs _) =>
		{
			svc.Changed -= changed;
			((Image)trayFlyout.logo).Dispose();
		};
		Reload();
	}

	protected override void OnShown(EventArgs e)
	{
		base.OnShown(e);
		base.Activate();
	}

	protected override bool ProcessDialogKey(Keys keyData)
	{
		if (keyData == Keys.Escape)
		{
			Close();
			return true;
		}
		return base.ProcessDialogKey(keyData);
	}

	private void Reload()
	{
		if (popupOpen)
		{
			return;
		}
		loading = true;
		try
		{
			cbMouse.Items.Clear();
			cbMouse.Items.AddRange(svc.Store.Mouse.Select((MouseProfile p) => p.Name).Cast<object>().ToList());
			cbMouse.SelectedItem = svc.ActiveMouse;
			cbKb.Items.Clear();
			cbKb.Items.Add("(none)");
			cbKb.Items.AddRange(svc.Store.Keyboard.Select((KbProfile p) => p.Name).Cast<object>().ToList());
			cbKb.SelectedItem = ((svc.ActiveKeyboard.Length == 0) ? "(none)" : svc.ActiveKeyboard);
			auto.Checked = svc.Auto;
			devices = ((svc.Mouse != null) ? 1 : 0) + ((svc.Kb != null) ? 1 : 0);
			ref string reference = ref status;
			string text;
			if (svc.Mouse == null)
			{
				text = "Naga not found";
			}
			else if (svc.LiveFailed)
			{
				text = "\u26A0  Write failed: Settings > RESYNC MOUSE";
			}
			else if (svc.LiveStatus.Length > 0)
			{
				text = svc.LiveStatus;
			}
			else if (!svc.Auto)
			{
				// A manual pick stays active whether or not a game is in front.
				text = "Profile active (picked by you)";
			}
			else if (svc.InGame)
			{
				text = "Game profile active";
			}
			else
			{
				text = "Starting profile - no game running";
			}
			reference = text;
		}
		finally
		{
			loading = false;
		}
		base.Invalidate();
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		if (e.Y >= Theme.Px(372))
		{
			UiHost.ShowWindow(svc);
			base.Close();
		}
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		//IL_00db: Unknown result type (might be due to invalid IL or missing references)
		//IL_00e1: Expected Obj, but got Unknown
		//IL_0141: Unknown result type (might be due to invalid IL or missing references)
		//IL_0148: Expected Obj, but got Unknown
		//IL_0242: Unknown result type (might be due to invalid IL or missing references)
		//IL_0249: Expected Obj, but got Unknown
		//IL_029f: Unknown result type (might be due to invalid IL or missing references)
		//IL_02a6: Expected Obj, but got Unknown
		//IL_02ec: Unknown result type (might be due to invalid IL or missing references)
		//IL_02f3: Expected Obj, but got Unknown
		//IL_0403: Unknown result type (might be due to invalid IL or missing references)
		//IL_040a: Expected Obj, but got Unknown
		//IL_0438: Unknown result type (might be due to invalid IL or missing references)
		//IL_043f: Expected Obj, but got Unknown
		//IL_0519: Unknown result type (might be due to invalid IL or missing references)
		//IL_0520: Expected Obj, but got Unknown
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Theme.Top);
		g.DrawImage((Image)(object)logo, Theme.Px(20), Theme.Px(16), Theme.Px(40), Theme.Px(40));
		Font f = Theme.P(14f, (FontStyle)1);
		try
		{
			Tx.Left(g, "LiteSynapse", f, Color.White, new RectangleF(Theme.Px(72f), Theme.Px(16f), Theme.Px(220f), Theme.Px(24f)));
		}
		finally
		{
		}
		Font f2 = Theme.P(8.5f, (FontStyle)0);
		try
		{
			Graphics g2 = g;
			string s;
			if (devices == 2)
			{
				s = "Naga and BlackWidow connected";
			}
			else
			{
				s = ((devices == 1) ? "1 device connected" : "No devices found");
			}
			Tx.Left(g2, s, f2, Theme.Dim, new RectangleF(Theme.Px(72f), Theme.Px(40f), Theme.Px(240f), Theme.Px(18f)));
		}
		finally
		{
		}
		Pen p = new Pen(Color.FromArgb(40, 40, 40));
		try
		{
			g.DrawLine(p, 0, Theme.Px(72), W, Theme.Px(72));
		}
		finally
		{
			((IDisposable)p)?.Dispose();
		}
		Font f3 = Theme.P(8f, (FontStyle)1);
		try
		{
			Tx.Center(g, "PROFILES", f3, Theme.Dim, new RectangleF(0f, Theme.Px(80f), W, Theme.Px(22f)));
			Pen p2 = new Pen(Color.FromArgb(50, 50, 50));
			try
			{
				g.DrawLine(p2, Theme.Px(20), Theme.Px(91), Theme.Px(128), Theme.Px(91));
				g.DrawLine(p2, Theme.Px(232), Theme.Px(91), Theme.Px(340), Theme.Px(91));
			}
			finally
			{
				((IDisposable)p2)?.Dispose();
			}
		}
		finally
		{
		}
		DrawMouseIcon(g, Theme.Px(26f), Theme.Px(112f));
		Font f4 = Theme.P(7.5f, (FontStyle)0);
		try
		{
			Tx.Left(g, "RAZER NAGA LEFT-HANDED EDITION", f4, Theme.Dim, new RectangleF(Theme.Px(78f), Theme.Px(150f), Theme.Px(260f), Theme.Px(16f)));
		}
		finally
		{
		}
		DrawKeyboardIcon(g, Theme.Px(24f), Theme.Px(194f));
		Font f5 = Theme.P(7.5f, (FontStyle)0);
		try
		{
			Tx.Left(g, "RAZER BLACKWIDOW LITE", f5, Theme.Dim, new RectangleF(Theme.Px(78f), Theme.Px(226f), Theme.Px(260f), Theme.Px(16f)));
		}
		finally
		{
		}
		Pen p3 = new Pen(Color.FromArgb(40, 40, 40));
		try
		{
			g.DrawLine(p3, 0, Theme.Px(258), W, Theme.Px(258));
		}
		finally
		{
			((IDisposable)p3)?.Dispose();
		}
		GraphicsPath gp = Theme.Round(new RectangleF(Theme.Px(16f), Theme.Px(270f), Theme.Px(328f), Theme.Px(90f)), Theme.Px(6f));
		try
		{
			SolidBrush b = new SolidBrush(Color.FromArgb(30, 30, 30));
			try
			{
				g.FillPath((Brush)(object)b, gp);
			}
			finally
			{
				((IDisposable)b)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)gp)?.Dispose();
		}
		SolidBrush b2 = new SolidBrush((svc.Mouse == null) ? Color.FromArgb(230, 120, 80) : Theme.Green);
		try
		{
			g.FillEllipse((Brush)(object)b2, Theme.Px(32), Theme.Px(288), Theme.Px(9), Theme.Px(9));
		}
		finally
		{
			((IDisposable)b2)?.Dispose();
		}
		Font f6 = Theme.P(9.5f, (FontStyle)0);
		try
		{
			Tx.Left(g, status, f6, Theme.Text, new RectangleF(Theme.Px(50f), Theme.Px(281f), Theme.Px(280f), Theme.Px(26f)));
		}
		finally
		{
		}
		Font f7 = Theme.P(9.5f, (FontStyle)0);
		try
		{
			Tx.Left(g, "Switch profiles by game automatically", f7, Theme.Text, new RectangleF(Theme.Px(32f), Theme.Px(304f), Theme.Px(250f), Theme.Px(28f)));
		}
		finally
		{
		}
		Font f8 = Theme.P(8f, (FontStyle)0);
		try
		{
			Tx.Left(g, svc.Auto ? "Follows the program in front" : "Manual: the profile you picked stays", f8, Theme.Dim, new RectangleF(Theme.Px(32f), Theme.Px(330f), Theme.Px(296f), Theme.Px(18f)));
		}
		finally
		{
		}
		SolidBrush b3 = new SolidBrush(Color.FromArgb(8, 8, 8));
		try
		{
			g.FillRectangle((Brush)(object)b3, 0, Theme.Px(372), W, H - Theme.Px(372));
		}
		finally
		{
			((IDisposable)b3)?.Dispose();
		}
		Pen p4 = new Pen(Color.FromArgb(40, 40, 40));
		try
		{
			g.DrawLine(p4, 0, Theme.Px(372), W, Theme.Px(372));
		}
		finally
		{
			((IDisposable)p4)?.Dispose();
		}
		g.DrawImage((Image)(object)logo, Theme.Px(102), Theme.Px(382), Theme.Px(36), Theme.Px(36));
		Font f9 = Theme.P(10.5f, (FontStyle)1);
		try
		{
			Tx.Left(g, "LITESYNAPSE", f9, Color.White, new RectangleF(Theme.Px(146f), Theme.Px(382f), Theme.Px(140f), Theme.Px(36f)));
		}
		finally
		{
		}
		Font f10 = Theme.P(8f, (FontStyle)0);
		try
		{
			Tx.Right(g, "v" + AppInfo.Version, f10, Color.FromArgb(110, 110, 110), new RectangleF(Theme.Px(272f), Theme.Px(406f), Theme.Px(80f), Theme.Px(16f)));
		}
		finally
		{
		}
		Pen p5 = new Pen(Color.FromArgb(70, 70, 70));
		try
		{
			g.DrawRectangle(p5, 0, 0, W - 1, H - 1);
		}
		finally
		{
			((IDisposable)p5)?.Dispose();
		}
	}

	private static void DrawMouseIcon(Graphics g, float x, float y)
	{
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_001f: Expected Obj, but got Unknown
		Pen p = new Pen(Color.FromArgb(215, 215, 215), Theme.Px(1.6f));
		try
		{
			GraphicsPath path = Theme.Round(new RectangleF(x + Theme.Px(6f), y, Theme.Px(18f), Theme.Px(30f)), Theme.Px(9f));
			try
			{
				g.DrawPath(p, path);
			}
			finally
			{
				((IDisposable)path)?.Dispose();
			}
			g.DrawLine(p, x + Theme.Px(15f), y, x + Theme.Px(15f), y + Theme.Px(11f));
			g.DrawLine(p, x + Theme.Px(6f), y + Theme.Px(11f), x + Theme.Px(24f), y + Theme.Px(11f));
		}
		finally
		{
			((IDisposable)p)?.Dispose();
		}
	}

	private static void DrawKeyboardIcon(Graphics g, float x, float y)
	{
		//IL_0019: Unknown result type (might be due to invalid IL or missing references)
		//IL_001f: Expected Obj, but got Unknown
		//IL_0033: Unknown result type (might be due to invalid IL or missing references)
		//IL_0039: Expected Obj, but got Unknown
		Pen p = new Pen(Color.FromArgb(215, 215, 215), Theme.Px(1.6f));
		try
		{
			SolidBrush b = new SolidBrush(Color.FromArgb(215, 215, 215));
			try
			{
				GraphicsPath path = Theme.Round(new RectangleF(x, y, Theme.Px(34f), Theme.Px(17f)), Theme.Px(3f));
				try
				{
					g.DrawPath(p, path);
				}
				finally
				{
					((IDisposable)path)?.Dispose();
				}
				for (int r = 0; r < 2; r++)
				{
					for (int c = 0; c < 6; c++)
					{
						g.FillRectangle((Brush)(object)b, x + Theme.Px(4f + (float)(c * 5)), y + Theme.Px(4f + (float)(r * 5)), Theme.Px(3f), Theme.Px(3f));
					}
				}
			}
			finally
			{
				((IDisposable)b)?.Dispose();
			}
		}
		finally
		{
			((IDisposable)p)?.Dispose();
		}
	}
}
