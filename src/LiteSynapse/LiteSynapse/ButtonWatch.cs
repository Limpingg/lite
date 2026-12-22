using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace LiteSynapse;

// FIND A BUTTON while it runs. The mouse's keys come from the engine, which can tell the Naga from the keyboard. The
// window gets the same keys as ordinary typing, so until Stop every key is kept from it: Space or Enter from the mouse
// would press something.
internal sealed class ButtonWatch : IMessageFilter
{
	private const int KeyFirst = 0x100;

	private const int KeyLast = 0x109;

	private const int MiddleDown = 0x207;

	private const int MiddleDoubleClick = 0x209;

	private readonly InputEngine engine;

	private readonly Timer limit = new Timer { Interval = 10000 };

	// Runs an action on the window's thread.
	private readonly Action<Action> post;

	private readonly HashSet<(int Sc, bool Ext)> down = new HashSet<(int, bool)>();

	private bool stopped;

	// The keys held when the first came up: one press sends its modifiers and its key together.
	public Action<IReadOnlySet<(int Sc, bool Ext)>> Pressed;

	public Action MiddleClicked;

	public Action Cancelled;

	public Action TimedOut;

	public ButtonWatch(InputEngine engine, Action<Action> post)
	{
		this.engine = engine;
		this.post = post;
		limit.Tick += (object _, EventArgs _) => TimedOut();
	}

	public void Start()
	{
		Application.AddMessageFilter(this);
		engine.Watching = (int sc, bool ext, bool up) => post(() => Key(sc, ext, up));
		limit.Start();
	}

	public void Stop()
	{
		stopped = true;
		limit.Dispose();
		engine.Watching = null;
		Application.RemoveMessageFilter(this);
	}

	private void Key(int sc, bool ext, bool up)
	{
		// Windows wraps some keys (arrows, Print Screen) in a Shift that was never pressed.
		if (stopped || (ext && (sc == 0x2A || sc == 0x36)))
		{
			return;
		}
		if (!up)
		{
			down.Add((sc, ext));
		}
		else if (down.Count > 0)
		{
			Pressed(down);
		}
	}

	public bool PreFilterMessage(ref Message m)
	{
		if (m.Msg is >= MiddleDown and <= MiddleDoubleClick)
		{
			if (m.Msg == MiddleDown)
			{
				MiddleClicked();
			}
			return true;
		}
		if (m.Msg is < KeyFirst or > KeyLast)
		{
			return false;
		}
		if (m.Msg == KeyFirst && m.WParam == (nint)Keys.Escape)
		{
			// Posted, so an Esc that came from a mouse button is in down by then and is not a cancel.
			post(() =>
			{
				if (!stopped && down.Count == 0)
				{
					Cancelled();
				}
			});
		}
		return true;
	}
}
