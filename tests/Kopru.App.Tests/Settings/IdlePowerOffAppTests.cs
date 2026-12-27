// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Controller → Tests & Cable → Power: Idle Time slider and the Turn Off The Controller sub-switch form one group,
// the switch is disabled while the slider is 0, and Notifications uses the matching label. The card is no longer on
// Settings → General.
public sealed class IdlePowerOffAppTests
{
	[AvaloniaFact]
	public void PowerCard_IsOnTheControllerPage_GroupedAndDisabledWhenZero_InBothLanguages()
	{
		foreach (Language language in new[] { Language.English, Language.Turkish })
		{
			Language? before = Localizer.Chosen;
			try
			{
				Localizer.Chosen = language;
				var fake = new FakeControllerService(animate: false);
				var settings = new SettingsState(fake);
				var vm = new ControllerPageViewModel(fake, settings, live: false) { SelectedTab = ControllerPageViewModel.OutputsTab };
				var window = new Window { Content = new ControllerView { DataContext = vm }, Width = 1100, Height = 700 };
				window.Show();
				FitCheck.Settle(window);

				StackPanel group = window.GetVisualDescendants().OfType<StackPanel>().Single(s => s.Name == "IdlePowerGroup");
				Slider slider = group.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "IdleTimeSlider");
				Grid switchRow = group.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "PowerOffWhenIdleRow");
				ToggleSwitch toggle = switchRow.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "PowerOffWhenIdleSwitch");
				Grid keepOnRow = group.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "KeepOnWhileChargingRow");
				ToggleSwitch keepOnToggle = keepOnRow.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "KeepOnWhileChargingSwitch");

				Assert.True(slider.IsEffectivelyVisible);
				Assert.True(toggle.IsEffectivelyVisible);
				Assert.True(keepOnToggle.IsEffectivelyVisible);
				Assert.True(settings.IdleTimerActive);
				Assert.True(switchRow.IsEnabled);
				Assert.True(toggle.IsEffectivelyEnabled);
				// PowerOffWhenIdle starts off: KeepOnWhileCharging is disabled until both are active.
				Assert.False(settings.KeepOnWhileChargingAvailable);
				Assert.False(keepOnRow.IsEnabled);
				Assert.False(keepOnToggle.IsEffectivelyEnabled);

				settings.PowerOffWhenIdle = true;
				FitCheck.Settle(window);
				Assert.True(settings.KeepOnWhileChargingAvailable);
				Assert.True(keepOnRow.IsEnabled);
				Assert.True(keepOnToggle.IsEffectivelyEnabled);

				settings.IdlePowerOffMinutes = 0;
				FitCheck.Settle(window);
				Assert.False(settings.IdleTimerActive);
				Assert.False(switchRow.IsEnabled);
				Assert.False(toggle.IsEffectivelyEnabled);
				Assert.False(settings.KeepOnWhileChargingAvailable);
				Assert.False(keepOnRow.IsEnabled);
				Assert.False(keepOnToggle.IsEffectivelyEnabled);

				settings.IdlePowerOffMinutes = 10;
				FitCheck.Settle(window);
				Assert.True(settings.IdleTimerActive);
				Assert.True(switchRow.IsEnabled);
				Assert.True(toggle.IsEffectivelyEnabled);
				Assert.True(settings.KeepOnWhileChargingAvailable);
				Assert.True(keepOnRow.IsEnabled);
				Assert.True(keepOnToggle.IsEffectivelyEnabled);

				settings.PowerOffWhenIdle = false;
				FitCheck.Settle(window);
				Assert.True(switchRow.IsEnabled);
				Assert.False(settings.KeepOnWhileChargingAvailable);
				Assert.False(keepOnRow.IsEnabled);
				Assert.False(keepOnToggle.IsEffectivelyEnabled);

				// Notifications → Controller label names the idle power-off notification clearly.
				Assert.Equal(language == Language.English ? "Powered Off When Idle" : "Boşta Kapanınca", Text.NotifyPowerOffSetting(language));

				ToggleSwitch autoLowPower = window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "AutoLowPowerSwitch");
				Assert.True(autoLowPower.IsEffectivelyVisible);
				window.Close();

				var settingsVm = new SettingsViewModel(fake, settings) { SelectedTab = SettingsViewModel.GeneralTab };
				var settingsWindow = new Window { Content = new SettingsView { DataContext = settingsVm }, Width = 1100, Height = 700 };
				settingsWindow.Show();
				FitCheck.Settle(settingsWindow);
				Assert.Empty(settingsWindow.GetVisualDescendants().OfType<Slider>().Where(s => s.Name == "IdleTimeSlider"));
				Assert.Empty(settingsWindow.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "PowerPanel"));
				settingsWindow.Close();
			}
			finally
			{
				Localizer.Chosen = before;
			}
		}
	}
}
