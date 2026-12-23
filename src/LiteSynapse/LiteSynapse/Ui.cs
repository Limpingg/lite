using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

internal static class Ui
{
	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);

	private const int DwmUseImmersiveDarkMode = 20;

	private const int DwmWindowCornerPreference = 33;

	private const int DwmBorderColor = 34;

	private const int DwmCaptionColor = 35;

	private const int DwmTextColor = 36;

	private const int DwmCornerRound = 2;

	// Window chrome that matches the page: dark title bar, Windows 11 rounded corners, and a caption and
	// border in the app's own colours instead of the system accent. All of it is drawn by DWM, which composes
	// the frame anyway, so none of it costs this process anything per frame. Windows 10 ignores the
	// attributes it does not know (the call just fails) and keeps the dark title bar.
	public static void DarkTitleBar(Form f)
	{
		nint h = ((Control)f).Handle;
		int v = 1;
		DwmSetWindowAttribute(h, DwmUseImmersiveDarkMode, ref v, 4);
		v = DwmCornerRound;
		DwmSetWindowAttribute(h, DwmWindowCornerPreference, ref v, 4);
		v = ColorRef(Theme.Top);
		DwmSetWindowAttribute(h, DwmCaptionColor, ref v, 4);
		v = ColorRef(Theme.Edge);
		DwmSetWindowAttribute(h, DwmBorderColor, ref v, 4);
		v = ColorRef(Theme.Text);
		DwmSetWindowAttribute(h, DwmTextColor, ref v, 4);
	}

	// Rounded corners and the system drop shadow for a borderless popup (the tray flyout), on Windows 11.
	public static void RoundCorners(Form f)
	{
		int v = DwmCornerRound;
		DwmSetWindowAttribute(((Control)f).Handle, DwmWindowCornerPreference, ref v, 4);
	}

	// The same chrome for a dialog, applied as soon as it has a window.
	public static void Dialog(Form f)
	{
		((Control)f).HandleCreated += (object? _, EventArgs _) =>
		{
			DarkTitleBar(f);
		};
	}

	private static int ColorRef(Color c)
	{
		return c.R | (c.G << 8) | (c.B << 16);
	}

	// Runs save and tells the user when the file cannot be written. False when it was not.
	public static bool TrySave(IWin32Window owner, string what, Action save)
	{
		try
		{
			save();
			return true;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			Cfg.Log(what + " not saved: " + ex.Message);
			MessageBox.Show(owner, "Your change is in use, but could not be saved to disk: " + ex.Message, "LiteSynapse");
			return false;
		}
	}

	// As wide as its caption needs. padding is in real pixels.
	public static T Fit<T>(T button, int? padding = null) where T : Control
	{
		button.Width = (int)Math.Ceiling(Tx.Measure(button.Text, button.Font).Width) + (padding ?? Theme.Px(40));
		return button;
	}

	// Places controls one after another from x and returns where the next one would go.
	public static int Line(int x, int y, int gap, params Control[] controls)
	{
		foreach (Control c in controls)
		{
			c.Location = new Point(x, y);
			x = c.Right + gap;
		}
		return x;
	}

	public static ContextMenuStrip Menu()
	{
		ContextMenuStrip menu = new ContextMenuStrip
		{
			Renderer = (ToolStripRenderer)(object)new DarkRenderer(),
			BackColor = Color.Black,
			ForeColor = Color.White,
			Font = Theme.P(10f, (FontStyle)0),
			ShowImageMargin = false
		};
#if UISTRESS
		UiStress.Watch(menu);
#endif
		return menu;
	}

	// steps: the text is a number, with buttons that change it, so it can be set with the mouse alone.
	public static string Prompt(IWin32Window owner, string title, string label, string initial, bool allowEmpty = false, bool steps = false)
	{
		using Form dlg = new Form
		{
			Text = title,
			ClientSize = Theme.Px(new Size(370, steps ? 194 : 150)),
			StartPosition = FormStartPosition.CenterParent,
			BackColor = Theme.Bg,
			ForeColor = Theme.Text,
			FormBorderStyle = FormBorderStyle.FixedDialog,
			MaximizeBox = false,
			MinimizeBox = false,
			ShowInTaskbar = false,
			KeyPreview = true
		};
		Dialog(dlg);
		Label caption = new SmoothLabel { Text = label, AutoSize = true, Location = new Point(Theme.Px(20), Theme.Px(18)), ForeColor = Theme.Text, Font = Theme.F(10f) };
		TextBox box = new TextBox
		{
			Text = initial,
			Location = new Point(Theme.Px(20), Theme.Px(46)),
			Width = Theme.Px(330),
			BackColor = Color.FromArgb(18, 18, 18),
			ForeColor = Theme.Text,
			BorderStyle = BorderStyle.FixedSingle,
			Font = Theme.F(11f)
		};
		Smooth.Native(box);
		PillButton ok = Fit(new PillButton { Text = "OK", Primary = true }, Theme.Px(60));
		PillButton cancel = Fit(new PillButton { Text = "CANCEL" });
		ok.Click += (object _, EventArgs _) => dlg.DialogResult = DialogResult.OK;
		cancel.Click += (object _, EventArgs _) => dlg.DialogResult = DialogResult.Cancel;
		dlg.KeyDown += (object _, KeyEventArgs e) =>
		{
			if (e.KeyCode == Keys.Escape)
			{
				e.SuppressKeyPress = true;
				dlg.DialogResult = DialogResult.Cancel;
			}
			else if (e.KeyCode == Keys.Enter && box.Focused)
			{
				e.SuppressKeyPress = true;
				dlg.DialogResult = DialogResult.OK;
			}
		};
		dlg.Controls.AddRange(new Control[4] { caption, box, ok, cancel });
		Line(Theme.Px(350) - ok.Width - cancel.Width - Theme.Px(8), Theme.Px(steps ? 142 : 98), Theme.Px(8), ok, cancel);
		if (steps)
		{
			PillButton[] by = new int[4] { -100, -10, 10, 100 }.Select((int d) =>
			{
				PillButton b = new PillButton { Text = (d < 0 ? "\u2212" : "+") + Math.Abs(d), Width = Theme.Px(76) };
				b.Click += (object _, EventArgs _) =>
				{
					int.TryParse(box.Text.Trim(), out int now);
					box.Text = Math.Clamp((long)now + d, 0, int.MaxValue).ToString();
					// Enter and typed digits go on working.
					box.Focus();
					box.SelectAll();
				};
				return b;
			}).ToArray();
			dlg.Controls.AddRange(by);
			Line(Theme.Px(20), Theme.Px(88), Theme.Px(8), by);
			// Tab order as they are on screen.
			ok.TabIndex = by[3].TabIndex + 1;
			cancel.TabIndex = ok.TabIndex + 1;
		}
		dlg.Shown += (object _, EventArgs _) =>
		{
			box.Focus();
			box.SelectAll();
		};
		if (dlg.ShowDialog(owner) != DialogResult.OK)
		{
			return null;
		}
		string text = box.Text.Trim();
		return (text.Length == 0 && !allowEmpty) ? null : text;
	}
}
