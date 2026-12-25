// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Input;
using Kopru.Core.Localization;

namespace Kopru.App.ViewModels;

public sealed class PsShortcutChoice(PsShortcutRow row, DsButton button) : ViewModelBase
{
	public DsButton Button => button;
	public bool IsAvailable => row.Available(Button);
	internal void Refresh() => OnPropertyChanged(nameof(IsAvailable));
	public string Label => (Button == DsButton.None ? "" : "ø + ") + Text.ButtonName(Button);
}

public sealed class PsShortcutRow(ShortcutsViewModel owner, ShortcutAction action) : ViewModelBase
{
	public ShortcutAction Action => action;
	public string Label => action switch
	{
		ShortcutAction.PreviousProfile => Text.PsBindingPrevious(),
		ShortcutAction.NextProfile => Text.PsBindingNext(),
		ShortcutAction.HapticsUp => Text.PsBindingUp(),
		ShortcutAction.HapticsDown => Text.PsBindingDown(),
		ShortcutAction.ToggleDesktopMode => Text.ShortcutDoesDesktop(),
		ShortcutAction.PowerOff => Text.PsBindingPower(),
		_ => throw new InvalidOperationException()
	};

	internal bool Available(DsButton button) => button == DsButton.None ||
		(ButtonCombo.Choosable.Contains(button) && !ShortcutBindings.Actions.Any(other =>
			other != action && owner.Settings.PsBindings.Get(other) == button));

	private IReadOnlyList<PsShortcutChoice>? choices;

	public IReadOnlyList<PsShortcutChoice> Choices => choices ??= ButtonCombo.Choosable.Prepend(DsButton.None)
		.Select(button => new PsShortcutChoice(this, button)).ToArray();

	public PsShortcutChoice? Selected
	{
		get => Choices.FirstOrDefault(c => c.Button == owner.Settings.PsBindings.Get(action));
		set
		{
			if (value != null && Available(value.Button))
			{
				owner.Settings.PsBindings = owner.Settings.PsBindings.With(action, value.Button);
			}
		}
	}

	internal void Refresh()
	{
		foreach (var choice in Choices) choice.Refresh();
		OnPropertyChanged(nameof(Selected));
	}
}
