using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiteSynapse;

// The app's logo: the round "RzR optimizer" badge, as PNG frames embedded from src/LiteSynapse/icon (built by
// tools/icon/make-icon.py; app.ico holds the same frames for the exe, the tray and the installer). Small sizes are
// a simplified drawing of the logo, 128 and 256 the original artwork.
//
// Every frame is drawn for its own size, so the rule is to show a frame as it is. A small picture that Windows or
// GDI+ resizes comes out soft or rough, even from 40 to 36 pixels.
internal static class AppIcon
{
	// The frames of app.ico.
	public static readonly int[] Sizes = new int[9] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

	// Every frame there is: those and the ones only the tray panel uses. Its logo is 40 and 36 px at 100 %, which is
	// 50 and 45 at 125 %, and 60 and 54 at 150 %.
	private static readonly int[] Frames = new int[14] { 16, 20, 24, 32, 36, 40, 45, 48, 50, 54, 60, 64, 128, 256 };

	// The frame to make the logo at s x s pixels from: the one of exactly that size, or else one at least half as large
	// again, so that it is properly scaled down and never nudged by a few pixels or scaled up.
	internal static int Frame(int s)
	{
		return Pixels.Frame(Frames, s);
	}

	private static Stream Open(int size)
	{
		return typeof(AppIcon).Assembly.GetManifestResourceStream($"LiteSynapse.icon-{size}.png");
	}

	// The logo at s x s pixels.
	public static Bitmap Make(int s)
	{
		using Stream stream = Open(Frame(s));
		if (stream == null)
		{
			return Draw(s);
		}
		using Bitmap frame = new Bitmap(stream);
		Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
		if (frame.Width == s && frame.Height == s)
		{
			Copy(frame, bmp);
			return bmp;
		}
		using Graphics g = Graphics.FromImage(bmp);
		g.Clear(Color.Transparent);
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		g.PixelOffsetMode = PixelOffsetMode.HighQuality;
		g.CompositingQuality = CompositingQuality.HighQuality;
		g.DrawImage(frame, 0, 0, s, s);
		return bmp;
	}

	// Pixel for pixel: drawing one picture into the other would run every pixel through GDI+'s scaling filter.
	private static void Copy(Bitmap from, Bitmap to)
	{
		Rectangle all = new Rectangle(0, 0, to.Width, to.Height);
		BitmapData a = from.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
		try
		{
			BitmapData b = to.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
			try
			{
				byte[] row = new byte[all.Width * 4];
				for (int y = 0; y < all.Height; y++)
				{
					Marshal.Copy(a.Scan0 + y * a.Stride, row, 0, row.Length);
					Marshal.Copy(row, 0, b.Scan0 + y * b.Stride, row.Length);
				}
			}
			finally
			{
				to.UnlockBits(b);
			}
		}
		finally
		{
			from.UnlockBits(a);
		}
	}

	private static Icon cached;

	[DllImport("user32.dll")]
	private static extern bool DestroyIcon(nint h);

	// One icon for the process, holding every frame of app.ico. Windows Forms takes the two pictures a window needs
	// out of it by size: the title bar's (16 px at 100 %, 20 at 125 %, 24 at 150 %) and the large one (32, 40, 48).
	// It used to be a single 32 px picture, which has no smaller frame to take, so Windows squeezed that one into the
	// title bar's 16 pixels. Forms never dispose Form.Icon, so sharing it is safe.
	public static Icon Icon()
	{
		if (cached != null)
		{
			return cached;
		}
		try
		{
			using MemoryStream all = new MemoryStream(Ico());
			cached = new Icon(all);
		}
		catch (Exception e) when (e is ArgumentException || e is Win32Exception)
		{
			cached = OnePicture();
		}
		return cached;
	}

	// The old way, should Windows ever refuse the frames. Icon.FromHandle does not own the handle, so this makes an
	// owning copy and frees the original.
	private static Icon OnePicture()
	{
		using Bitmap b = Make(Theme.Px(32));
		nint h = b.GetHicon();
		try
		{
			using Icon temp = System.Drawing.Icon.FromHandle(h);
			return (Icon)temp.Clone();
		}
		finally
		{
			DestroyIcon(h);
		}
	}

	// ---- A window's icon -----------------------------------------------------------------------------------

	private const uint WM_SETICON = 0x80;

	private const nint ICON_SMALL = 0;

	private const nint ICON_BIG = 1;

	private const uint IMAGE_ICON = 1;

	private const uint LR_SHARED = 0x8000;

	private const int SM_CXICON = 11;

	private const int SM_CYICON = 12;

	private const int SM_CXSMICON = 49;

	private const int SM_CYSMICON = 50;

	// The number the build gives the program's icon inside LiteSynapse.exe.
	private const nint InExe = 32512;

	[DllImport("user32.dll", EntryPoint = "LoadImageW")]
	private static extern nint LoadImage(nint module, nint name, uint type, int width, int height, uint how);

	[DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandle(nint name);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int index);

	[DllImport("user32.dll", EntryPoint = "SendMessageW")]
	private static extern nint SendMessage(nint window, uint message, nint w, nint l);

	[DllImport("user32.dll")]
	private static extern nint CopyImage(nint image, uint type, int width, int height, uint how);

	private const uint LR_COPYFROMRESOURCE = 0x4000;

	// Windows Forms hands Windows two finished pictures (16 and 32 px at 100 %). The taskbar shows 24 px, and
	// Alt-Tab and the task view other sizes again, and all Windows can do with a finished picture is stretch it.
	// An icon that Windows loaded from the program's own file is different: Windows can go back to the file for
	// the frame of the size it needs (CopyImage with LR_COPYFROMRESOURCE, which works only for icons loaded
	// shared). AppWindow gives its window those, right after Windows Forms has set its own.
	internal static void FromExe(Form form)
	{
		if (!form.IsHandleCreated)
		{
			return;
		}
		(nint small, nint big) = Loaded();
		// Not there when the app runs inside another program (dotnet, a test host): Windows Forms' pictures stay.
		if (small != 0)
		{
			SendMessage(form.Handle, WM_SETICON, ICON_SMALL, small);
		}
		if (big != 0)
		{
			SendMessage(form.Handle, WM_SETICON, ICON_BIG, big);
		}
	}

	private static readonly object loading = new object();

	// The two icons out of the program's file and the sizes they were loaded for. They are loaded once and kept:
	// shared icons belong to Windows and are never destroyed, and a copy is made once at most.
	private static nint smallIcon, bigIcon;

	private static (int, int, int, int) loadedFor;

	private static (nint Small, nint Big) Loaded()
	{
		(int, int, int, int) sizes = (GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON), GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON));
		lock (loading)
		{
			if (sizes != loadedFor)
			{
				nint exe = GetModuleHandle(0);
				// The large one first: it is the size Windows itself loads a program's icon at.
				bigIcon = FromFile(exe, sizes.Item1, sizes.Item2);
				smallIcon = FromFile(exe, sizes.Item3, sizes.Item4);
				loadedFor = sizes;
			}
			return (smallIcon, bigIcon);
		}
	}

	// The frame of this size out of the program's file, as an icon Windows loaded itself. 0 when there is none, or
	// when what comes back is not of this size: a picture of another size would be stretched.
	private static nint FromFile(nint exe, int width, int height)
	{
		nint icon = LoadImage(exe, InExe, IMAGE_ICON, width, height, LR_SHARED);
		if (icon != 0 && !Measures(icon, width, height))
		{
			// Windows keeps the shared icon it loaded first and may answer with that one whatever size is asked for
			// (the documentation of LR_SHARED says so). From that one it goes back to the file for this size.
			icon = CopyImage(icon, IMAGE_ICON, width, height, LR_COPYFROMRESOURCE);
		}
		return icon != 0 && Measures(icon, width, height) ? icon : 0;
	}

	private static bool Measures(nint icon, int width, int height)
	{
		// FromHandle does not own the handle: disposing this leaves the icon alone.
		using Icon measured = System.Drawing.Icon.FromHandle(icon);
		return measured.Width == width && measured.Height == height;
	}

#if UISTRESS
	private const uint WM_GETICON = 0x7F;

	private static bool frameChecked;

	// For the stress test: what is wrong with the icons this window shows, or null. Each has to be a picture of
	// exactly the size Windows draws it at, and the one Windows loaded from the program's file.
	internal static string Check(Form form)
	{
		(nint small, nint big) = Loaded();
		foreach ((nint which, int cx, int cy, string name) in new[] { (ICON_SMALL, SM_CXSMICON, SM_CYSMICON, "title bar"), (ICON_BIG, SM_CXICON, SM_CYICON, "large") })
		{
			nint shown = SendMessage(form.Handle, WM_GETICON, which, 0);
			if (shown == 0)
			{
				// A dialog has no icon.
				continue;
			}
			int want = GetSystemMetrics(cx);
			using (Icon icon = System.Drawing.Icon.FromHandle(shown))
			{
				if (icon.Width != want || icon.Height != GetSystemMetrics(cy))
				{
					return $"the {name} icon is {icon.Width} x {icon.Height} px, and Windows draws it at {want}";
				}
			}
			nint fromFile = which == ICON_SMALL ? small : big;
			if (fromFile == 0)
			{
				return $"the program file has no {name} icon";
			}
			if (shown != fromFile)
			{
				return $"the {name} icon is not the one from the program file";
			}
		}
		if (big != 0 && !frameChecked)
		{
			frameChecked = true;
			return OtherSize(big, GetSystemMetrics(SM_CXSMICON) == 24 ? 32 : 24);
		}
		return null;
	}

	// The taskbar and Alt-Tab show the large icon at sizes of their own. Windows makes such a copy by going back to
	// the program's file (as its image lists do: CopyImage with LR_COPYFROMRESOURCE), which has to give the file's
	// own frame of that size, point for point, and not the large picture squeezed.
	private static string OtherSize(nint big, int size)
	{
		nint copy = CopyImage(big, IMAGE_ICON, size, size, LR_COPYFROMRESOURCE);
		nint frame = LoadImage(GetModuleHandle(0), InExe, IMAGE_ICON, size, size, 0);
		try
		{
			if (copy == 0 || frame == 0)
			{
				return $"no {size} px copy of the window's icon could be made";
			}
			using Icon a = System.Drawing.Icon.FromHandle(copy), b = System.Drawing.Icon.FromHandle(frame);
			using Bitmap x = a.ToBitmap(), y = b.ToBitmap();
			if (x.Size != new Size(size, size) || y.Size != x.Size)
			{
				return $"a {size} px copy of the window's icon is {x.Width} x {x.Height} px";
			}
			for (int i = 0; i < size * size; i++)
			{
				if (x.GetPixel(i % size, i / size) != y.GetPixel(i % size, i / size))
				{
					return $"a {size} px copy of the window's icon is not the program file's own {size} px picture";
				}
			}
			return null;
		}
		finally
		{
			// Both are this check's own: neither is a shared icon.
			if (copy != 0)
			{
				DestroyIcon(copy);
			}
			if (frame != 0)
			{
				DestroyIcon(frame);
			}
		}
	}
#endif

	// ---- app.ico -------------------------------------------------------------------------------------------

	// One frame as a PNG file.
	private static byte[] Png(int size)
	{
		using MemoryStream ms = new MemoryStream();
		using Stream stream = Open(size);
		if (stream != null)
		{
			stream.CopyTo(ms);
		}
		else
		{
			using Bitmap b = Draw(size);
			b.Save(ms, ImageFormat.Png);
		}
		return ms.ToArray();
	}

	// app.ico from the embedded frames (PNG-compressed, Windows Vista and later).
	private static byte[] Ico()
	{
		byte[][] frames = Sizes.Select(Png).ToArray();
		using MemoryStream ms = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(ms);
		w.Write((short)0);
		w.Write((short)1);
		w.Write((short)Sizes.Length);
		int offset = 6 + 16 * Sizes.Length;
		for (int i = 0; i < Sizes.Length; i++)
		{
			w.Write((byte)((Sizes[i] < 256) ? Sizes[i] : 0));
			w.Write((byte)((Sizes[i] < 256) ? Sizes[i] : 0));
			w.Write((byte)0);
			w.Write((byte)0);
			w.Write((short)1);
			w.Write((short)32);
			w.Write(frames[i].Length);
			w.Write(offset);
			offset += frames[i].Length;
		}
		foreach (byte[] f in frames)
		{
			w.Write(f);
		}
		w.Flush();
		return ms.ToArray();
	}

	public static void WriteIco(string path)
	{
		File.WriteAllBytes(path, Ico());
	}

	// Fallback if the frames are missing from the build: the logo's look (dark disc, green ring, check mark).
	private static Bitmap Draw(int s)
	{
		Bitmap bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
		using Graphics g = Graphics.FromImage(bmp);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Color.Transparent);
		Color green = Color.FromArgb(0x70, 0xE0, 0x60);
		using (SolidBrush disc = new SolidBrush(Color.FromArgb(0x21, 0x2A, 0x2E)))
		{
			g.FillEllipse(disc, 0.5f, 0.5f, s - 1f, s - 1f);
		}
		float u = s / 100f;
		using Pen ring = new Pen(green, Math.Max(1f, 6f * u));
		g.DrawEllipse(ring, 12f * u, 12f * u, 76f * u, 76f * u);
		using Pen check = new Pen(green, Math.Max(1.2f, 8f * u))
		{
			StartCap = LineCap.Round,
			EndCap = LineCap.Round,
			LineJoin = LineJoin.Round
		};
		g.DrawLines(check, new PointF[3]
		{
			new PointF(33f * u, 51f * u),
			new PointF(45f * u, 63f * u),
			new PointF(68f * u, 39f * u)
		});
		return bmp;
	}
}

// A window with the app's icon in its title bar, on the taskbar and in Alt-Tab, each from the frame of that size.
internal class AppWindow : Form
{
	public AppWindow()
	{
		base.Icon = AppIcon.Icon();
	}

	// Windows Forms sets its own two pictures at the end of this, each time the window is made. Before anything can
	// show them (the taskbar asks as soon as the window appears), they are replaced.
	protected override void CreateHandle()
	{
		base.CreateHandle();
		AppIcon.FromExe(this);
	}
}
