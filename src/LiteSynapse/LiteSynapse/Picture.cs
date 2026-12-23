using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace LiteSynapse;

// The part of a drawing that never changes (the mouse's body, a card's rounded face), drawn once and copied from then on.
// Smooth curves and gradients are the slow part of every repaint, and a repaint is what a moving pointer causes.
internal sealed class Picture : IDisposable
{
	private Bitmap picture;

	// paint draws the whole area. It runs again when the size changes.
	public void Draw(Graphics g, Size size, Action<Graphics> paint)
	{
		if (size.Width <= 0 || size.Height <= 0)
		{
			return;
		}
		if (picture == null || picture.Size != size)
		{
			picture?.Dispose();
			picture = New(size);
			using Graphics to = Graphics.FromImage(picture);
			Theme.Quality(to);
			paint(to);
		}
		GraphicsState before = g.Save();
		Exact(g);
		g.DrawImage(picture, new Rectangle(Point.Empty, size), 0, 0, size.Width, size.Height, GraphicsUnit.Pixel);
		g.Restore(before);
	}

	public void Dispose()
	{
		picture?.Dispose();
		picture = null;
	}

	private static Bitmap New(Size size)
	{
		// No alpha: these pictures cover their whole area, and Windows draws text on them as on the screen.
		return new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
	}

	// Pixel for pixel, with nothing blended.
	private static void Exact(Graphics g)
	{
		g.CompositingMode = CompositingMode.SourceCopy;
		g.InterpolationMode = InterpolationMode.NearestNeighbor;
		g.PixelOffsetMode = PixelOffsetMode.Half;
		g.SmoothingMode = SmoothingMode.None;
	}

	// ---- Rounded faces -------------------------------------------------------------------------------------

	private sealed class Face
	{
		public Bitmap Corners;

		// Half the size of Corners, rounded down: the row and column in the middle are what the straight edges look like.
		public int Middle;

		public Color[] Edge;
	}

	// Per thread, like Theme's fonts: the window and the tray panel paint on different threads.
	[ThreadStatic]
	private static Dictionary<(int, int, int, float), Face> faces;

	// A rounded rectangle with a hairline edge that fills size. Only its four corners need smoothing.
	public static void RoundedFace(Graphics g, Size size, Color behind, Color fill, Color edge, float radius)
	{
		int m = (int)Math.Ceiling(radius) + 3;
		int n = 2 * m + 1;
		if (size.Width < n || size.Height < n)
		{
			DrawFace(g, size, behind, fill, edge, radius);
			return;
		}
		faces ??= new Dictionary<(int, int, int, float), Face>();
		if (!faces.TryGetValue((behind.ToArgb(), fill.ToArgb(), edge.ToArgb(), radius), out Face face))
		{
			face = new Face { Corners = New(new Size(n, n)), Middle = m, Edge = new Color[n] };
			using (Graphics to = Graphics.FromImage(face.Corners))
			{
				Theme.Quality(to);
				DrawFace(to, face.Corners.Size, behind, fill, edge, radius);
			}
			for (int i = 0; i < n; i++)
			{
				face.Edge[i] = Color.FromArgb(255, face.Corners.GetPixel(m, i));
			}
			faces[(behind.ToArgb(), fill.ToArgb(), edge.ToArgb(), radius)] = face;
		}
		int right = size.Width - m, bottom = size.Height - m;
		GraphicsState before = g.Save();
		Exact(g);
		using (SolidBrush brush = new SolidBrush(face.Edge[m]))
		{
			g.FillRectangle(brush, m, m, right - m, bottom - m);
			// The straight edges, one line of pixels at a time; the drawing is the same turned on its side.
			for (int i = 0; i < m; i++)
			{
				brush.Color = face.Edge[i];
				g.FillRectangle(brush, m, i, right - m, 1);
				g.FillRectangle(brush, i, m, 1, bottom - m);
				brush.Color = face.Edge[n - m + i];
				g.FillRectangle(brush, m, bottom + i, right - m, 1);
				g.FillRectangle(brush, right + i, m, 1, bottom - m);
			}
		}
		Corner(0, 0, 0, 0);
		Corner(right, 0, m + 1, 0);
		Corner(0, bottom, 0, m + 1);
		Corner(right, bottom, m + 1, m + 1);
		g.Restore(before);

		void Corner(int x, int y, int fromX, int fromY)
		{
			g.DrawImage(face.Corners, new Rectangle(x, y, m, m), fromX, fromY, m, m, GraphicsUnit.Pixel);
		}
	}

	private static void DrawFace(Graphics g, Size size, Color behind, Color fill, Color edge, float radius)
	{
		g.Clear(behind);
		// The 1 px edge exactly on the outermost pixels. It used to stop half a pixel short on the right and at the
		// bottom, where the line then lay across two columns of pixels as a blur.
		using GraphicsPath path = Theme.Round(Theme.Inside(size, 1f), radius);
		using SolidBrush inside = new SolidBrush(fill);
		g.FillPath(inside, path);
		using Pen line = new Pen(edge, 1f);
		g.DrawPath(line, path);
	}
}
