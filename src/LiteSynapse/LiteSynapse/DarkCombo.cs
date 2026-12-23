using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LiteSynapse;

internal class DarkCombo : Control, IShowing
{
	private sealed class OutsideClick : IMessageFilter
	{
		private readonly Func<nint, bool> inside;

		private readonly Action<nint> outsideClick;

		public OutsideClick(Func<nint, bool> inside, Action<nint> outsideClick)
		{
			this.inside = inside;
			this.outsideClick = outsideClick;
		}

		public bool PreFilterMessage(ref Message m)
		{
			bool flag;
			switch (m.Msg)
			{
			case 161:
			case 164:
			case 167:
			case 513:
			case 516:
			case 519:
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag && !inside(m.HWnd))
			{
				outsideClick(m.HWnd);
			}
			else if (m.Msg == 522 && !inside(m.HWnd))
			{
				// The wheel scrolls the page under the open list, which would be left over another row. Not a click on
				// the field, so no window is named.
				outsideClick(IntPtr.Zero);
			}
			return false;
		}
	}

	public readonly List<object> Items = new List<object>();

	private int sel = -1;

	private bool open;

	public bool Inline;

	private ToolStripDropDown drop;

	private ListBox popupList;

	private Panel inlineHost;

	private OutsideClick outside;

	private long closedAt;

	private bool closedOnSelf;

	public int SelectedIndex
	{
		get
		{
			return sel;
		}
		set
		{
			if (sel != value)
			{
				sel = value;
				base.Invalidate();
				ListChanged();
				SelectedIndexChanged?.Invoke();
			}
			else if ((SelectedItem?.ToString() ?? "") != painted)
			{
				// The same place in another list.
				base.Invalidate();
				ListChanged();
			}
		}
	}

	// The selection was changed from outside while the list is open. The list marks the selected name, so it is drawn
	// again; if the names themselves are other ones now, it is closed: it holds them as they were when it opened.
	private void ListChanged()
	{
		ListBox list = popupList;
		if (list == null)
		{
			return;
		}
		bool same = list.Items.Count == Items.Count;
		for (int i = 0; same && i < Items.Count; i++)
		{
			same = Equals(list.Items[i], Items[i]);
		}
		if (same)
		{
			list.Invalidate();
		}
		else if (inlineHost != null)
		{
			CloseInline(onSelf: false);
		}
		else
		{
			drop?.Close();
		}
	}

	// The text on it when it was last drawn.
	private string painted;

	// Items can be filled anew without the control being told: a kept picture of it is used only while the text is the same.
	public string Showing()
	{
		return SelectedItem?.ToString() ?? "";
	}

	public object SelectedItem
	{
		get
		{
			if (sel < 0 || sel >= Items.Count)
			{
				return null;
			}
			return Items[sel];
		}
		set
		{
			int i = Items.IndexOf(value);
			if (i >= 0 || value == null)
			{
				SelectedIndex = i;
			}
			else
			{
				// Not in the list: show nothing selected rather than keep whatever index the old list had,
				// which displayed a different profile as the active one. No event: nothing was chosen.
				sel = -1;
				base.Invalidate();
				ListChanged();
			}
		}
	}

	public bool IsOpen => open;

	internal ListBox TestList => popupList;

	public event Action SelectedIndexChanged;

	public event Action PopupOpened;

	public event Action PopupClosed;

	public DarkCombo()
	{
		base.DoubleBuffered = true;
		base.Cursor = Cursors.Hand;
		base.Height = Theme.Px(30);
		base.Font = Theme.F(10f, (FontStyle)1);
		base.BackColor = Theme.Bg;
		base.TabStop = true;
		SetStyle(ControlStyles.Selectable, value: true);
	}

	protected override bool IsInputKey(Keys keyData)
	{
		switch (keyData)
		{
		case Keys.Down:
		case Keys.Up:
		case Keys.Enter:
		case Keys.Space:
			return true;
		default:
			return base.IsInputKey(keyData);
		}
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		base.OnKeyDown(e);
		// Open the list from the keyboard; once open, the inline list takes focus and handles arrows/Enter/Esc.
		if (!open && base.Enabled && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
		{
			ShowPopup();
			e.Handled = true;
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
		base.Invalidate();
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		Theme.Quality(g);
		g.Clear(base.BackColor);
		// Rounded field, like every other control on the page now.
		using (GraphicsPath r = Theme.Round(Theme.Inside(base.Size, 1f), Theme.Px(6f)))
		{
			using (SolidBrush b = new SolidBrush(base.Enabled ? Color.FromArgb(40, 40, 44) : Color.FromArgb(34, 34, 36)))
			{
				g.FillPath(b, r);
			}
			using Pen p = new Pen((open || (base.Focused && base.Enabled)) ? Theme.Green : Color.FromArgb(78, 78, 84));
			g.DrawPath(p, r);
		}
		painted = SelectedItem?.ToString() ?? "";
		Tx.Left(g, painted, base.Font, base.Enabled ? Theme.Text : Theme.Dim, new RectangleF(Theme.Px(10f), 0f, base.Width - Theme.Px(34), base.Height));
		float ax = base.Width - Theme.Px(18);
		float ay = (float)base.Height / 2f;
		// A thin chevron rather than a filled triangle.
		float dy = open ? -Theme.Px(2.5f) : Theme.Px(2.5f);
		using Pen chev = new Pen(Color.FromArgb(200, 200, 200), Theme.Px(1.6f));
		chev.StartCap = LineCap.Round;
		chev.EndCap = LineCap.Round;
		chev.LineJoin = LineJoin.Round;
		g.DrawLines(chev, new PointF[3]
		{
			new PointF(ax - Theme.Px(4.5f), ay - dy),
			new PointF(ax, ay + dy),
			new PointF(ax + Theme.Px(4.5f), ay - dy)
		});
	}

	protected override void OnMouseClick(MouseEventArgs e)
	{
		if (base.CanFocus)
		{
			Focus();
		}
		if (closedOnSelf && Environment.TickCount64 - closedAt < 600)
		{
			closedOnSelf = false;
			return;
		}
		closedOnSelf = false;
		ShowPopup();
	}

	private ListBox BuildList(int rows, Action<int> pick)
	{
		ListBox list = new ListBox
		{
			BorderStyle = (BorderStyle)0,
			BackColor = Color.Black,
			ForeColor = Theme.Text,
			DrawMode = (DrawMode)1,
			ItemHeight = Theme.Px(25),
			Font = Theme.P(10f, (FontStyle)0),
			Width = base.Width,
			Height = rows * Theme.Px(25) + 2,
			IntegralHeight = false
		};
		foreach (object it in Items)
		{
			list.Items.Add(it);
		}
		list.TopIndex = Math.Max(0, Math.Min(sel - 3, Items.Count - rows));
		int hot = -1;
		list.DrawItem += (object? s, DrawItemEventArgs d) =>
		{
			if (d.Index < 0)
			{
				return;
			}
			Theme.Type(d.Graphics);
			SolidBrush val = new SolidBrush(((hot >= 0) ? (d.Index == hot) : ((d.State & DrawItemState.Selected) != 0)) ? Color.FromArgb(38, 38, 38) : Color.Black);
			try
			{
				d.Graphics.FillRectangle((Brush)(object)val, d.Bounds);
				Tx.Left(d.Graphics, list.Items[d.Index].ToString(), ((Control)list).Font, (d.Index == sel) ? Theme.Green : Theme.Text, new RectangleF(d.Bounds.X + Theme.Px(6), d.Bounds.Y, d.Bounds.Width - Theme.Px(8), d.Bounds.Height));
			}
			finally
			{
				((IDisposable)val)?.Dispose();
			}
		};
		((Control)list).MouseMove += (object? s, MouseEventArgs m) =>
		{
			int num = list.IndexFromPoint(m.Location);
			if (num != hot)
			{
				int old = hot;
				hot = num;
				if (old < 0 || num < 0 || old >= list.Items.Count)
				{
					((Control)list).Invalidate();
				}
				else
				{
					// Only the two rows that change: redrawing them all can flicker.
					((Control)list).Invalidate(list.GetItemRectangle(old));
					((Control)list).Invalidate(list.GetItemRectangle(num));
				}
			}
		};
		((Control)list).KeyDown += (object? s, KeyEventArgs k) =>
		{
			if (hot >= 0)
			{
				hot = -1;
				((Control)list).Invalidate();
			}
		};
		list.MouseClick += (object? s, MouseEventArgs m) =>
		{
			int num = list.IndexFromPoint(m.Location);
			if (num >= 0)
			{
				pick(num);
			}
		};
		return list;
	}

	public void ShowPopup()
	{
		if (Items.Count == 0 || !base.Enabled || open)
		{
			return;
		}
		// Always use the inline list when hosted in a form: a ListBox in a ToolStripDropDown does not reliably
		// take keyboard focus, so the inline path (proven by the tray) is what makes the list arrow-navigable.
		if (base.FindForm() != null)
		{
			ShowInline();
			return;
		}
		ListBox list = BuildList(Math.Min(Items.Count, 9), PickAndClose);
		ToolStripDropDown dd = new ToolStripDropDown
		{
			AutoClose = true,
			Padding = Padding.Empty,
			Margin = Padding.Empty,
			BackColor = Color.Black
		};
		ToolStripControlHost host = new ToolStripControlHost((Control)(object)list)
		{
			Margin = Padding.Empty,
			Padding = Padding.Empty,
			AutoSize = false,
			Size = ((Control)list).Size
		};
		((ToolStrip)dd).Items.Add((ToolStripItem)(object)host);
		dd.Closed += (object? s, ToolStripDropDownClosedEventArgs e) =>
		{
			open = false;
			drop = null;
			popupList = null;
			// A click on this field closed it: the click's mouse-up must not open it again.
			if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && base.ClientRectangle.Contains(base.PointToClient(Cursor.Position)))
			{
				closedOnSelf = true;
				closedAt = Environment.TickCount64;
			}
			base.Invalidate();
			PopupClosed?.Invoke();
			// The popup window, its host and the list go with it, once the click that closed it is handled.
			if (base.IsHandleCreated)
			{
				base.BeginInvoke((Action)dd.Dispose);
			}
		};
		drop = dd;
		popupList = list;
		open = true;
		base.Invalidate();
		PopupOpened?.Invoke();
		dd.Show((Control)(object)this, 0, base.Height);
	}

	private void ShowInline()
	{
		Form form = base.FindForm();
		Point at = ((Control)form).PointToClient(base.Parent.PointToScreen(new Point(base.Left, base.Bottom)));
		int want = Math.Min(Items.Count, 9);
		int below = (form.ClientSize.Height - at.Y - Theme.Px(8)) / Theme.Px(25);
		int above = (at.Y - base.Height - Theme.Px(8)) / Theme.Px(25);
		bool up = below < want && above > below;
		int rows = Math.Max(1, Math.Min(want, up ? above : below));
		if (up)
		{
			// The list is 2 px higher than its rows and has a 1 px edge on each side.
			at.Y -= base.Height + rows * Theme.Px(25) + 4;
		}
		ListBox list = BuildList(rows, (int i) =>
		{
			CloseInline(onSelf: false);
			SelectedIndex = i;
		});
		((Control)list).Dock = (DockStyle)5;
		// Esc and Tab are for the list first: in a dialog Esc would close the dialog, and Tab would leave from the end of
		// the window instead of from this field.
		list.PreviewKeyDown += (object _, PreviewKeyDownEventArgs k) => k.IsInputKey |= k.KeyCode == Keys.Escape || k.KeyCode == Keys.Tab;
		((Control)list).KeyDown += (object? s, KeyEventArgs k) =>
		{
			if ((int)k.KeyCode == 27)
			{
				CloseInline(onSelf: false);
				k.Handled = true;
			}
			else if (k.KeyCode == Keys.Tab)
			{
				CloseInline(onSelf: false);
				form.SelectNextControl(this, !k.Shift, tabStopOnly: true, nested: true, wrap: true);
				k.Handled = true;
			}
			else if ((int)k.KeyCode == 13 && ((ListControl)list).SelectedIndex >= 0)
			{
				int selectedIndex = ((ListControl)list).SelectedIndex;
				CloseInline(onSelf: false);
				SelectedIndex = selectedIndex;
				k.Handled = true;
			}
		};
		Panel host = new Panel
		{
			BackColor = Color.FromArgb(110, 110, 110),
			Padding = new Padding(1),
			Size = new Size(base.Width, ((Control)list).Height + 2),
			Location = at
		};
		host.Controls.Add(list);
		inlineHost = host;
		popupList = list;
		open = true;
		base.Invalidate();
		PopupOpened?.Invoke();
		form.Controls.Add(host);
		host.BringToFront();
		DarkScroll.Apply((Control)(object)list);
		((ListControl)list).SelectedIndex = sel;
		((Control)list).Focus();
		// Once the focus has arrived where it is going: taking the list off the window in the middle of that pulls it back.
		list.LostFocus += (object _, EventArgs _) => list.BeginInvoke(() =>
		{
			if (popupList == list)
			{
				CloseInline(onSelf: false);
			}
		});
		outside = new OutsideClick((nint h) => h == (nint)host.Handle || h == (nint)((Control)list).Handle, (nint h) =>
		{
			CloseInline(h == (nint)base.Handle);
		});
		Application.AddMessageFilter((IMessageFilter)(object)outside);
	}

	public void CloseList()
	{
		CloseInline(onSelf: false);
	}

	private void CloseInline(bool onSelf)
	{
		if (inlineHost != null)
		{
			// Cleared first: moving the focus below can bring us back here.
			Panel host = inlineHost;
			ListBox list = popupList;
			Application.RemoveMessageFilter(outside);
			inlineHost = null;
			popupList = null;
			outside = null;
			open = false;
			// Back to the dropdown, not to whatever comes first in the window.
			if (list.Focused && base.CanFocus)
			{
				Focus();
			}
			((Control)host).Visible = false;
			Control parent = ((Control)host).Parent;
			if (parent != null)
			{
				parent.Controls.Remove((Control)(object)host);
			}
			try
			{
				((Control)host).BeginInvoke((Action)((Component)(object)host).Dispose);
			}
			catch
			{
				((Component)(object)host).Dispose();
			}
			base.Invalidate();
			closedAt = Environment.TickCount64;
			closedOnSelf = onSelf;
			PopupClosed?.Invoke();
		}
	}

	private void PickAndClose(int i)
	{
		ToolStripDropDown val = drop;
		if (val != null)
		{
			val.Close();
		}
		SelectedIndex = i;
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && inlineHost != null)
		{
			Panel host = inlineHost;
			Application.RemoveMessageFilter(outside);
			inlineHost = null;
			popupList = null;
			outside = null;
			open = false;
			host.Dispose();
		}
		base.Dispose(disposing);
	}

	internal void TestPick(int i)
	{
		if (!open)
		{
			SelectedIndex = i;
		}
		else if (inlineHost != null)
		{
			CloseInline(onSelf: false);
			SelectedIndex = i;
		}
		else
		{
			PickAndClose(i);
		}
	}
}
