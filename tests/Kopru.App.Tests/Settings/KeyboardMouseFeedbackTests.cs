// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.App.Views;

namespace Kopru.App.Tests;

public class KeyboardMouseFeedbackTests
{
	[Fact]
	public void MouseFiltersJitterButKeepsSlowMotionAndClicks()
	{
		KeyboardMouseFeedback.MouseMotion mouse = new();
		Assert.False(mouse.Active(0, false, 1, 0, 1));
		Assert.False(mouse.Active(0, false, -1, 0, 2));
		Assert.False(mouse.Active(0, false, 2, 0, 3));
		Assert.False(mouse.Active(0, false, 1, 0, 100));
		Assert.False(mouse.Active(0, false, 1, 0, 102));
		Assert.True(mouse.Active(0, false, 1, 0, 104));
		Assert.True(mouse.Active(1, false, 0, 0, 105));
		Assert.False(mouse.Active(2, false, 0, 0, 106));
		Assert.True(mouse.Active(0x400, false, 0, 0, 107));
		Assert.False(mouse.Active(0, true, 200, 100, 108));
		Assert.False(mouse.Active(0, true, 200, 100, 109));
		Assert.True(mouse.Active(0, true, 204, 100, 110));
	}

	[AvaloniaFact]
	public void HapticsSwitchIsOptInAndSaved()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = SettingsFitTests.FullCase("en");
		var window = new MainWindow { DataContext = vm, Width = 1152, Height = 700 };
		window.Show();
		vm.OpenSettingsAt(SettingsViewModel.HapticsTab);
		FitCheck.Settle(window);
		ToggleSwitch toggle = window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "KeyboardMouseFeedbackSwitch");
		Assert.False(toggle.IsChecked);
		toggle.IsChecked = true;
		Assert.True(vm.Settings.PauseFeedbackOnKeyboardMouse);
		Assert.True(vm.Settings.ToAppSettings().PauseFeedbackOnKeyboardMouse);
		window.Close();
		fake.Dispose();
	}
}
