using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace LiteSynapse;

// The small dialogs the macro page uses to get input from the user: capture one key, pick a mouse button, or
// record a sequence of key and mouse events with their timing. All three draw in the app's dark style.
//
// Recording here is done with a focused window that reads WinForms key and mouse events: no global hook, so it
// only ever sees what the user does inside the recorder, never anything else on the PC.
internal static class MacroCapture
{
	// A key, as a dialog with a KeyCapture box. False when cancelled.
	public static bool AskKey(IWin32Window owner, out int vk, out bool ext)
	{
		vk = 0;
		ext = false;
		Form dlg = Dialog("Add a key", Theme.Px(380), Theme.Px(260));
		Label help = new SmoothLabel
		{
			Text = "Press the key to add. It is added as a press and a release.",
			AutoSize = false,
			Location = new Point(Theme.Px(24), Theme.Px(54)),
			Size = new Size(Theme.Px(332), Theme.Px(40)),
			ForeColor = Theme.Dim,
			BackColor = Color.Transparent,
			Font = Theme.P(9.5f, (FontStyle)0)
		};
		KeyCapture cap = new KeyCapture
		{
			Location = new Point(Theme.Px(24), Theme.Px(100)),
			Width = Theme.Px(332)
		};
		DarkCombo keys = cap.KeyList();
		keys.Bounds = new Rectangle(Theme.Px(24), Theme.Px(154), Theme.Px(332), Theme.Px(30));
		PillButton ok = Button("ADD", 0, 0, primary: true);
		PillButton cancel = Button("CANCEL", 0, 0);
		Ui.Line(Theme.Px(356) - ok.Width - cancel.Width - Theme.Px(8), Theme.Px(206), Theme.Px(8), ok, cancel);
		((Control)ok).Enabled = false;
		cap.Captured += () => { ((Control)ok).Enabled = cap.Vk != 0; };
		int capturedVk = 0;
		bool capturedExt = false;
		((Control)ok).Click += (object _, EventArgs _) => { capturedVk = cap.Vk; capturedExt = cap.Ext; dlg.DialogResult = (DialogResult)1; };
		((Control)cancel).Click += (object _, EventArgs _) => { dlg.DialogResult = (DialogResult)2; };
		((Control)dlg).Controls.Add((Control)(object)help);
		((Control)dlg).Controls.Add((Control)(object)cap);
		dlg.Controls.Add(keys);
		((Control)dlg).Controls.Add((Control)(object)ok);
		((Control)dlg).Controls.Add((Control)(object)cancel);
		dlg.Shown += (object _, EventArgs _) => cap.Focus();
		bool done = (int)dlg.ShowDialog(owner) == 1 && capturedVk != 0;
		dlg.Dispose();
		vk = capturedVk;
		ext = capturedExt;
		return done;
	}

	// A mouse button (1 left ... 5 forward), as a dialog of buttons. False when cancelled.
	public static bool AskMouse(IWin32Window owner, out int button)
	{
		button = 0;
		Form dlg = Dialog("Add a mouse button", Theme.Px(360), Theme.Px(300));
		int[] picked = new int[1];
		(int Button, string Text)[] choices = new (int, string)[5]
		{
			(MacroEdit.MouseLeft, "Left click"),
			(MacroEdit.MouseRight, "Right click"),
			(MacroEdit.MouseMiddle, "Middle click"),
			(MacroEdit.MouseBack, "Back (X1)"),
			(MacroEdit.MouseForward, "Forward (X2)")
		};
		int y = 54;
		foreach ((int b, string text) in choices)
		{
			PillButton pb = Button(text, Theme.Px(24), Theme.Px(y));
			((Control)pb).Width = Theme.Px(312);
			int bb = b;
			((Control)pb).Click += (object _, EventArgs _) => { picked[0] = bb; dlg.DialogResult = (DialogResult)1; };
			((Control)dlg).Controls.Add((Control)(object)pb);
			y += 44;
		}
		bool done = (int)dlg.ShowDialog(owner) == 1 && picked[0] != 0;
		dlg.Dispose();
		button = picked[0];
		return done;
	}

	// What to do with a recording when the macro already has steps: Yes = add it to the end, No = replace them, Cancel =
	// discard it.
	public static DialogResult AskRecording(IWin32Window owner, string macro)
	{
		using Form dlg = Dialog("Recording done", Theme.Px(360), Theme.Px(210));
		dlg.Controls.Add(new SmoothLabel
		{
			Text = "\"" + macro + "\" already has steps.",
			AutoSize = false,
			AutoEllipsis = true,
			Location = new Point(Theme.Px(24), Theme.Px(24)),
			Size = new Size(Theme.Px(312), Theme.Px(24)),
			ForeColor = Theme.Dim,
			BackColor = Color.Transparent,
			Font = Theme.P(9.5f, (FontStyle)0)
		});
		(DialogResult Answer, string Text)[] choices = new (DialogResult, string)[3]
		{
			(DialogResult.Yes, "Add to the end"),
			(DialogResult.No, "Replace the steps"),
			(DialogResult.Cancel, "Discard recording")
		};
		int y = 64;
		foreach ((DialogResult answer, string text) in choices)
		{
			PillButton b = Button(text, Theme.Px(24), Theme.Px(y));
			b.Width = Theme.Px(312);
			b.Click += (object _, EventArgs _) => dlg.DialogResult = answer;
			dlg.Controls.Add(b);
			y += 44;
		}
		return dlg.ShowDialog(owner);
	}

	// Records key and mouse events in a focused window. Returns the events (empty/null when cancelled) and how the
	// caller should treat the timing (delays + fixedMs), chosen with the radio buttons.
	public static List<MacroEdit.Recorded> Record(IWin32Window owner, out string delays, out int fixedMs)
	{
		delays = MacroEdit.DelaysRecorded;
		fixedMs = 20;
		List<MacroEdit.Recorded> events = new List<MacroEdit.Recorded>();
		Stopwatch clock = new Stopwatch();

		DarkDialog dlg = Dialog("Record a macro", Theme.Px(460), Theme.Px(440));
		// Esc is a key to record here.
		dlg.EscCloses = false;

		RecordArea area = new RecordArea
		{
			Location = new Point(Theme.Px(24), Theme.Px(54)),
			Size = new Size(Theme.Px(412), Theme.Px(150)),
			Text = "Press keys and mouse buttons here.\nThey are recorded in order.\n\nHold Esc for a second to leave this box."
		};
		Label count = new SmoothLabel
		{
			Location = new Point(Theme.Px(24), Theme.Px(210)),
			Size = new Size(Theme.Px(412), Theme.Px(24)),
			Text = "0 events",
			ForeColor = Theme.Green,
			Font = Theme.P(10f, (FontStyle)1),
			BackColor = Color.Transparent
		};
		// Keys that are down now: a held key repeats, and only its first press counts.
		HashSet<int> held = new HashSet<int>();
		long escAt = 0L;
		PillButton done = null;

		void Start()
		{
			if (!clock.IsRunning)
			{
				clock.Start();
			}
		}
		void AddKey(int vk, bool down)
		{
			// Map the generic Shift/Ctrl/Alt to a specific side the way the hook does.
			int mapped = vk switch { 16 => 160, 17 => 162, 18 => 164, _ => vk };
			if (down ? !held.Add(mapped) : !held.Remove(mapped))
			{
				return;
			}
			Start();
			events.Add(new MacroEdit.Recorded(mapped, Keys2.IsExt(mapped), 0, down, clock.ElapsedMilliseconds));
			count.Text = events.Count + " events";
		}
		void AddMouse(MouseButtons b, bool down)
		{
			int button = b switch
			{
				MouseButtons.Left => MacroEdit.MouseLeft,
				MouseButtons.Right => MacroEdit.MouseRight,
				MouseButtons.Middle => MacroEdit.MouseMiddle,
				MouseButtons.XButton1 => MacroEdit.MouseBack,
				MouseButtons.XButton2 => MacroEdit.MouseForward,
				_ => 0
			};
			if (button == 0)
			{
				return;
			}
			Start();
			events.Add(new MacroEdit.Recorded(0, false, button, down, clock.ElapsedMilliseconds));
			count.Text = events.Count + " events";
		}

		area.KeyDown += (object _, KeyEventArgs e) =>
		{
			e.Handled = true;
			e.SuppressKeyPress = true;
			if (e.KeyCode == Keys.Escape)
			{
				if (!held.Contains((int)Keys.Escape))
				{
					escAt = Environment.TickCount64;
				}
				else if (Environment.TickCount64 - escAt >= 900)
				{
					// The way out for someone without a mouse: that Esc is not part of the macro.
					events.RemoveAt(events.FindLastIndex((MacroEdit.Recorded r) => r.Vk == (int)Keys.Escape));
					held.Remove((int)Keys.Escape);
					count.Text = events.Count + " events";
					((Control)done).Focus();
					return;
				}
			}
			AddKey((int)e.KeyCode, down: true);
		};
		area.KeyUp += (object _, KeyEventArgs e) => { AddKey((int)e.KeyCode, down: false); e.Handled = true; };
		area.LostFocus += (object _, EventArgs _) =>
		{
			// Released outside the box: without this the macro would hold the key down.
			foreach (int vk in new List<int>(held))
			{
				AddKey(vk, down: false);
			}
		};
		area.MouseDown += (object _, MouseEventArgs e) => { ((Control)area).Focus(); AddMouse(e.Button, down: true); };
		area.MouseUp += (object _, MouseEventArgs e) => AddMouse(e.Button, down: false);

		// Timing choice.
		Label tLbl = new SmoothLabel { Text = "Timing:", Location = new Point(Theme.Px(24), Theme.Px(244)), AutoSize = true, ForeColor = Theme.Text, Font = Theme.P(10f, (FontStyle)1), BackColor = Color.Transparent };
		RadioButton rRec = Radio("Keep the real timing", Theme.Px(24), Theme.Px(272), true);
		RadioButton rNone = Radio("No waits (all at once)", Theme.Px(24), Theme.Px(300), false);
		RadioButton rFix = Radio("Fixed 20 ms between steps", Theme.Px(24), Theme.Px(328), false);
		((Control)dlg).Controls.Add((Control)(object)tLbl);
		((Control)dlg).Controls.Add((Control)(object)rRec);
		((Control)dlg).Controls.Add((Control)(object)rNone);
		((Control)dlg).Controls.Add((Control)(object)rFix);

		// Laid out without overlap inside the ~436px usable width: CLEAR left, then DONE and CANCEL right-aligned.
		PillButton clear = Button("CLEAR", Theme.Px(24), Theme.Px(368));
		PillButton cancel = Button("CANCEL", 0, Theme.Px(368));
		done = Button("DONE", 0, Theme.Px(368), primary: true);
		((Control)cancel).Left = Theme.Px(436) - ((Control)cancel).Width;
		((Control)done).Left = ((Control)cancel).Left - ((Control)done).Width - Theme.Px(8);
		((Control)clear).Click += (object _, EventArgs _) => { events.Clear(); held.Clear(); clock.Reset(); count.Text = "0 events"; ((Control)area).Focus(); };
		((Control)done).Click += (object _, EventArgs _) => { dlg.DialogResult = (DialogResult)1; };
		((Control)cancel).Click += (object _, EventArgs _) => { dlg.DialogResult = (DialogResult)2; };

		((Control)dlg).Controls.Add((Control)(object)area);
		((Control)dlg).Controls.Add((Control)(object)count);
		((Control)dlg).Controls.Add((Control)(object)clear);
		((Control)dlg).Controls.Add((Control)(object)done);
		((Control)dlg).Controls.Add((Control)(object)cancel);
		dlg.Shown += (object _, EventArgs _) => ((Control)area).Focus();

		bool ok = (int)dlg.ShowDialog(owner) == 1;
		delays = rNone.Checked ? MacroEdit.DelaysNone : rFix.Checked ? MacroEdit.DelaysFixed : MacroEdit.DelaysRecorded;
		fixedMs = 20;
		dlg.Dispose();
		return ok ? events : null;
	}

	// ---- Shared dark dialog pieces --------------------------------------------------------------------------

	private sealed class DarkDialog : Form
	{
		public bool EscCloses = true;

		protected override bool ProcessDialogKey(Keys keyData)
		{
			if (EscCloses && keyData == Keys.Escape)
			{
				DialogResult = DialogResult.Cancel;
				return true;
			}
			return base.ProcessDialogKey(keyData);
		}
	}

	// The recording box. It takes every key, Tab and the arrows included.
	private sealed class RecordArea : Control
	{
		public RecordArea()
		{
			DoubleBuffered = true;
			TabStop = true;
			SetStyle(ControlStyles.Selectable, value: true);
		}

		protected override bool IsInputKey(Keys keyData)
		{
			return true;
		}

		protected override void OnGotFocus(EventArgs e)
		{
			base.OnGotFocus(e);
			Invalidate();
		}

		protected override void OnLostFocus(EventArgs e)
		{
			base.OnLostFocus(e);
			Invalidate();
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			Theme.Type(e.Graphics);
			e.Graphics.Clear(Color.FromArgb(18, 18, 18));
			using (Pen p = new Pen(Focused ? Theme.Green : Theme.Edge))
			{
				e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
			}
			TextRenderer.DrawText(e.Graphics, Text, Theme.P(10f, FontStyle.Regular), ClientRectangle, Theme.Dim,
				TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
		}
	}

	private static DarkDialog Dialog(string title, int w, int h)
	{
		DarkDialog f = new DarkDialog
		{
			Text = title,
			ClientSize = new Size(w, h),
			StartPosition = (FormStartPosition)4,
			BackColor = Theme.Bg,
			ForeColor = Theme.Text,
			FormBorderStyle = (FormBorderStyle)3,
			MaximizeBox = false,
			MinimizeBox = false,
			ShowInTaskbar = false,
			Font = Theme.F(10f, (FontStyle)0)
		};
		Ui.DarkTitleBar(f);
		return f;
	}

	private static PillButton Button(string text, int x, int y, bool primary = false)
	{
		PillButton b = new PillButton { Primary = primary };
		((Control)b).Text = text;
		((Control)b).Location = new Point(x, y);
		((Control)b).Width = Math.Max(Theme.Px(76), TextRenderer.MeasureText(text, Theme.F(9.5f, (FontStyle)1)).Width + Theme.Px(28));
		((Control)b).Height = Theme.Px(34);
		return b;
	}

	private static RadioButton Radio(string text, int x, int y, bool on)
	{
		return new SmoothRadio
		{
			Text = text,
			Location = new Point(x, y),
			AutoSize = true,
			Checked = on,
			ForeColor = Theme.Text,
			BackColor = Color.Transparent,
			Font = Theme.P(9.5f, (FontStyle)0)
		};
	}
}
