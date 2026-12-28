// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Bridge;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// Clearing and refreshing the Overview's power-off result across disconnect, reconnect, multi-controller and language changes.
public sealed class OverviewPowerOffTests
{
	private static (MainWindowViewModel Vm, FakeControllerService Fake) NewViewModel()
	{
		var fake = new FakeControllerService(ControllerKind.DualSense, animate: false);
		var vm = new MainWindowViewModel(fake, new AppEnvironment());
		vm.Sticks.StopPreview();
		return (vm, fake);
	}

	private static ControllerEntry Pad(string id, int slot) =>
		new(id, slot, $"DualSense {slot}", IsEdge: false, HasBattery: true, BatteryPercent: 80, IsCharging: false, BridgeState.Stopped);

	[AvaloniaFact]
	public async Task PowerOffDone_ClearsAfterDisconnectAndReconnect()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();

		await vm.Overview.PowerOffCommand.ExecuteAsync(null);
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		fake.IsConnected = true;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
	}

	[AvaloniaFact]
	public async Task PowerOffDone_WhenDisconnectFiresDuringPowerOff_StaysUntilReconnect()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();
		fake.PowerOffGate = new TaskCompletionSource<bool>();

		Task powerOff = vm.Overview.PowerOffCommand.ExecuteAsync(null);
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffRunning(), vm.Overview.PowerOffResult);

		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.Equal(Text.PowerOffRunning(), vm.Overview.PowerOffResult);

		fake.PowerOffGate.SetResult(true);
		await powerOff;
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		fake.IsConnected = true;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
	}

	[AvaloniaFact]
	public async Task PowerOffDone_WhenDisconnectAndReconnectHappenDuringPowerOff_ClearsOnCompletion()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();
		fake.PowerOffGate = new TaskCompletionSource<bool>();

		Task powerOff = vm.Overview.PowerOffCommand.ExecuteAsync(null);

		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();

		fake.IsConnected = true;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();

		fake.PowerOffGate.SetResult(true);
		await powerOff;
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
	}

	[AvaloniaFact]
	public async Task PowerOffDone_IsNotClearedByStrayStateChangedBeforeDisconnect()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();

		await vm.Overview.PowerOffCommand.ExecuteAsync(null);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		for (int i = 0; i < 3; i++)
		{
			fake.RaiseStateChanged();
			Dispatcher.UIThread.RunJobs();
			Assert.True(vm.Overview.HasPowerOffResult);
			Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);
		}
	}

	[AvaloniaFact]
	public async Task PowerOffDone_MultiController_ClearsWhenTargetDisconnectsAndReconnects()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();
		ControllerEntry padA = Pad("pad-a", 1);
		ControllerEntry padB = Pad("pad-b", 2);
		fake.ControllerList.AddRange([padA, padB]);
		fake.SelectedId = padA.Id;
		fake.IsConnected = true;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();

		await vm.Overview.PowerOffCommand.ExecuteAsync(null);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		// Target disconnects while the second controller remains connected.
		fake.ControllerList.RemoveAll(c => c.Id == padA.Id);
		fake.SelectedId = padB.Id;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffDone(), vm.Overview.PowerOffResult);

		// First controller reconnects: clears the stale message.
		fake.ControllerList.Insert(0, padA);
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
	}

	[AvaloniaFact]
	public async Task PowerOffFailed_ClearsWhenControllerDisconnects()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();
		fake.PowerOffSucceeds = false;

		await vm.Overview.PowerOffCommand.ExecuteAsync(null);
		Assert.True(vm.Overview.HasPowerOffResult);
		Assert.Equal(Text.PowerOffFailed(), vm.Overview.PowerOffResult);

		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.Equal(Text.PowerOffFailed(), vm.Overview.PowerOffResult);

		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();
		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
	}

	[AvaloniaFact]
	public async Task PowerOffFailed_WhenControllerDisconnectedDuringPowerOff_ClearsWithoutFlashingFailed()
	{
		(MainWindowViewModel vm, FakeControllerService fake) = NewViewModel();
		fake.PowerOffGate = new TaskCompletionSource<bool>();
		List<string> observed = [];
		vm.Overview.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName is nameof(OverviewViewModel.PowerOffResult) or "" or null)
			{
				observed.Add(vm.Overview.PowerOffResult);
			}
		};

		Task powerOff = vm.Overview.PowerOffCommand.ExecuteAsync(null);
		fake.IsConnected = false;
		fake.RaiseStateChanged();
		Dispatcher.UIThread.RunJobs();

		fake.PowerOffGate.SetResult(false);
		await powerOff;
		Dispatcher.UIThread.RunJobs();

		Assert.False(vm.Overview.HasPowerOffResult);
		Assert.Equal(string.Empty, vm.Overview.PowerOffResult);
		Assert.DoesNotContain(Text.PowerOffFailed(), observed);
	}

	[AvaloniaFact]
	public async Task PowerOffDone_UpdatesTextWhenLanguageChanges()
	{
		Language? before = Localizer.Chosen;
		try
		{
			Localizer.Chosen = Language.English;
			(MainWindowViewModel vm, _) = NewViewModel();
			await vm.Overview.PowerOffCommand.ExecuteAsync(null);
			Dispatcher.UIThread.RunJobs();
			Assert.Equal(Text.PowerOffDone(Language.English), vm.Overview.PowerOffResult);

			Localizer.Chosen = Language.Turkish;
			Dispatcher.UIThread.RunJobs();
			Assert.True(vm.Overview.HasPowerOffResult);
			Assert.Equal(Text.PowerOffDone(Language.Turkish), vm.Overview.PowerOffResult);
			Assert.NotEqual(Text.PowerOffDone(Language.English), vm.Overview.PowerOffResult);
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}
}
