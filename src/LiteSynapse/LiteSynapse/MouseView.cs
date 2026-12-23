using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

// What the top and side drawings of the mouse share: the button labels that can be clicked, or reached with the arrow
// keys and opened with Enter.
internal abstract class MouseView : Control, IShowing
{
	public MouseProfile Profile;

	public Action<string> EditRequested;

	// What a button the profile leaves alone sends; null when that is not known.
	public Func<string, string> BaseLabel;

	// The profile belongs to a game with anti-cheat: a macro does nothing there.
	public bool ProtectedGame;

	protected readonly List<(RectangleF rect, string id)> hits = new List<(RectangleF, string)>();

	// The buttons FIND A BUTTON found.
	private IReadOnlyCollection<string> found = Array.Empty<string>();

	// The button under the pointer or picked with the arrow keys.
	protected string hover;

	// The button last edited: the arrow keys go on from it when the editor closes.
	private string edited;

	// Everything the labels show, apart from the pointer.
	protected abstract string Describe();

	// The labels come from the profile, which changes without this control being told: a kept picture of it is used only
	// while they read the same.
	public string Showing()
	{
		return Describe();
	}

	// What Describe said when it was last drawn.
	private string painted;

	// After a new Profile, BaseLabel or ProtectedGame: draws again if that changes a label.
	public void ShowChanges()
	{
		if (Describe() != painted)
		{
			base.Invalidate();
		}
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		painted = Describe();
		base.OnPaint(e);
	}

	protected bool Hot(string id)
	{
		return hover == id || found.Contains(id);
	}

	// Lights up these buttons and picks the first, so Enter edits it.
	public void ShowFound(IReadOnlyCollection<string> ids)
	{
		found = ids;
		hover = ids.FirstOrDefault();
		base.Invalidate();
	}

	protected MouseView()
	{
		base.DoubleBuffered = true;
		base.BackColor = Theme.Bg;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, value: true);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		return keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Enter or Keys.Space || base.IsInputKey(keyData);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		int at = hits.FindIndex(((RectangleF rect, string id) h) => h.id == hover);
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
				Edit(hits[at].id);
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
			Hover(hits.Any(((RectangleF rect, string id) h) => h.id == edited) ? edited : hits[0].id);
		}
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		found = Array.Empty<string>();
		base.Invalidate();
		Hover(null);
	}

	private void Edit(string id)
	{
		edited = id;
		EditRequested?.Invoke(id);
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
		return hits.FindIndex(((RectangleF rect, string id) h) => h.rect.Contains(p));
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
			Edit(hits[at].id);
		}
	}
}
