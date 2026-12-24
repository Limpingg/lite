using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

// Windows Forms' own controls draw their own text, smoothed as the Windows setting says. Where that is not ClearType
// they ask for it here, like everything the app draws by hand (see Theme.Type): otherwise smooth and jagged text
// would stand side by side.
//
// A label, a link, a radio button and a button draw their text on the Graphics of their paint, so that Graphics only
// has to carry the request before they start.
internal class SmoothLabel : Label
{
	protected override void OnPaint(PaintEventArgs e)
	{
		Theme.Type(e.Graphics);
		base.OnPaint(e);
	}
}

// The title over the pages says one of a few things, each with its own number: the picture of one that was drawn before is
// known again when the title goes back to it (Retained).
internal sealed class TitleLabel : SmoothLabel, ILooks
{
	[System.ThreadStatic]
	private static System.Collections.Generic.List<string> said;

	private string pretend;

	public static long LookOf(string text)
	{
		said ??= new System.Collections.Generic.List<string>();
		int at = said.IndexOf(text ?? "");
		if (at < 0)
		{
			at = said.Count;
			said.Add(text ?? "");
		}
		return at;
	}

	public long Look => LookOf(base.Text);

	// As wide as the window, and never seen in another look for long: the numbers of its other looks are enough.
	public int Pictures => 1;

	public override string Text
	{
		get => pretend ?? base.Text;
		set => base.Text = value;
	}

	public void As(long look, System.Action draw)
	{
		pretend = said[(int)look];
		try
		{
			draw();
		}
		finally
		{
			pretend = null;
		}
	}
}

internal class SmoothLink : LinkLabel
{
	protected override void OnPaint(PaintEventArgs e)
	{
		Theme.Type(e.Graphics);
		base.OnPaint(e);
	}
}

internal class SmoothRadio : RadioButton
{
	protected override void OnPaint(PaintEventArgs e)
	{
		Theme.Type(e.Graphics);
		base.OnPaint(e);
	}
}

// A table draws every cell and heading on the one Graphics of its paint.
internal class SmoothGrid : DataGridView
{
	protected override void OnPaint(PaintEventArgs e)
	{
		Theme.Type(e.Graphics);
		base.OnPaint(e);
	}
}

internal static class Smooth
{
	private const int WM_SETFONT = 0x30;

	private const int EM_SETCUEBANNER = 0x1501;

	private const byte CLEARTYPE_QUALITY = 5;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private sealed class LogFont
	{
		public int lfHeight;

		public int lfWidth;

		public int lfEscapement;

		public int lfOrientation;

		public int lfWeight;

		public byte lfItalic;

		public byte lfUnderline;

		public byte lfStrikeOut;

		public byte lfCharSet;

		public byte lfOutPrecision;

		public byte lfClipPrecision;

		public byte lfQuality;

		public byte lfPitchAndFamily;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string lfFaceName = "";
	}

	[DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CreateFontIndirectW([In] LogFont font);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint handle);

	[DllImport("user32.dll", EntryPoint = "SendMessageW")]
	private static extern nint SendMessage(nint window, int message, nint w, nint l);

	[DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
	private static extern nint SendMessage(nint window, int message, nint w, string l);

	// A text box or a plain list is drawn by Windows itself, with the font Windows Forms hands it, and that font is
	// what carries the smoothing. This hands it the same font again, made to ask for ClearType.
	//
	// The grey hint in an empty text box ("Search games") is the one text Windows Forms draws there itself, with the
	// Windows setting. Windows has such a hint of its own, drawn with the box's font, and takes it over here.
	public static T Native<T>(T box) where T : Control
	{
		nint font = 0;
		string hint = null;
		void Set(object _, EventArgs __)
		{
			if (!box.IsHandleCreated || !Theme.AsksForClearType)
			{
				return;
			}
			LogFont lf = new LogFont();
			box.Font.ToLogFont(lf);
			lf.lfQuality = CLEARTYPE_QUALITY;
			nint made = CreateFontIndirectW(lf);
			if (made == 0)
			{
				return;
			}
			SendMessage(box.Handle, WM_SETFONT, made, 1);
			if (box is TextBox { Multiline: false } text)
			{
				// Windows Forms gives its own hint up only once Windows has taken it.
				string words = (text.PlaceholderText.Length > 0) ? text.PlaceholderText : hint;
				if (words != null && SendMessage(box.Handle, EM_SETCUEBANNER, 0, words) != 0)
				{
					hint = words;
					text.PlaceholderText = "";
				}
			}
			// The one before belonged to a window that no longer exists, or has just been replaced.
			if (font != 0)
			{
				DeleteObject(font);
			}
			font = made;
		}
		// Both come after Windows Forms has handed over its own font.
		box.HandleCreated += Set;
		box.FontChanged += Set;
		box.Disposed += (object _, EventArgs _) =>
		{
			if (font != 0)
			{
				DeleteObject(font);
				font = 0;
			}
		};
		Set(null, EventArgs.Empty);
		return box;
	}
}
