// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Input;

namespace Kopru.App.Tests;

public sealed class PsBindingPickerTests
{
	[AvaloniaFact]
	public void Pickers_ReleaseAButtonAndResetWithoutChangingOtherRows()
	{
		var (vm, _) = SettingsFitTests.FullCase("en");
		var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
		try
		{
			window.Show();
			vm.Overview.Quick.EditShortcutsCommand.Execute(null);
			FitCheck.Settle(window);
			var pickers = window.GetVisualDescendants().OfType<ComboBox>()
				.Where(c => c.DataContext is PsShortcutRow)
				.ToDictionary(c => ((PsShortcutRow)c.DataContext!).Action);
			Assert.Equal(6, pickers.Count);
			var power = pickers[ShortcutAction.PowerOff];
			var next = pickers[ShortcutAction.NextProfile];
			Assert.Equal(DsButton.Triangle, Assert.IsType<PsShortcutChoice>(power.SelectedItem).Button);
			next.SetCurrentValue(ComboBox.SelectedItemProperty, next.Items[0]);
			FitCheck.Settle(window);
			Assert.Equal(DsButton.None, vm.Settings.PsBindings.NextProfile);
			Assert.Equal(DsButton.None, Assert.IsType<PsShortcutChoice>(next.SelectedItem).Button);
			Assert.True(power.Items.Cast<PsShortcutChoice>().Single(c => c.Button == DsButton.DpadRight).IsAvailable);
			power.SetCurrentValue(ComboBox.SelectedItemProperty, power.Items.Cast<PsShortcutChoice>().Single(c => c.Button == DsButton.DpadRight));
			FitCheck.Settle(window);
			Assert.Equal(new ShortcutBindings { NextProfile = DsButton.None, PowerOff = DsButton.DpadRight }, vm.Settings.PsBindings);
			vm.Settings.ShortcutsPanel.ResetBindingsCommand.Execute(null);
			FitCheck.Settle(window);
			Assert.Equal(DsButton.Triangle, Assert.IsType<PsShortcutChoice>(power.SelectedItem).Button);
			Assert.Equal(DsButton.DpadRight, Assert.IsType<PsShortcutChoice>(next.SelectedItem).Button);
			vm.Settings.ShortcutsEnabled = false;
			FitCheck.Settle(window);
			Assert.False(power.IsEffectivelyEnabled);
			var switches = window.GetVisualDescendants().OfType<ToggleSwitch>().ToList();
			var open = switches.Single(t => t.Name == "OpenAppSwitch");
			var games = switches.Single(t => t.Name == "InGamesSwitch");
			Assert.True(open.IsEffectivelyEnabled);
			Assert.True(games.IsEffectivelyEnabled);
			games.SetCurrentValue(ToggleSwitch.IsCheckedProperty, false);
			Assert.False(vm.Settings.PsOpensAppInGames);
			open.SetCurrentValue(ToggleSwitch.IsCheckedProperty, false);
			FitCheck.Settle(window);
			Assert.False(games.IsEffectivelyEnabled);
			open.SetCurrentValue(ToggleSwitch.IsCheckedProperty, true);
			FitCheck.Settle(window);
			Assert.True(games.IsEffectivelyEnabled);
			Assert.False(vm.Settings.ShortcutsEnabled);
			Assert.True(window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "HoldPowerOffSwitch").IsEffectivelyEnabled);
		}
		finally
		{
			window.Close();
		}
	}
	[AvaloniaFact]
	public void ShortcutsLayout()
	{
		var errors = new List<string>();
		foreach (var (_, code) in FitCheck.ShippedLanguages())
		{
			var (vm, _) = SettingsFitTests.FullCase(code);
			foreach (var (width, height) in FitCheck.Matrix)
			{
				var window = new MainWindow { DataContext = vm, Width = width, Height = height };
				window.Show();
				vm.Overview.Quick.EditShortcutsCommand.Execute(null);
				FitCheck.Settle(window);
				errors.AddRange(SettingsFitTests.Check(window).Select(e => $"{code} {width} {e}"));
				window.Close();
			}
		}
		Assert.True(errors.Count == 0, string.Join("\n",errors));
	}
}
