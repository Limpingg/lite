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
		using GraphicsPath path = Theme.Round(new RectangleF(Theme.Px(1f), Theme.Px(2f), base.Width - Theme.Px(3f), base.Height - Theme.Px(5f)), (base.Height - Theme.Px(5f)) / 2f);
		// A switch that cannot be used must not look like one that can: muted, whatever its position.
		Color onColor = base.Enabled ? Theme.Green : Theme.GreenDark;
		using (SolidBrush fill = new SolidBrush(on ? onColor : Theme.Raised))
		{
			g.FillPath(fill, path);
		}
		if (!on)
		{
			using Pen edge = new Pen(Color.FromArgb(110, 110, 116), Theme.Px(1f));
			g.DrawPath(edge, path);
		}
		float d = base.Height - Theme.Px(11f);
		float x = on ? (base.Width - d - Theme.Px(6f)) : Theme.Px(5f);
		using SolidBrush knob = new SolidBrush(on ? Color.Black : (base.Enabled ? Color.FromArgb(200, 200, 205) : Color.FromArgb(110, 110, 116)));
		g.FillEllipse(knob, x, Theme.Px(5f), d, d);
		// Keyboard focus ring: a faint accent outline around the whole switch, only when it has focus.
		if (base.Focused && base.Enabled)
		{
			using GraphicsPath ring = Theme.Round(new RectangleF(Theme.Px(0.5f), Theme.Px(1f), base.Width - Theme.Px(2f), base.Height - Theme.Px(3f)), (base.Height - Theme.Px(3f)) / 2f);
			using Pen rp = new Pen(Theme.Green, Theme.Px(1.4f));
			g.DrawPath(rp, ring);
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
