using System;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

internal class KeyCapture : Control
{
	public string KeyName;

	// The virtual-key code behind KeyName (left Shift/Ctrl/Alt for the generic ones), and whether it needs the
	// extended-key flag when injected. Set together with KeyName.
	public int Vk;

	public bool Ext;

	// Ctrl, Shift and Alt held while the key was pressed. None when the key is one of them, or came from a button.
	public Keys HeldMods { get; private set; }

	public event Action Captured;

	public KeyCapture()
	{
		base.SetStyle((ControlStyles)139778, true);
		base.TabStop = true;
		base.Height = 44;
		base.Cursor = Cursors.Hand;
	}

	// Tab and Esc keep their meaning in the window (next control, close); Set adds them as keys.
	protected override bool IsInputKey(Keys k)
	{
		Keys code = k & Keys.KeyCode;
		return code != Keys.Tab && code != Keys.Escape;
	}

	public void Set(int vk, Keys held = Keys.None)
	{
		string n = Keys2.NameFromVk(vk);
		if (n != null)
		{
			HeldMods = (vk is >= 160 and <= 165) ? Keys.None : held;
			KeyName = n;
			Vk = vk;
			Ext = Keys2.IsExt(vk);
			base.Invalidate();
			Captured?.Invoke();
		}
	}

	protected override bool ProcessCmdKey(ref Message m, Keys keyData)
	{
		if (!base.Focused)
		{
			return base.ProcessCmdKey(ref m, keyData);
		}
		// Tab/Shift-Tab and Escape must still move focus away, or a keyboard user is trapped in the field forever.
		// Everything else is captured as the key to bind.
		Keys kc = keyData & Keys.KeyCode;
		if (kc == Keys.Tab || kc == Keys.Escape || keyData == (Keys.Alt | Keys.F4))
		{
			return base.ProcessCmdKey(ref m, keyData);
		}
		// Still held from opening this box (Enter): not a key the user chose.
		if (((long)m.LParam & 0x40000000) != 0)
		{
			return true;
		}
		int vk = (int)(keyData & Keys.KeyCode);
		// WinForms hands over the generic Shift/Ctrl/Alt codes; the message says which side. Shift is told
		// apart by its scan code (Right Shift is 36), Ctrl and Alt by the extended-key bit.
		long lp = (long)m.LParam;
		if (vk == 16)
		{
			vk = (((lp >> 16) & 0xFF) == 0x36) ? 161 : 160;
		}
		else if (vk == 17)
		{
			vk = (((lp >> 24) & 1) != 0) ? 163 : 162;
		}
		else if (vk == 18)
		{
			vk = (((lp >> 24) & 1) != 0) ? 165 : 164;
		}
		Set(vk, keyData & Keys.Modifiers);
		return true;
	}

	// Windows only reports Print Screen when it comes up.
	protected override void OnKeyUp(KeyEventArgs e)
	{
		base.OnKeyUp(e);
		if (e.KeyCode == Keys.PrintScreen)
		{
			Set((int)Keys.PrintScreen, e.Modifiers);
			e.Handled = true;
		}
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.Focus();
		base.Invalidate();
	}

	protected override void OnGotFocus(EventArgs e)
	{
		base.Invalidate();
	}

	protected override void OnLostFocus(EventArgs e)
	{
		base.Invalidate();
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		g.Clear(Color.FromArgb(18, 18, 18));
		using (Pen p = new Pen(base.Focused ? Theme.Green : Color.FromArgb(110, 110, 110)))
		{
			g.DrawRectangle(p, 0, 0, base.Width - 1, base.Height - 1);
		}
		string text = (KeyName != null) ? KeyLabels.Pretty(KeyName) : (base.Focused ? "Press a key..." : "Click here, then press a key");
		Tx.Center(g, text, Theme.P(11f), (KeyName != null) ? Theme.Text : Theme.Dim, new RectangleF(0f, 0f, base.Width, base.Height));
	}
}
