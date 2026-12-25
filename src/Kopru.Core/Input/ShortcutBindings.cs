// SPDX-License-Identifier: GPL-3.0-or-later
namespace Kopru.Core.Input;

// Immutable so the UI can publish all six bindings together to the input thread.
// DsButton.None disables an action. PS is always the modifier.
public sealed record ShortcutBindings
{
	public static ShortcutBindings Default { get; } = new();
	public static IReadOnlyList<ShortcutAction> Actions { get; } = Array.AsReadOnly(new[]
	{
		ShortcutAction.PreviousProfile, ShortcutAction.NextProfile, ShortcutAction.HapticsUp,
		ShortcutAction.HapticsDown, ShortcutAction.ToggleDesktopMode, ShortcutAction.PowerOff
	});

	public DsButton PreviousProfile { get; init; } = DsButton.DpadLeft;
	public DsButton NextProfile { get; init; } = DsButton.DpadRight;
	public DsButton HapticsUp { get; init; } = DsButton.DpadUp;
	public DsButton HapticsDown { get; init; } = DsButton.DpadDown;
	public DsButton ToggleDesktopMode { get; init; } = DsButton.Options;
	public DsButton PowerOff { get; init; } = DsButton.Triangle;

	public DsButton Get(ShortcutAction action) => action switch
	{
		ShortcutAction.PreviousProfile => PreviousProfile,
		ShortcutAction.NextProfile => NextProfile,
		ShortcutAction.HapticsUp => HapticsUp,
		ShortcutAction.HapticsDown => HapticsDown,
		ShortcutAction.ToggleDesktopMode => ToggleDesktopMode,
		ShortcutAction.PowerOff => PowerOff,
		_ => throw new ArgumentOutOfRangeException(nameof(action))
	};

	public ShortcutBindings With(ShortcutAction action, DsButton button) => action switch
	{
		ShortcutAction.PreviousProfile => this with { PreviousProfile = button },
		ShortcutAction.NextProfile => this with { NextProfile = button },
		ShortcutAction.HapticsUp => this with { HapticsUp = button },
		ShortcutAction.HapticsDown => this with { HapticsDown = button },
		ShortcutAction.ToggleDesktopMode => this with { ToggleDesktopMode = button },
		ShortcutAction.PowerOff => this with { PowerOff = button },
		_ => throw new ArgumentOutOfRangeException(nameof(action))
	};

	// Old or hand-edited settings: never execute two actions for one button.
	public ShortcutBindings Validated()
	{
		PadButtons used = PadButtons.None;
		var result = this;
		foreach (var action in Actions)
		{
			DsButton button = Get(action);
			if (button == DsButton.None) continue;
			PadButtons bit = ButtonCombo.BitOf(button);
			if (bit == PadButtons.None || (used & bit) != 0)
			{
				result = result.With(action, DsButton.None);
			}
			used |= bit;
		}
		return result;
	}
}
