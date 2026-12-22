using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LiteSynapse;

// The small editor that opens on a mouse button: its default, a key (with Ctrl, Shift, Alt or Win), a macro, a ready-made
// action, or nothing.
internal class AssignPanel : Panel
{
	private const int ModeDefault = 0;

	private const int ModeKey = 1;

	private const int ModeMacro = 2;

	private const int ModeReady = 3;

	private const int ModeOff = 4;

	private static readonly string[] Modes = new string[5] { "Default", "A key", "A macro", "Ready-made", "Nothing" };

	private static readonly (string Text, string Key, Keys Held)[] Modifiers = new (string, string, Keys)[4]
	{
		("CTRL", "KEY_LEFT_CTRL", Keys.Control), ("SHIFT", "KEY_LEFT_SHIFT", Keys.Shift), ("ALT", "KEY_LEFT_ALT", Keys.Alt), ("WIN", "KEY_LEFT_WIN", Keys.None)
	};

	private const int Pad = 20;

	// Below the five choices: the key box, the list or the note of the one that is picked.
	private const int BodyTop = 240;

	private const int ButtonsTop = 364;

	public const int PanelHeight = 410;

	// The button and what it does from now on; null puts it back to its default.
	public Action<string, KeyTarget> OnSave;

	// The panel closed: focus goes back to the drawing.
	public Action Closed;

	// The macros a side button can run, asked each time the panel opens.
	public Func<string[]> MacroNames;

	// "Run macros anywhere" is on.
	public Func<bool> MacrosEverywhere;

	// The profile belongs to a game with anti-cheat.
	public Func<bool> ProtectedGame;

	private readonly DarkCombo macros = new DarkCombo();

	private readonly DarkCombo ready = new DarkCombo();

	private readonly KeyCapture cap = new KeyCapture();

	private readonly ChoiceButton[] modeButtons;

	private readonly ChoiceButton[] modButtons;

	// These move focus, close the panel or never reach the window as a key press, so they are picked with a button.
	private readonly ChoiceButton[] keyButtons;

	private readonly PillButton cancel = new PillButton { Text = "CANCEL" };

	private readonly PillButton save = new PillButton { Text = "SAVE", Primary = true };

	private readonly List<string> mods = new List<string>();

	private string id;

	private string title;

	private string sends;

	private bool editable;

	private int mode;

	private bool CanRunMacro => KeyTarget.MacroTrigger(id) != null;

	public AssignPanel()
	{
		base.DoubleBuffered = true;
		base.BackColor = Color.FromArgb(24, 24, 24);
		base.Size = new Size(320, PanelHeight);
		base.Visible = false;
		int width = base.Width - 2 * Pad;
		modeButtons = Modes.Select((string name, int i) =>
		{
			ChoiceButton b = new ChoiceButton { Text = name, Bounds = new Rectangle(Pad, 52 + i * 36, width, 30) };
			b.Click += (object _, EventArgs _) => SetMode(i);
			return b;
		}).ToArray();
		modButtons = Modifiers.Select(((string Text, string Key, Keys Held) m, int i) =>
		{
			ChoiceButton b = new ChoiceButton { Text = m.Text, Bounds = new Rectangle(Pad + i * 72, BodyTop + 48, 64, 28) };
			b.Click += (object _, EventArgs _) => ToggleModifier(i);
			return b;
		}).ToArray();
		keyButtons = new (string Text, Keys Key, int X, int Width)[3]
		{
			("TAB", Keys.Tab, 0, 64), ("ESC", Keys.Escape, 72, 64), ("PRINT SCREEN", Keys.PrintScreen, 144, 136)
		}.Select(((string Text, Keys Key, int X, int Width) k) =>
		{
			ChoiceButton b = new ChoiceButton { Text = k.Text, Bounds = new Rectangle(Pad + k.X, BodyTop + 82, k.Width, 28) };
			b.Click += (object _, EventArgs _) => cap.Set((int)k.Key);
			return b;
		}).ToArray();
		cap.Bounds = new Rectangle(Pad, BodyTop, width, 40);
		macros.Bounds = ready.Bounds = new Rectangle(Pad, BodyTop, width, 30);
		base.Controls.AddRange(modeButtons);
		base.Controls.Add(cap);
		base.Controls.AddRange(modButtons);
		base.Controls.AddRange(keyButtons);
		base.Controls.Add(macros);
		base.Controls.Add(ready);
		base.Controls.Add(Ui.Fit(save));
		base.Controls.Add(Ui.Fit(cancel));
		cap.Captured += TakeHeldModifiers;
		ready.SelectedIndexChanged += Relayout;
		cancel.Click += (object _, EventArgs _) => Close();
		save.Click += (object _, EventArgs _) => Save();
	}

	// sends: what the button does without a setting here, null when that is not known.
	public void Open(string id, string title, KeyTarget current, string sends, bool editable)
	{
		this.id = id;
		this.title = title;
		this.sends = sends;
		this.editable = editable;
		string macro = KeyTarget.MacroName(current?.Key);
		IReadOnlyList<ReadyAction> actions = ReadyActions.For(ProtectedGame());
		ReadyAction action = ReadyActions.Find(current, actions);
		mode = (current == null) ? ModeDefault : (current.Key == KeyTarget.Disabled) ? ModeOff : (macro != null) ? ModeMacro : (action != null) ? ModeReady : ModeKey;
		macros.Items.Clear();
		macros.Items.AddRange(MacroNames());
		macros.SelectedItem = macro ?? macros.Items.FirstOrDefault();
		ready.Items.Clear();
		ready.Items.AddRange(actions);
		ready.SelectedItem = action ?? actions[0];
		bool key = Keys2.Vk(current?.Key) != 0;
		cap.KeyName = key ? current.Key : null;
		mods.Clear();
		if (key && current.Mods != null)
		{
			mods.AddRange(current.Mods);
		}
		base.Visible = true;
		base.BringToFront();
		Relayout();
		(editable ? ((mode == ModeKey) ? cap : (Control)modeButtons[mode]) : cancel).Focus();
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
			cap.Focus();
		}
	}

	// Ctrl+C pressed in the box means Ctrl and C. A key pressed alone keeps the modifiers picked with the buttons, which
	// is how one hand sets the same.
	private void TakeHeldModifiers()
	{
		if (cap.HeldMods != Keys.None)
		{
			for (int i = 0; i < Modifiers.Length; i++)
			{
				if (Modifiers[i].Held != Keys.None && HasModifier(i) != cap.HeldMods.HasFlag(Modifiers[i].Held))
				{
					ToggleModifier(i);
				}
			}
		}
		Relayout();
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
			ModeReady => ((ReadyAction)ready.SelectedItem)?.Target(),
			ModeOff => new KeyTarget { Key = KeyTarget.Disabled },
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
			modeButtons[i].Selected = i == mode;
			modeButtons[i].Visible = editable;
			modeButtons[i].Invalidate();
		}
		cap.Visible = key;
		for (int i = 0; i < modButtons.Length; i++)
		{
			modButtons[i].Selected = HasModifier(i);
			modButtons[i].Visible = key;
			modButtons[i].Invalidate();
		}
		foreach (ChoiceButton b in keyButtons)
		{
			b.Visible = key;
		}
		macros.Visible = editable && mode == ModeMacro && CanRunMacro && macros.Items.Count > 0;
		ready.Visible = editable && mode == ModeReady;
		save.Visible = editable;
		save.Enabled = mode == ModeDefault || Target() != null;
		cancel.Text = editable ? "CANCEL" : "CLOSE";
		Ui.Line(Pad, ButtonsTop, 8, editable ? new Control[2] { save, cancel } : new Control[1] { cancel });
		base.Invalidate();
	}

	private string Note()
	{
		switch (mode)
		{
		case ModeDefault:
			return (sends != null) ? ("Sends " + sends + ".") : "The mouse keeps the key it had here. Pick a key to be sure.";
		case ModeOff:
			return "This button does nothing in this profile.";
		case ModeReady:
			return "Sends " + KeyLabels.Combo(Target()) + ". The mouse does this by itself.";
		case ModeMacro when !CanRunMacro:
			return "Only the 12 side buttons can run a macro.";
		case ModeMacro when macros.Items.Count == 0:
			return "No macros yet. Make one on the MACRO tab first.";
		case ModeMacro when ProtectedGame():
			return "This profile is for a game with anti-cheat. A macro does nothing there. Pick a key instead.";
		case ModeMacro when MacrosEverywhere():
			return "Runs while LiteSynapse is running. Never in CS2 and other anti-cheat games.";
		case ModeMacro:
			return "Runs only while a linked game is in front. \"Run macros anywhere\" in Settings changes that. Never in anti-cheat games.";
		default:
			return "";
		}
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
		if (!editable)
		{
			Tx.Wrap(g, "This button is handled by the mouse itself, so LiteSynapse can't change it.", Theme.P(10f), Color.Silver, new RectangleF(Pad, 60f, base.Width - 2 * Pad, 80f));
			return;
		}
		int top = (macros.Visible || ready.Visible) ? (BodyTop + 38) : (BodyTop + 4);
		bool warn = mode == ModeMacro && ProtectedGame();
		Tx.Wrap(g, Note(), Theme.P(9.5f), warn ? Theme.Amber : Color.Silver, new RectangleF(Pad, top, base.Width - 2 * Pad, ButtonsTop - top - 4));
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
