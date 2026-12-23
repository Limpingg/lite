using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

// What every hand-drawn button shares: hover, focus and one press per key stroke.
//
// A press fires when the key comes up, so holding it does not repeat the action. It counts only when the key also went
// down here: closing a dialog with Enter used to press the button behind it with the release, and open the dialog again.
internal abstract class PressControl : Control
{
	protected bool hover;

	private bool armed;

	private bool repeat;

	protected PressControl()
	{
		base.DoubleBuffered = true;
		base.Cursor = Cursors.Hand;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
		// Two quick clicks are two presses; Windows would turn the second into a double-click and it would be lost.
		SetStyle(ControlStyles.StandardDoubleClick, value: false);
	}

	// Set where the control lies on something its parent painted in another colour than the parent's own.
	public Color? Backdrop { get; set; }

	// The colour behind this control, for the corners of a round button.
	protected Color Behind
	{
		get
		{
			if (Backdrop.HasValue)
			{
				return Backdrop.Value;
			}
			for (Control c = base.Parent; c != null; c = c.Parent)
			{
				if (c.BackColor.A == 255)
				{
					return c.BackColor;
				}
			}
			return base.BackColor;
		}
	}

	protected virtual void Press()
	{
		OnClick(EventArgs.Empty);
	}

	// Windows reports a click for every mouse button. The wheel and the side buttons get pressed here to find them on the
	// drawing, and must not press what is under the pointer.
	protected override void OnClick(EventArgs e)
	{
		if (e is MouseEventArgs m && m.Button != MouseButtons.Left)
		{
			return;
		}
		base.OnClick(e);
	}

	protected static bool IsPressKey(Keys key)
	{
		return key == Keys.Space || key == Keys.Enter;
	}

	protected override bool IsInputKey(Keys keyData)
	{
		return IsPressKey(keyData) || base.IsInputKey(keyData);
	}

	protected override void WndProc(ref Message m)
	{
		// WM_KEYDOWN: bit 30 says the key was already down.
		if (m.Msg == 0x100)
		{
			repeat = ((long)m.LParam & 0x40000000) != 0;
		}
		base.WndProc(ref m);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		if (base.Enabled && IsPressKey(e.KeyCode))
		{
			armed |= !repeat;
			e.Handled = true;
		}
	}

	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		if (base.Enabled && armed && IsPressKey(e.KeyCode))
		{
			armed = false;
			e.Handled = true;
			Press();
		}
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.OnGotFocus(e);
		base.Invalidate();
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.OnLostFocus(e);
		armed = false;
		base.Invalidate();
	}

	// On the way down, as Windows' own buttons do: after the click it would take the focus back from whatever the click
	// opened.
	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (e.Button == MouseButtons.Left && base.Enabled && base.CanFocus)
		{
			Focus();
		}
	}

	protected override void OnMouseEnter(EventArgs e)
	{
		base.OnMouseEnter(e);
		hover = true;
		base.Invalidate();
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		base.OnMouseLeave(e);
		hover = false;
		base.Invalidate();
	}

	protected override void OnEnabledChanged(EventArgs e)
	{
		base.OnEnabledChanged(e);
		base.Cursor = base.Enabled ? Cursors.Hand : Cursors.Default;
		base.Invalidate();
	}

	protected override void OnTextChanged(EventArgs e)
	{
		base.OnTextChanged(e);
		base.Invalidate();
	}
}
