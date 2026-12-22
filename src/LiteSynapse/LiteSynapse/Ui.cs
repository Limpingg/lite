using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

internal static class Ui
{
	public static string PrettyKey(string s)
	{
		if (s == "DISABLED")
		{
			return "Disabled";
		}
		if (KeyTarget.IsMacro(s))
		{
			return "Macro: " + KeyTarget.MacroName(s);
		}
		if (!s.StartsWith("KEY_"))
		{
			return s;
		}
		return string.Join(" ", from w in s.Substring(4).Split('_')
			select (w.Length <= 1) ? w : (char.ToUpper(w[0]) + w.Substring(1).ToLower())).Replace("Hypen", "-").Replace("Equal", "=")
			.Replace("Spacebar", "Space")
			.Replace("Open Square Bracket", "[")
			.Replace("Close Square Bracket", "]")
			.Replace("Left Shift", "Shift")
			.Replace("Left Ctrl", "Ctrl")
			.Replace("Left Alt", "Alt");
	}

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

	public static ContextMenuStrip Menu()
	{
		return new ContextMenuStrip
		{
			Renderer = (ToolStripRenderer)(object)new DarkRenderer(),
			BackColor = Color.Black,
			ForeColor = Color.White,
			Font = Theme.P(10f, (FontStyle)0),
			ShowImageMargin = false
		};
	}

	public static string Prompt(IWin32Window owner, string title, string label, string initial)
	{
		string result = null;
		Form dlg = new Form
		{
			Text = title,
			Width = 380,
			Height = 190,
			StartPosition = (FormStartPosition)4,
			BackColor = Theme.Bg,
			ForeColor = Theme.Text,
			FormBorderStyle = (FormBorderStyle)3,
			MaximizeBox = false,
			MinimizeBox = false,
			Font = Theme.F(10f, (FontStyle)0)
		};
		Dialog(dlg);
		try
		{
			Label l = new Label
			{
				Text = label,
				AutoSize = true,
				Location = new Point(20, 18),
				ForeColor = Theme.Text
			};
			TextBox tb = new TextBox
			{
				Text = initial,
				Location = new Point(20, 46),
				Width = 330,
				BackColor = Color.FromArgb(18, 18, 18),
				ForeColor = Theme.Text,
				BorderStyle = (BorderStyle)1,
				Font = Theme.F(11f, (FontStyle)0)
			};
			PillButton pillButton = new PillButton();
			((Control)pillButton).Text = "OK";
			((Control)pillButton).Width = 90;
			((Control)pillButton).Location = new Point(160, 94);
			pillButton.Primary = true;
			PillButton ok = pillButton;
			PillButton pillButton2 = new PillButton();
			((Control)pillButton2).Text = "CANCEL";
			((Control)pillButton2).Width = 100;
			((Control)pillButton2).Location = new Point(255, 94);
			PillButton cancel = pillButton2;
			((Control)ok).Click += (object? _, EventArgs _) =>
			{
				result = ((Control)tb).Text.Trim();
				dlg.Close();
			};
			((Control)cancel).Click += (object? _, EventArgs _) =>
			{
				dlg.Close();
			};
			dlg.AcceptButton = null;
			((Control)tb).KeyDown += (object? _, KeyEventArgs k) =>
			{
				if ((int)k.KeyCode == 13)
				{
					result = ((Control)tb).Text.Trim();
					dlg.Close();
					k.SuppressKeyPress = true;
				}
			};
			((Control)dlg).Controls.AddRange(new Control[4]
			{
				(Control)l,
				(Control)tb,
				ok,
				cancel
			});
			dlg.Shown += (object? _, EventArgs _) =>
			{
				((Control)tb).Focus();
				((TextBoxBase)tb).SelectAll();
			};
			dlg.ShowDialog(owner);
			return string.IsNullOrEmpty(result) ? null : result;
		}
		finally
		{
			if (dlg != null)
			{
				((IDisposable)dlg).Dispose();
			}
		}
	}
}
