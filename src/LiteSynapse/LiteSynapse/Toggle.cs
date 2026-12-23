using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class Toggle : PressControl
{
	private bool on;

	public bool Checked
	{
		get
		{
			return on;
		}
		set
		{
			if (on != value)
			{
				on = value;
				base.Invalidate();
				CheckedChanged?.Invoke();
			}
		}
	}

	public event Action CheckedChanged;

	public Toggle()
	{
		base.Size = Theme.Px(new Size(40, 22));
		base.BackColor = Theme.Bg;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(Behind);
		// Windows 11 style: off is an outlined track with a grey knob, on is the accent with a dark knob.
		// The track's box, in whole pixels at every scale. Off, the path is the middle of its outline, half a line in,
		// so that the outline lies on whole pixels inside the box instead of across its edge.
		RectangleF track = new RectangleF(Theme.Px(1), Theme.Px(2), base.Width - Theme.Px(3), base.Height - Theme.Px(5));
		float line = Theme.Whole(1f);
		using GraphicsPath path = on ? Theme.Round(track, track.Height / 2f) : Theme.Round(Theme.Inside(track, line), (track.Height - line) / 2f);
		// A switch that cannot be used must not look like one that can: muted, whatever its position.
		Color onColor = base.Enabled ? Theme.Green : Theme.GreenDark;
		using (SolidBrush fill = new SolidBrush(on ? onColor : Theme.Raised))
		{
			g.FillPath(fill, path);
		}
		if (!on)
		{
			using Pen edge = new Pen(Color.FromArgb(110, 110, 116), line);
			g.DrawPath(edge, path);
		}
		// The knob, the same distance from the track's edge above, below and at its side.
		float d = track.Height - 2 * Theme.Px(3);
		float x = on ? (track.Right - Theme.Px(4) - d) : (track.X + Theme.Px(4));
		using SolidBrush knob = new SolidBrush(on ? Color.Black : (base.Enabled ? Color.FromArgb(200, 200, 205) : Color.FromArgb(110, 110, 116)));
		g.FillEllipse(knob, x, track.Y + Theme.Px(3), d, d);
		// Keyboard focus ring: a faint accent outline around the whole switch, only when it has focus.
		if (base.Focused && base.Enabled)
		{
			RectangleF around = RectangleF.Inflate(track, Theme.Px(1), Theme.Px(1));
			Theme.FocusRing(g, around, around.Height / 2f);
		}
	}

	protected override void Press()
	{
		Checked = !Checked;
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		if (base.Enabled && e.Button == MouseButtons.Left)
		{
			Press();
		}
	}
}
