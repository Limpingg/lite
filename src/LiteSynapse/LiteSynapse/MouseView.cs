using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

// What the top and side drawings of the mouse share: the button labels that can be clicked, or reached with the arrow
// keys and opened with Enter.
internal abstract class MouseView : Control
{
	public MouseProfile Profile;

	public Action<string, string> EditRequested;

	public Func<string, string> BaseLabel;

	protected readonly List<(RectangleF rect, string id, string def)> hits = new List<(RectangleF, string, string)>();

	// The button under the pointer or picked with the arrow keys.
	protected string hover;

	protected MouseView()
	{
		base.DoubleBuffered = true;
		base.BackColor = Theme.Bg;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		return keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter or Keys.Space || base.IsInputKey(keyData);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		int at = hits.FindIndex(((RectangleF rect, string id, string def) h) => h.id == hover);
		switch (e.KeyCode)
		{
		case Keys.Up:
		case Keys.Left:
			Hover(hits.Count == 0 ? null : hits[Math.Max(0, at - 1)].id);
			break;
		case Keys.Down:
		case Keys.Right:
			Hover(hits.Count == 0 ? null : hits[Math.Min(hits.Count - 1, at + 1)].id);
			break;
		case Keys.Enter:
		case Keys.Space:
			if (at >= 0)
			{
				EditRequested?.Invoke(hits[at].id, hits[at].def);
			}
			break;
		default:
			return;
		}
		e.Handled = true;
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.OnGotFocus(e);
		if (hover == null && hits.Count > 0)
		{
			Hover(hits[0].id);
		}
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		Hover(null);
	}

	private void Hover(string id)
	{
		if (id != hover)
		{
			hover = id;
			base.Invalidate();
		}
	}

	private int At(Point p)
	{
		return hits.FindIndex(((RectangleF rect, string id, string def) h) => h.rect.Contains(p));
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		int at = At(e.Location);
		base.Cursor = (at >= 0) ? Cursors.Hand : Cursors.Default;
		if (at >= 0 || !base.Focused)
		{
			Hover((at >= 0) ? hits[at].id : null);
		}
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		base.OnMouseLeave(e);
		if (!base.Focused)
		{
			Hover(null);
		}
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		int at = At(e.Location);
		if (at >= 0)
		{
			EditRequested?.Invoke(hits[at].id, hits[at].def);
		}
	}
}
