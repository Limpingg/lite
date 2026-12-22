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

	public void Set(int vk)
	{
		string n = Keys2.NameFromVk(vk);
		if (n != null)
		{
			KeyName = n;
			Vk = vk;
			Ext = Keys2.IsExt(vk);
			base.Invalidate();
			Captured?.Invoke();
		}
	}

	protected override bool ProcessCmdKey(ref Message m, Keys keyData)
	{
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_001d: Expected I4, but got Unknown
		//IL_000a: Unknown result type (might be due to invalid IL or missing references)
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
		Set(vk);
		return true;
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
		//IL_0032: Unknown result type (might be due to invalid IL or missing references)
		//IL_0038: Expected Obj, but got Unknown
		Graphics g = e.Graphics;
		g.Clear(Color.FromArgb(18, 18, 18));
		Pen p = new Pen(base.Focused ? Theme.Green : Color.FromArgb(110, 110, 110));
		try
		{
			g.DrawRectangle(p, 0, 0, base.Width - 1, base.Height - 1);
			string t;
			if (KeyName != null)
			{
				t = Ui.PrettyKey(KeyName);
			}
			else
			{
				t = (base.Focused ? "Press a key..." : "Click here, then press a key");
			}
			Font f = Theme.P(11f, (FontStyle)0);
			try
			{
				Tx.Center(g, t, f, (KeyName != null) ? Theme.Text : Theme.Dim, new RectangleF(0f, 0f, base.Width, base.Height));
			}
			finally
			{
			}
		}
		finally
		{
			((IDisposable)p)?.Dispose();
		}
	}
}
