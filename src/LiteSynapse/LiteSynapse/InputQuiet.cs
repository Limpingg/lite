using System;

namespace LiteSynapse;

// Keeps work on the mouse away from the user's hand. Device worker only; it never sees or changes an input event.
//  - A slot switch changes what every button sends. A button held across it lets go as something else: a key that
//    stays down, or a click that is lost (clicking a game's window switches the slot while the click is still held).
//  - A profile write is about thirty commands to the mouse, which can make a moving pointer hitch.
internal sealed class InputQuiet
{
	public const int StepMs = 10;

	// Longer than any click. Somebody who walks into a game holding a key gets the right buttons after this.
	public const int MaxHeldMs = 1000;

	// Input this recent means the hand is moving.
	public const int IdleMs = 150;

	// All the pauses of one write together: it must finish, or the next game start has to do it.
	public const int MaxPauseMs = 2000;

	private readonly Func<bool> held;

	private readonly Func<int> idleMs;

	private readonly Action<int> sleep;

	// held: any button or key is down. idleMs: time since the last input of any kind.
	public InputQuiet(Func<bool> held, Func<int> idleMs, Action<int> sleep)
	{
		this.held = held;
		this.idleMs = idleMs;
		this.sleep = sleep;
	}

	// Waits until nothing is held, at most maxMs. Returns the time waited.
	public int WaitReleased(int maxMs = MaxHeldMs)
	{
		int waited = 0;
		while (waited < maxMs && held())
		{
			sleep(StepMs);
			waited += StepMs;
		}
		return waited;
	}

	// For one write: wraps its 'abort' question, asked before every command, so that it also pauses while the mouse is
	// in use. hurry: no pausing now (a game is waiting for this profile, or LiteSynapse is closing).
	public Func<bool> Paced(Func<bool> abort, Func<bool> hurry)
	{
		int left = MaxPauseMs;
		return () =>
		{
			while (left > 0 && !hurry() && idleMs() < IdleMs)
			{
				sleep(StepMs);
				left -= StepMs;
			}
			return abort != null && abort();
		};
	}
}
