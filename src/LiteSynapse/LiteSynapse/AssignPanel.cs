using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

// The small editor that opens on a mouse button: its default, a key (with Ctrl, Shift or Alt), a macro, or nothing.
internal class AssignPanel : Panel
{
	private const int ModeDefault = 0;

	private const int ModeKey = 1;

	private const int ModeMacro = 2;

	private const int ModeOff = 3;

	private static readonly (string Glyph, string Name)[] Modes = new (string, string)[4]
	{
		("\u21BB", "DEFAULT"), ("\u2328", "KEYBOARD KEY"), ("M", "MACRO"), ("\u2298", "DISABLED")
	};

	private static readonly (string Text, string Key)[] Modifiers = new (string, string)[3]
	{
		("CTRL", "KEY_LEFT_CTRL"), ("SHIFT", "KEY_LEFT_SHIFT"), ("ALT", "KEY_LEFT_ALT")
	};

	// The button and what it does from now on; null puts it back to its default.
	public Action<string, KeyTarget> OnSave;

	// The panel closed: focus goes back to the drawing.
	public Action Closed;

	// The macros a side button can run, asked each time the panel opens.
	public Func<string[]> MacroNames;

	private readonly DarkCombo macros = new DarkCombo();

	private readonly KeyCapture cap = new KeyCapture();

	private readonly IconBtn[] modeButtons;

	private readonly ChoiceButton[] modButtons;

	private readonly ChoiceButton tab = new ChoiceButton { Text = "TAB", Size = new Size(70, 28) };

	private readonly ChoiceButton esc = new ChoiceButton { Text = "ESC", Size = new Size(70, 28) };

	private readonly PillButton cancel = new PillButton { Text = "CANCEL", Size = new Size(100, 32) };

	private readonly PillButton save = new PillButton { Text = "SAVE", Size = new Size(100, 32), Primary = true };

	private readonly List<string> mods = new List<string>();

	private string id;

	private string title;

	private string defaultText;

	private bool editable;

	private int mode;

	private bool CanRunMacro => KeyTarget.MacroTrigger(id) != null;

	public AssignPanel()
	{
		base.DoubleBuffered = true;
		base.BackColor = Color.FromArgb(24, 24, 24);
		base.Size = new Size(300, 300);
		base.Visible = false;
		modeButtons = Modes.Select(((string Glyph, string Name) m, int i) =>
		{
			IconBtn b = new IconBtn { Glyph = m.Glyph, Tip = m.Name, Location = new Point(5, 50 + i * 42) };
			((Control)b).Click += (object _, EventArgs _) => SetMode(i);
			return b;
		}).ToArray();
		modButtons = Modifiers.Select(((string Text, string Key) m, int i) =>
		{
			ChoiceButton b = new ChoiceButton { Text = m.Text, Size = new Size(70, 28) };
			((Control)b).Click += (object _, EventArgs _) => ToggleModifier(i);
			return b;
		}).ToArray();
		base.Controls.AddRange(modeButtons);
		base.Controls.Add(cap);
		base.Controls.AddRange(modButtons);
		// These two move focus and close the panel, so they are picked with a button.
		base.Controls.Add(tab);
		base.Controls.Add(esc);
		base.Controls.Add(macros);
		base.Controls.Add(save);
		base.Controls.Add(cancel);
		cap.Captured += Relayout;
		((Control)tab).Click += (object _, EventArgs _) => cap.Set((int)Keys.Tab);
		((Control)esc).Click += (object _, EventArgs _) => cap.Set((int)Keys.Escape);
		((Control)cancel).Click += (object _, EventArgs _) => Close();
		((Control)save).Click += (object _, EventArgs _) => Save();
	}

	public void Open(string id, string title, KeyTarget current, string def, bool editable)
	{
		this.id = id;
		this.title = title;
		defaultText = def;
		this.editable = editable;
		string macro = KeyTarget.MacroName(current?.Key);
		mode = (current == null) ? ModeDefault : (current.Key == "DISABLED") ? ModeOff : (macro != null) ? ModeMacro : ModeKey;
		macros.Items.Clear();
		macros.Items.AddRange(MacroNames?.Invoke() ?? Array.Empty<string>());
		macros.SelectedItem = macro ?? ((macros.Items.Count > 0) ? macros.Items[0] : null);
		cap.KeyName = (mode == ModeKey) ? current.Key : null;
		mods.Clear();
		if (mode == ModeKey && current.Mods != null)
		{
			mods.AddRange(current.Mods);
		}
		base.Visible = true;
		base.BringToFront();
		Relayout();
		((Control)(editable ? ((mode == ModeKey) ? cap : (Control)modeButtons[mode]) : cancel)).Focus();
	}

	private void Close()
	{
		base.Hide();
		Closed?.Invoke();
	}

	// Esc closes the panel from anywhere in it.
	protected override bool ProcessCmdKey(ref Message m, Keys keyData)
	{
		if (keyData == Keys.Escape)
		{
			Close();
			return true;
		}
		return base.ProcessCmdKey(ref m, keyData);
	}

	private void SetMode(int m)
	{
		mode = m;
		Relayout();
		if (m == ModeKey)
		{
			((Control)cap).Focus();
		}
	}

	private bool HasModifier(int i)
	{
		return mods.Any((string m) => m.EndsWith(Modifiers[i].Text, StringComparison.Ordinal));
	}

	private void ToggleModifier(int i)
	{
		if (mods.RemoveAll((string m) => m.EndsWith(Modifiers[i].Text, StringComparison.Ordinal)) == 0)
		{
			mods.Add(Modifiers[i].Key);
		}
		Relayout();
	}

	private KeyTarget Target()
	{
		return mode switch
		{
			ModeKey => (cap.KeyName == null) ? null : new KeyTarget { Key = cap.KeyName, Mods = mods.ToList() },
			ModeMacro => (CanRunMacro && macros.SelectedItem != null) ? new KeyTarget { Key = KeyTarget.MacroPrefix + macros.SelectedItem } : null,
			ModeOff => new KeyTarget { Key = "DISABLED" },
			_ => null
		};
	}

	private void Save()
	{
		KeyTarget t = Target();
		if (t != null || mode == ModeDefault)
		{
			OnSave?.Invoke(id, t);
			Close();
		}
	}

	private void Relayout()
	{
		bool key = editable && mode == ModeKey;
		for (int i = 0; i < modeButtons.Length; i++)
		{
			modeButtons[i].Active = i == mode;
			((Control)modeButtons[i]).Visible = editable;
			((Control)modeButtons[i]).Invalidate();
		}
		((Control)cap).Visible = key;
		((Control)cap).SetBounds(58, 90, base.Width - 76, 40);
		for (int i = 0; i < modButtons.Length; i++)
		{
			modButtons[i].Selected = HasModifier(i);
			((Control)modButtons[i]).Visible = key;
			((Control)modButtons[i]).Location = new Point(58 + i * 76, 138);
			((Control)modButtons[i]).Invalidate();
		}
		((Control)tab).Visible = key;
		((Control)tab).Location = new Point(58, 172);
		((Control)esc).Visible = key;
		((Control)esc).Location = new Point(134, 172);
		((Control)macros).Visible = editable && mode == ModeMacro && CanRunMacro && macros.Items.Count > 0;
		((Control)macros).SetBounds(58, 94, base.Width - 76, 30);
		int y = key ? 212 : 160;
		((Control)save).Visible = editable;
		((Control)save).Enabled = mode == ModeDefault || Target() != null;
		((Control)save).Location = new Point(58, y);
		((Control)cancel).Text = editable ? "CANCEL" : "CLOSE";
		((Control)cancel).Location = new Point(editable ? 164 : 58, y);
		base.Invalidate();
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		using (SolidBrush head = new SolidBrush(Color.FromArgb(30, 30, 30)))
		{
			g.FillRectangle(head, 1, 1, base.Width - 2, 40);
		}
		using (Pen edge = new Pen(Color.FromArgb(90, 90, 90)))
		{
			g.DrawRectangle(edge, 0, 0, base.Width - 1, base.Height - 1);
			g.DrawLine(edge, 1, 42, base.Width - 2, 42);
		}
		using (Pen x = new Pen(Color.Silver, 1.6f))
		{
			g.DrawLine(x, base.Width - 28, 14, base.Width - 16, 26);
			g.DrawLine(x, base.Width - 16, 14, base.Width - 28, 26);
		}
		Tx.Center(g, title, Theme.P(10f), Color.Silver, new RectangleF(0f, 0f, base.Width, 42f));
		RectangleF text = new RectangleF(58f, 88f, base.Width - 78, 66f);
		if (!editable)
		{
			Tx.Wrap(g, "This button is handled by the mouse itself, so LiteSynapse can't change it.", Theme.P(10f), Color.Silver, text);
			return;
		}
		Tx.Left(g, Modes[mode].Name, Theme.P(10.5f), Theme.Green, new RectangleF(58f, 52f, base.Width - 70, 30f));
		string note = mode switch
		{
			ModeDefault => "Sends " + defaultText + ".",
			ModeOff => "This button does nothing in this profile.",
			ModeMacro when !CanRunMacro => "Only the 12 side buttons can run a macro.",
			ModeMacro when macros.Items.Count == 0 => "No macros yet. Make one on the MACRO tab first.",
			_ => ""
		};
		Tx.Wrap(g, note, Theme.P(10f), Color.Silver, text);
		if (((Control)macros).Visible)
		{
			Tx.Wrap(g, "LiteSynapse must be running. In CS2 and other anti-cheat games this button does nothing.", Theme.P(9.5f), Color.Silver,
				new RectangleF(58f, 204f, base.Width - 78, 80f));
		}
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		if (e.Y < 42 && e.X > base.Width - 40)
		{
			Close();
		}
	}
}
