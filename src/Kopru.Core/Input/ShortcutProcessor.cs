// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Kopru.Core.Input;

// What a controller shortcut asks for.
public enum ShortcutAction
{
	PreviousProfile,
	NextProfile,
	HapticsUp,
	HapticsDown,
	PowerOff,
	ToggleDesktopMode,
	// The controller's mic button (BridgeHostMic, not a PS combo); the app decides what it does (Audio.MicButtonRules).
	MicButton,
	// A single short PS tap with no game in front (TapRoute): bring the app's window to the front.
	OpenApp,
	// A single short PS tap while the app's window is the foreground window: hide it (like closing it).
	HideApp,
	// Two quick touchpad presses while the app's window is in front and Mouse Mode is off (TouchpadDoublePress): turn
	// Mouse Mode on.
	TouchpadDoublePress
}

// Where a single short PS tap (no combo) goes.
public enum PsTapRoute
{
	// Passed on to the game as a short tap (today's behaviour).
	Game,
	// Not passed on; OpenApp is raised.
	OpenApp,
	// Not passed on; HideApp is raised (the app's window is the foreground window).
	HideApp
}

// Where a tap goes and why (the reason is logged: "setting off", "game in front: <exe>", "app in front", ...).
public readonly record struct PsTapDecision(PsTapRoute Route, string Reason);

public static class PsTapRule
{
	// "PS: Open The App" off: always the game. On, with "Also In Games" (inGames) off: a game (or anything full-screen) in
	// front gets the tap as before, and the app is neither shown nor hidden; the app's own window in front is hidden again;
	// otherwise the tap opens the app. With "Also In Games" on: the app's window in front is hidden (checked first: the game
	// in front is only refreshed about once a second), and a game in front no longer keeps the app from opening.
	// gameInFront: the game's (or full-screen program's) exe, null when none.
	public static PsTapDecision Decide(bool opensApp, bool appInFront, string? gameInFront, bool inGames = false) =>
		!opensApp ? new(PsTapRoute.Game, "setting off")
		: inGames && appInFront ? new(PsTapRoute.HideApp, "app in front")
		: gameInFront != null ? (inGames
			? new(PsTapRoute.OpenApp, "game in front, opens anyway: " + gameInFront)
			: new(PsTapRoute.Game, "game in front: " + gameInFront))
		: appInFront ? new(PsTapRoute.HideApp, "app in front")
		: new(PsTapRoute.OpenApp, "no game in front");
}

// PS is the modifier. ShortcutBindings supplies the second buttons. Power off always requires a hold.
// With HoldPowersOff, holding PS alone also works independently of the shortcuts switch.
// - while PS is held it is hidden from the game; released without a combo, it is passed on as a short tap (TapLength),
//   so a plain PS press still reaches the game; a short one (OpenAppMaxHold) asks TapRoute first and may open the app instead;
// - a button used in a combo is hidden until it is released (even after PS is let go).
// Two quick touchpad presses (TouchpadDoublePress) raise TouchpadDoublePress, only while AppInFront and not MouseModeOn
// (and not while PS is held); the presses still reach the game (games use the touchpad).
// Apply is called on the input thread only; Enabled and the Triggered handlers may be touched from any thread.
// Triggered is raised on the input thread: handlers must be short (post the work elsewhere).
//
// Body offsets (public DualSense input report documentation, offsets after the report ID): 7 = buttons[0] (low nibble the D-pad
// hat 0 up .. 7 up-left, 8 none; 0x10 square, 0x80 triangle), 9 = buttons[2] (0x01 PS).
public sealed class ShortcutProcessor
{
	public const int Buttons0 = 7, Buttons1 = 8, Buttons2 = 9;
	public const byte OptionsBit = 0x20;
	public const byte HatMask = 0x0F, HatNone = 0x08, SquareBit = 0x10, TriangleBit = 0x80, PsBit = 0x01, TouchpadBit = 0x02;

	public static readonly TimeSpan PowerOffHold = TimeSpan.FromSeconds(1);
	// PS held alone (HoldPowersOff): longer than the combo, so a slow PS press or a late combo does not turn the controller off.
	public static readonly TimeSpan PsPowerOffHold = TimeSpan.FromSeconds(2);
	public static readonly TimeSpan TapLength = TimeSpan.FromMilliseconds(100);
	// A PS press held longer than this is not a "single tap" for TapRoute: it goes to the game as before.
	public static readonly TimeSpan OpenAppMaxHold = TimeSpan.FromMilliseconds(600);

	private readonly TimeProvider time;
	private volatile bool enabled = true;
	private volatile bool holdPowersOff;
	private volatile bool openOnTap;

	private bool psHeld, comboUsed;
	// No report since Reset yet, and whether PS was already down in the first one (it switched the controller on).
	private bool noReportYet, psFromStart;
	private long tapUntil;
	private bool tapPending;
	private volatile ShortcutBindings bindings = ShortcutBindings.Default;
	private ShortcutBindings active = ShortcutBindings.Default;
	private PadButtons previous, masked, powerButton;
	private long powerSince, psSince;
	private bool combosActive;

	public ShortcutBindings Bindings
	{
		get => bindings;
		set => bindings = value.Validated();
	}

	public ShortcutProcessor(TimeProvider? time = null)
	{
		this.time = time ?? TimeProvider.System;
	}

	// Keep tap routing active even with PS combinations disabled. TapRoute decides whether the game gets it.
	public bool OpenOnTap
	{
		get => openOnTap;
		set => openOnTap = value;
	}

	// Off without HoldPowersOff or OpenOnTap: the input passes unchanged (a combo in progress is dropped).
	public bool Enabled
	{
		get => enabled;
		set => enabled = value;
	}

	// "PS: Hold To Turn Off": holding PS alone for PsPowerOffHold turns the controller off (that press never reaches the game).
	public bool HoldPowersOff
	{
		get => holdPowersOff;
		set => holdPowersOff = value;
	}

	public event Action<ShortcutAction>? Triggered;

	// Asked on the input thread when a single short PS tap ends (keep it cheap); null or a throw: the game gets the tap.
	public Func<PsTapDecision>? TapRoute { get; set; }

	// One line per PS press: its length, where it went and why (input thread; tests replace it).
	public Action<string> Log { get; set; } = Diagnostics.AppLog.Write;

	// Asked on the input thread when the touchpad goes down (keep them cheap): the app's own main window is the foreground
	// window, and Mouse Mode is on. Null (or a throw): not in front / off.
	public Func<bool>? AppInFront { get; set; }
	public Func<bool>? MouseModeOn { get; set; }

	private readonly TouchpadDoublePress doublePress = new();

	private bool psDownWhileOff;
	private long psDownWhileOffSince;

	// Forgets a combo in progress (a new connection). A PS still held from switching the controller on does not count for
	// HoldPowersOff until it was let go once.
	public void Reset()
	{
		noReportYet = true;
		psFromStart = false;
		psHeld = comboUsed = tapPending = false;
		previous = masked = powerButton = PadButtons.None;
		psDownWhileOff = false;
		doublePress.Reset();
	}

	public void Apply(Span<byte> body)
	{
		if (body.Length <= Buttons2)
		{
			return;
		}
		long now = time.GetTimestamp();
		bool ps = (body[Buttons2] & PsBit) != 0;
		bool shortcuts = enabled;
		bool hold = holdPowersOff;
		bool routeTap = shortcuts || openOnTap;
		if (!routeTap && !hold)
		{
			if (psHeld || tapPending || masked != PadButtons.None)
			{
				Reset();
			}
			noReportYet = false;
			doublePress.Reset();
			if (ps && !psDownWhileOff)
			{
				psDownWhileOff = true;
				psDownWhileOffSince = now;
			}
			else if (!ps && psDownWhileOff)
			{
				psDownWhileOff = false;
				LogTap(now - psDownWhileOffSince, "Game", "shortcuts off");
			}
			return;
		}
		psDownWhileOff = false;
		const PadButtons dpad = PadButtons.DpadUp | PadButtons.DpadDown | PadButtons.DpadLeft | PadButtons.DpadRight;
		PadButtons down = InputSnapshot.DecodeButtons(body[Buttons0], body[Buttons1], body[Buttons2]) & ButtonCombo.ChoosableBits;
		masked &= down;
		// Diagonals are not shortcuts. Keep a consumed hat hidden until neutral.
		if ((masked & dpad) != 0) masked |= down & dpad;
		if (((body[Buttons0] & HatMask) & 1) != 0) down &= ~dpad;
		PadButtons pressed = down & ~previous;
		previous = down;

		if (ps && !psHeld)
		{
			// Buttons already down when PS goes down do not count as a combo.
			psHeld = true;
			psFromStart = noReportYet;
			psSince = now;
			comboUsed = false;
			tapPending = false;
			active = bindings;
			combosActive = shortcuts;
			powerButton = PadButtons.None;
		}
		else if (psHeld)
		{
			// Never switch actions partway through a press. Cancel a pending combo on settings changes.
			combosActive &= shortcuts && active == bindings;
			if (combosActive && pressed != PadButtons.None)
			{
				// Keep the legacy PS + Square reservation for untouched default settings.
				if ((pressed & PadButtons.Square) != 0 && active == ShortcutBindings.Default)
				{
					masked |= PadButtons.Square;
					comboUsed = true;
				}
				foreach (ShortcutAction action in ShortcutBindings.Actions)
				{
					PadButtons bit = ButtonCombo.BitOf(active.Get(action));
					if ((pressed & bit) == 0) continue;
					masked |= bit;
					comboUsed = true;
					if (action == ShortcutAction.PowerOff)
					{
						powerButton = bit;
						powerSince = now;
					}
					else
					{
						Triggered?.Invoke(action);
					}
				}
			}
			if (!ps || !combosActive || (down & powerButton) == 0)
			{
				powerButton = PadButtons.None;
			}
			else if (time.GetElapsedTime(powerSince, now) >= PowerOffHold)
			{
				powerButton = PadButtons.None;
				Triggered?.Invoke(ShortcutAction.PowerOff);
			}
			// Even an unassigned button cancels PS-alone power off without swallowing the button.
			if ((hold || !shortcuts) && pressed != PadButtons.None)
			{
				comboUsed = true;
			}
			if (ps && hold && !comboUsed && !psFromStart && time.GetElapsedTime(psSince, now) >= PsPowerOffHold)
			{
				// Counts as a combo: once per press, and the release is not passed on.
				comboUsed = true;
				Triggered?.Invoke(ShortcutAction.PowerOff);
			}
			if (!ps)
			{
				psHeld = false;
				if (comboUsed)
				{
					LogTap(now - psSince, "combo", "modifier used");
				}
				else
				{
					PsTapDecision decision = !routeTap ? new(PsTapRoute.Game, "shortcuts off")
						: time.GetElapsedTime(psSince, now) <= OpenAppMaxHold
						? RouteTap()
						: new(PsTapRoute.Game, $"held too long (over {OpenAppMaxHold.TotalMilliseconds:F0} ms)");
					LogTap(now - psSince, decision.Route.ToString(), decision.Reason);
					if (decision.Route == PsTapRoute.Game)
					{
						tapPending = true;
						tapUntil = now + (long)(TapLength.TotalSeconds * time.TimestampFrequency);
					}
					else if (decision.Route == PsTapRoute.OpenApp)
					{
						Triggered?.Invoke(ShortcutAction.OpenApp);
					}
					else if (decision.Route == PsTapRoute.HideApp)
					{
						Triggered?.Invoke(ShortcutAction.HideApp);
					}
				}
			}
		}
		noReportYet = false;
		bool touchpad = (body[Buttons2] & TouchpadBit) != 0;
		if (!shortcuts)
		{
			doublePress.Reset();
		}
		else if (doublePress.Update(touchpad, now, time.TimestampFrequency, DoublePressAllowed))
		{
			Triggered?.Invoke(ShortcutAction.TouchpadDoublePress);
		}

		if (psHeld)
		{
			body[Buttons2] &= unchecked((byte)~PsBit);
		}
		else if (tapPending)
		{
			if (now < tapUntil)
			{
				body[Buttons2] |= PsBit;
			}
			else
			{
				tapPending = false;
			}
		}
		ComboProcessor.Write(body, masked, PadButtons.None);
	}

	// The touchpad double press counts only with the app's window in front, Mouse Mode off and PS not held.
	private bool DoublePressAllowed()
	{
		try
		{
			return !psHeld && AppInFront?.Invoke() == true && MouseModeOn?.Invoke() != true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	private PsTapDecision RouteTap()
	{
		Func<PsTapDecision>? route = TapRoute;
		if (route == null)
		{
			return new(PsTapRoute.Game, "no route");
		}
		try
		{
			return route();
		}
		catch (Exception e)
		{
			return new(PsTapRoute.Game, "route failed: " + e.GetType().Name);
		}
	}

	private void LogTap(long ticks, string route, string reason)
	{
		double ms = ticks * 1000.0 / time.TimestampFrequency;
		try
		{
			Log(string.Create(CultureInfo.InvariantCulture, $"ps tap: {ms:F0} ms -> {route} ({reason})"));
		}
		catch (Exception)
		{
			// Logging never breaks input.
		}
	}
}
