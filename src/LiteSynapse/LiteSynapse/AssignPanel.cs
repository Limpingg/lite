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

	private static readonly (string Text, Keys Held)[] Modifiers = new (string, Keys)[4]
	{
		("CTRL", Keys.Control), ("SHIFT", Keys.Shift), ("ALT", Keys.Alt), ("WIN", Keys.None)
	};

	private static int Pad => Theme.Px(20);

	// Below the five choices: the key box, the list or the note of the one that is picked.
	private static int BodyTop => Theme.Px(240);

	private static int ButtonsTop => Theme.Px(364);

	public static int PanelHeight => Theme.Px(410);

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

	// Every key, for a hand on the mouse and for the keys the box cannot take (Tab, Esc).
	private readonly DarkCombo keyList;

	private readonly PillButton cancel = new PillButton { Text = "CANCEL" };

	private readonly PillButton save = new PillButton { Text = "SAVE", Primary = true };

	private readonly ModifierPick mods = new ModifierPick();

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
		base.Size = new Size(Theme.Px(320), PanelHeight);
		base.Visible = false;
		int width = base.Width - 2 * Pad;
		modeButtons = Modes.Select((string name, int i) =>
		{
			ChoiceButton b = new ChoiceButton { Text = name, Bounds = new Rectangle(Pad, Theme.Px(52 + i * 36), width, Theme.Px(30)) };
			b.Click += (object _, EventArgs _) => SetMode(i);
			return b;
		}).ToArray();
		modButtons = Modifiers.Select(((string Text, Keys Held) m, int i) =>
		{
			ChoiceButton b = new ChoiceButton { Text = m.Text, Bounds = new Rectangle(Pad + Theme.Px(i * 72), BodyTop + Theme.Px(48), Theme.Px(64), Theme.Px(28)) };
			b.Click += (object _, EventArgs _) =>
			{
				mods.Click(m.Text);
				Relayout();
			};
			return b;
		}).ToArray();
		keyList = cap.KeyList();
		keyList.Bounds = new Rectangle(Pad, BodyTop + Theme.Px(84), width, Theme.Px(30));
		cap.Bounds = new Rectangle(Pad, BodyTop, width, Theme.Px(40));
		macros.Bounds = ready.Bounds = new Rectangle(Pad, BodyTop, width, Theme.Px(30));
		base.Controls.AddRange(modeButtons);
		base.Controls.Add(cap);
		base.Controls.AddRange(modButtons);
		base.Controls.Add(keyList);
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
		mods.Load(key ? current.Mods : null);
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

	// An open list lies on the window, not in the panel, so it does not go away with it.
	protected override void OnVisibleChanged(EventArgs e)
	{
		base.OnVisibleChanged(e);
		if (!base.Visible)
		{
			keyList?.CloseList();
			macros.CloseList();
			ready.CloseList();
		}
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

	private void TakeHeldModifiers()
	{
		mods.Press(Modifiers.Where(((string Text, Keys Held) m) => (cap.HeldMods & m.Held) != 0).Select(((string Text, Keys Held) m) => m.Text).ToList());
		Relayout();
	}

	private KeyTarget Target()
	{
		return mode switch
		{
			ModeKey => (cap.KeyName == null) ? null : new KeyTarget { Key = cap.KeyName, Mods = mods.Names.ToList() },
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
		cap.Shown = (key && cap.KeyName != null) ? KeyLabels.Combo(Target()) : null;
		cap.Invalidate();
		for (int i = 0; i < modButtons.Length; i++)
		{
			modButtons[i].Selected = mods.Has(Modifiers[i].Text);
			modButtons[i].Visible = key;
			modButtons[i].Invalidate();
		}
		keyList.Visible = key;
		macros.Visible = editable && mode == ModeMacro && CanRunMacro && macros.Items.Count > 0;
		ready.Visible = editable && mode == ModeReady;
		save.Visible = editable;
		save.Enabled = mode == ModeDefault || Target() != null;
		cancel.Text = editable ? "CANCEL" : "CLOSE";
		Ui.Line(Pad, ButtonsTop, Theme.Px(8), editable ? new Control[2] { save, cancel } : new Control[1] { cancel });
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
			g.FillRectangle(head, 1, 1, base.Width - 2, Theme.Px(40));
		}
		using (Pen edge = new Pen(Color.FromArgb(90, 90, 90)))
		{
			// 1 px lines through the middle of their pixels: on the pixels' edges each was two pixels of half the colour.
			Theme.Frame(g, edge, base.Width, base.Height);
			g.DrawLine(edge, 1, Theme.Mid(Theme.Px(42)), base.Width - 1, Theme.Mid(Theme.Px(42)));
		}
		using (Pen x = new Pen(Color.Silver, Theme.Px(1.6f)))
		{
			g.DrawLine(x, base.Width - Theme.Px(28), Theme.Px(14), base.Width - Theme.Px(16), Theme.Px(26));
			g.DrawLine(x, base.Width - Theme.Px(16), Theme.Px(14), base.Width - Theme.Px(28), Theme.Px(26));
		}
		Tx.Center(g, title, Theme.P(10f), Color.Silver, new RectangleF(0f, 0f, base.Width, Theme.Px(42f)));
		if (!editable)
		{
			Tx.Wrap(g, "This button is handled by the mouse itself, so LiteSynapse can't change it.", Theme.P(10f), Color.Silver, new RectangleF(Pad, Theme.Px(60f), base.Width - 2 * Pad, Theme.Px(80f)));
			return;
		}
		int top = (macros.Visible || ready.Visible) ? (BodyTop + Theme.Px(38)) : (BodyTop + Theme.Px(4));
		bool warn = mode == ModeMacro && ProtectedGame();
		Tx.Wrap(g, Note(), Theme.P(9.5f), warn ? Theme.Amber : Color.Silver, new RectangleF(Pad, top, base.Width - 2 * Pad, ButtonsTop - top - Theme.Px(4)));
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		if (e.Y < Theme.Px(42) && e.X > base.Width - Theme.Px(40))
		{
			Close();
		}
	}
}
