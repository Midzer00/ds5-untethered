// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Collections.Concurrent;
using Avalonia.Headless.XUnit;
using Kopru.App.Services;
using Kopru.App.ViewModels;
using Kopru.Core.Bridge;
using Kopru.Core.Hid;
using Kopru.Core.Localization;
using Kopru.Core.Protocol;
using Kopru.Core.Setup;
using Kopru.Core.Virtual;

namespace Kopru.App.Tests;

internal sealed class TestLink : IHidLink
{
	public const string BtPath = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_test";

	private readonly BlockingCollection<byte[]> inputs = [];
	private readonly CancellationTokenSource closed = new();

	public HidDevice Device { get; } = new(BtPath, 0x054C, 0x0CE6, 78, 547, 64);
	public ConcurrentQueue<byte[]> Writes { get; } = new();

	public void Feed(byte status)
	{
		byte[] report = new byte[78];
		report[0] = 0x31;
		report[2 + BatteryStatus.StatusOffset] = status;
		BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(74), Crc.Compute(Crc.InputSeed, report.AsSpan(0, 74)));
		inputs.Add(report);
	}

	public int Read(Span<byte> buffer)
	{
		try
		{
			byte[] next = inputs.Take(closed.Token);
			next.CopyTo(buffer);
			return next.Length;
		}
		catch (OperationCanceledException)
		{
			throw new IOException("closed");
		}
	}

	public void Write(ReadOnlySpan<byte> report) => Writes.Enqueue(report.ToArray());
	public byte[] GetFeature(byte reportId) => new byte[64];
	public void CancelRead() => closed.Cancel();
	public void Dispose() => closed.Cancel();
}

internal sealed class TestControllers : IControllerSource, IControllerFinder
{
	public ConcurrentQueue<IHidLink> Links { get; } = new();
	public List<HidDevice> Paired { get; } = [];
	public IHidLink? TryOpen() => Links.TryDequeue(out IHidLink? l) ? l : null;
	public IReadOnlyList<HidDevice> Find() => Paired;
}

internal sealed class TestIdentity(bool present) : IIdentitySource
{
	private static readonly byte[] DeviceDescriptor = [18, 1, 0x00, 0x02, 0, 0, 0, 64, 0x4C, 0x05, 0xE6, 0x0C, 0x00, 0x01, 1, 2, 0, 1];
	private static readonly byte[] Configuration =
	[
		9, 2, 59, 0, 3, 1, 0, 0xC0, 0xFA,
		9, 4, 0, 0, 0, 1, 1, 0, 0,
		9, 4, 1, 1, 1, 1, 2, 0, 0,
		7, 5, 0x01, 9, 0x88, 0x01, 4,
		9, 4, 3, 0, 2, 3, 0, 0, 0,
		9, 0x21, 0x11, 0x01, 0, 1, 0x22, 0x08, 0x00,
		7, 5, 0x84, 3, 64, 0, 6,
	];

	public DeviceIdentity? Load() => present
		? DeviceIdentity.Create(DeviceDescriptor, Configuration, [0x05, 0x01, 0x09, 0x05, 0xA1, 0x01, 0xC0, 0x00],
			new Dictionary<int, string> { [1] = "S", [2] = "D" }, new Dictionary<byte, byte[]> { [0x05] = [0x05, 1, 2, 3] })
		: null;
}

internal sealed class TestAttacher : IUsbIpAttacher
{
	public Task<int> AttachAsync(int tcpPort, string busId, CancellationToken cancel) => Task.FromResult(1);
	public Task DetachAsync(int port) => Task.CompletedTask;
}

internal sealed class TestHiding(bool installed = true) : IHidingService
{
	public List<string> Calls { get; } = [];
	public List<string> BeginDevices { get; } = [];
	public bool IsInstalled => installed;
	public TaskCompletionSource? HoldBegin { get; set; }
	public Task RecoverAsync() => Log("recover");
	public async Task BeginAsync(IEnumerable<string>? deviceInstanceIds = null)
	{
		if (HoldBegin is { } hold)
		{
			await hold.Task;
		}
		lock (Calls)
		{
			BeginDevices.Clear();
			if (deviceInstanceIds != null)
			{
				BeginDevices.AddRange(deviceInstanceIds);
			}
			Calls.Add("begin");
		}
	}
	public Task HideAsync(string instanceId) => Log("hide " + instanceId);
	public int FailUsbHides { get; set; }
	public async Task<bool> HideUsbAsync(string instanceId)
	{
		await Log("hide usb " + instanceId);
		if (FailUsbHides > 0)
		{
			FailUsbHides--;
			throw new Kopru.Core.Hiding.HidHideException("boom-secret-detail");
		}
		return true;
	}
	public Task UnhideUsbAsync(string instanceId) => Log("unhide usb " + instanceId);
	public Task RestoreAsync() => Log("restore");
	public Task RegisterAppEarlyAsync() => Log("register early");
	public Task ReleaseAppEarlyAsync() => Log("release early");
	public List<string> PreHideDevices { get; } = [];
	public TaskCompletionSource? PreHideEntered { get; set; }
	public TaskCompletionSource? HoldPreHide { get; set; }
	public async Task PreHideStandbyAsync(IEnumerable<string> deviceInstanceIds)
	{
		PreHideEntered?.TrySetResult();
		if (HoldPreHide is { } hold)
		{
			await hold.Task;
		}
		lock (Calls)
		{
			PreHideDevices.Clear();
			PreHideDevices.AddRange(deviceInstanceIds);
			Calls.Add("prehide");
		}
	}
	public Task ReleaseStandbyAsync() => Log("release standby");

	private Task Log(string call)
	{
		lock (Calls)
		{
			Calls.Add(call);
		}
		return Task.CompletedTask;
	}
}

internal sealed class NoRunner : Kopru.Core.Hiding.ICommandRunner
{
	public Task<Kopru.Core.Hiding.CommandResult> RunAsync(string fileName, string arguments, CancellationToken cancellationToken = default) =>
		Task.FromResult(new Kopru.Core.Hiding.CommandResult(0, string.Empty, string.Empty));
}

internal sealed class TestStartup : IStartupRegistration
{
	public List<bool> Calls { get; } = [];
	public void Set(bool enabled) => Calls.Add(enabled);
}

public class RealServiceTests
{
	private const string BtId = @"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6\test";

	private readonly TestControllers controllers = new();

	private static void WaitUntil(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, 5000), "timed out");

	private RealControllerService Service(TestHiding hiding, bool identity = true) =>
		new(new BridgeHost(controllers, new TestIdentity(identity), new TestAttacher())
		{
			PollInterval = TimeSpan.FromMilliseconds(10),
			MonitorInterval = TimeSpan.FromMilliseconds(10),
			NoInputTimeout = Timeout.InfiniteTimeSpan
		}, hiding, controllers, a => a(), _ => BtId, timers: false);

	[Fact]
	public async Task Start_HidesTheOpenedController_RunsAndReportsBattery_StopRestores()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		TestLink link = new();
		controllers.Links.Enqueue(link);
		Assert.False(service.IsConnected);

		await service.StartBridgeAsync();
		WaitUntil(() => service.IsGameConnected);
		link.Feed(0x17); // charging, 70 %
		WaitUntil(() => service.HasBattery);

		Assert.True(service.IsBridgeRunning);
		Assert.True(service.IsConnected);
		Assert.Equal(ControllerKind.DualSense, service.Kind);
		Assert.Equal(70, service.BatteryPercent);
		Assert.True(service.IsCharging);
		Assert.Equal(["begin", "hide " + BtId], hiding.Calls);
		Assert.Equal(string.Empty, service.Warning);

		await service.StopBridgeAsync();
		Assert.False(service.IsBridgeRunning);
		Assert.False(service.IsGameConnected);
		Assert.Equal("restore", hiding.Calls[^1]);
	}

	[Fact]
	public async Task WithoutHidHide_TheBridgeDoesNotStart_AndSaysWhy()
	{
		TestHiding hiding = new(installed: false);
		using RealControllerService service = Service(hiding);
		var notices = new List<ServiceNoticeKind>();
		service.Notice += (_, n) =>
		{
			lock (notices)
			{
				notices.Add(n.Kind);
			}
		};
		controllers.Links.Enqueue(new TestLink());

		await service.StartBridgeAsync();

		Assert.False(service.IsBridgeRunning);
		Assert.False(service.IsGameConnected);
		Assert.Single(controllers.Links); // the controller was never opened
		Assert.Empty(hiding.Calls);
		Assert.Equal(Text.HidingUnavailable(), service.Warning);
		WaitUntil(() =>
		{
			lock (notices)
			{
				return notices.Contains(ServiceNoticeKind.HidHideMissing);
			}
		});
		await service.ShutdownAsync();
	}

	[Fact]
	public void HidHideInstalledLater_IsUsedWithoutARestart()
	{
		// Nothing is written: the store's file is only touched by hiding calls, and none is made here.
		string ledger = Path.Combine(Path.GetTempPath(), "kopru-hiding-" + Guid.NewGuid().ToString("N"), "ledger.json");
		Kopru.Core.Hiding.HidHideControl? found = null;
		var service = new HidHideHidingService(new Kopru.Core.Hiding.HidHideControl(new NoRunner(), null),
			new Kopru.Core.Hiding.HidingStateStore(ledger), null, () => found ?? new Kopru.Core.Hiding.HidHideControl(new NoRunner(), null));
		Assert.False(service.IsInstalled);
		found = new Kopru.Core.Hiding.HidHideControl(new NoRunner(), @"C:\HidHide\x64\HidHideCLI.exe");
		Assert.True(service.IsInstalled);
		Assert.False(File.Exists(ledger));
	}

	[Fact]
	public async Task MissingIdentity_ShowsTheBridgeError()
	{
		using RealControllerService service = Service(new TestHiding(), identity: false);
		await service.StartBridgeAsync();
		Assert.Equal(Text.BridgeNoCapture(), service.Warning);
		await service.StopBridgeAsync();
	}

	[Fact]
	public void Presence_ComesFromTheListing_WhileStopped()
	{
		using RealControllerService service = Service(new TestHiding());
		int raised = 0;
		service.StateChanged += (_, _) => raised++;
		controllers.Paired.Add(new HidDevice(TestLink.BtPath, 0x054C, HidDevice.DualSenseEdgeProductId, 78, 547, 64));
		service.RefreshPresence();
		Assert.True(service.IsConnected);
		Assert.Equal(ControllerKind.DualSenseEdge, service.Kind);
		Assert.Equal("DualSense Edge", service.DeviceName);
		Assert.False(service.HasBattery);
		Assert.Equal(1, raised);
	}

	[Fact]
	public void HapticsTest_WhileStopped_StreamsHaptics_AndNoControllerWarns()
	{
		using RealControllerService service = Service(new TestHiding());
		service.TestHaptics(HapticSide.Left);
		WaitUntil(() => service.Warning == Text.TestNoController());

		TestLink link = new();
		controllers.Links.Enqueue(link);
		service.TestHaptics(HapticSide.Both);
		WaitUntil(() => link.Writes.Any(w => w[0] == BluetoothReports.HapticsId));
		WaitUntil(() => service.Warning.Length == 0);
	}

	[Fact]
	public void TriggerEffects_FollowTheStrengthSetting()
	{
		Assert.Equal(TriggerEffects.Feedback(2, 8), RealControllerService.TriggerEffect(TriggerTestEffect.Feedback, 100));
		Assert.Equal(TriggerEffects.Feedback(2, 4), RealControllerService.TriggerEffect(TriggerTestEffect.Feedback, 50));
		Assert.Equal(TriggerEffects.Weapon(2, 6, 1), RealControllerService.TriggerEffect(TriggerTestEffect.Weapon, 0));
		Assert.Equal(TriggerEffects.Off(), RealControllerService.TriggerEffect(TriggerTestEffect.Off, 100));
	}

	[Fact]
	public void AdapterResult_WithoutData_IsLocalized()
	{
		AdapterTestResult r = RealControllerService.Describe(null);
		Assert.Null(r.Verdict);
		Assert.StartsWith(Text.AdapterHeadlineNoData(), r.Text);
		Assert.Contains(Text.AdapterAdviceRetry(), r.Text);
	}

	[AvaloniaFact]
	public void Settings_LoadFromStore_SaveDebounced_AndStartupOnlyOnToggle()
	{
		Language? before = Localizer.Chosen;
		try
		{
			var store = new MemorySettingsStore(new AppSettings { GameHapticsLevel = 120, LightbarColour = 0xFF3B3B, StartWithWindows = true, Language = "en" });
			var startup = new TestStartup();
			var fake = new FakeControllerService(animate: false);
			var vm = new MainWindowViewModel(fake, new AppEnvironment(store, startup));

			Assert.Equal(120, vm.Settings.GameHapticsLevel);
			Assert.Equal(120, fake.Settings.GameHapticsLevel);
			Assert.Equal(0xFF3B3Bu, vm.Light.SelectedPreset.Rgb);
			Assert.True(vm.Settings.StartWithWindows);
			Assert.Equal(Language.English, Localizer.Chosen);
			Assert.False(vm.Settings.IsFirstRun);
			Assert.Empty(startup.Calls);
			Assert.Equal(0, store.Saves);

			vm.Settings.RumbleLevel = 50;
			vm.Settings.RumbleLevel = 60;
			Assert.Equal(0, store.Saves);
			Assert.True(SpinWait.SpinUntil(() => store.Saves == 1, 3000));
			Assert.Equal(60, store.Saved!.RumbleLevel);

			vm.Settings.StartWithWindows = false;
			Assert.Equal([false], startup.Calls);
			vm.Settings.SaveNow();
			Assert.False(store.Saved!.StartWithWindows);
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	[Fact]
	public void JsonStore_RoundTrips_AndMissingFileIsFirstRun()
	{
		string dir = Path.Combine(Path.GetTempPath(), "untethered-" + Guid.NewGuid().ToString("N"));
		var store = new JsonSettingsStore(Path.Combine(dir, "settings.json"));
		Assert.Null(store.Load());
		store.Save(new AppSettings { Brightness = 33, Language = "tr" });
		AppSettings loaded = store.Load()!;
		Assert.Equal(33, loaded.Brightness);
		Assert.Equal("tr", loaded.Language);
		Directory.Delete(dir, true);
	}

	internal sealed class Probes(bool drivers, bool restart = false) : IInstallRegistry, IBluetoothRadio, IControllerFinder, IRestartProbe
	{
		// What Windows reports about a pending restart (changed by tests between checks).
		public bool Restart { get; set; } = restart;
		public (string? Version, string? Location)? FindProgram(string displayNamePrefix) => drivers ? ("1.0", @"C:\x") : null;
		public bool ServiceExists(string serviceName) => drivers;
		public bool FileExists(string path) => drivers;
		public RadioState Query() => RadioState.On;
		public IReadOnlyList<HidDevice> Find() => [new HidDevice(TestLink.BtPath, 0x054C, 0x0CE6, 78, 547, 64)];
		public bool? IsRestartPending() => Restart;
	}

	internal sealed class Links : IUrlLauncher
	{
		public List<string> Opened { get; } = [];
		public void Open(string target) => Opened.Add(target);
	}

	[AvaloniaFact]
	public async Task SetupWizard_OpensOnFirstRun_RunsActions_AndCloses()
	{
		var links = new Links();
		var probes = new Probes(drivers: false);
		var vm = new MainWindowViewModel(new FakeControllerService(animate: false),
			new AppEnvironment(new MemorySettingsStore(), new TestStartup(), () => new SetupWizard(new SystemCheck(probes, probes, probes, probes), links)));

		SetupViewModel setup = Assert.IsType<SetupViewModel>(vm.CurrentPage);
		SetupStepItem drivers = setup.Steps.Single(s => s.Id == SetupStepId.Drivers);
		Assert.Equal(StepStatus.Needed, drivers.Status);
		Assert.True(drivers.HasNotes);
		await drivers.Actions[0].Command.ExecuteAsync(null);
		Assert.Equal([SetupLinks.UsbIpReleases], links.Opened);

		SetupStepItem adapter = setup.Steps.Single(s => s.Id == SetupStepId.AdapterTest);
		await adapter.Actions[0].Command.ExecuteAsync(null);
		Assert.Equal(StepStatus.Done, setup.Steps.Single(s => s.Id == SetupStepId.AdapterTest).Status);
		// The result shows inside the adapter step (verdict, values, advice), not as the page's bottom message.
		Assert.True(setup.HasAdapterResult);
		Assert.False(setup.HasMessage);

		setup.CloseCommand.Execute(null);
		Assert.Same(vm.Overview, vm.CurrentPage);
		vm.SettingsPage.RunWizardCommand.Execute(null);
		Assert.IsType<SetupViewModel>(vm.CurrentPage);
		vm.SelectedNav = vm.NavItems[1];
		Assert.Same(vm.SupportedGames, vm.CurrentPage);
	}

	[AvaloniaFact]
	public void SetupWizard_StaysClosed_WhenNothingIsNeeded()
	{
		var probes = new Probes(drivers: true);
		var vm = new MainWindowViewModel(new FakeControllerService(animate: false),
			new AppEnvironment(new MemorySettingsStore(), null, () =>
				new SetupWizard(new SystemCheck(probes, probes, probes, probes), new Links()) { AdapterVerdict = Kopru.Core.Diagnostics.AdapterVerdict.Suitable }));
		Assert.Same(vm.Overview, vm.CurrentPage);
	}

	private sealed class FakeHidHideRunner : Kopru.Core.Hiding.ICommandRunner
	{
		public bool CloakOn;
		public readonly List<string> Devices = [];
		public readonly List<string> Apps = [];
		public readonly List<string> Calls = [];
		public Action<string>? OnCall;

		public Task<Kopru.Core.Hiding.CommandResult> RunAsync(string fileName, string arguments, CancellationToken cancellationToken = default)
		{
			lock (Calls)
			{
				Calls.Add(arguments);
			}
			OnCall?.Invoke(arguments);
			string output = "";
			int space = arguments.IndexOf(' ');
			string command = space < 0 ? arguments : arguments[..space];
			string value = space < 0 ? "" : arguments[(space + 1)..].Trim('"');
			switch (command)
			{
				case "--cloak-state": output = CloakOn ? "--cloak-on\r\n" : "--cloak-off\r\n"; break;
				case "--cloak-on": CloakOn = true; break;
				case "--cloak-off": CloakOn = false; break;
				case "--dev-list": output = string.Concat(Devices.Select(d => $"--dev-hide \"{d}\"\r\n")); break;
				case "--app-list": output = string.Concat(Apps.Select(a => $"--app-reg \"{a}\"\r\n")); break;
				case "--dev-hide": Devices.Add(value); break;
				case "--dev-unhide": Devices.Remove(value); break;
				case "--app-reg": Apps.Add(value); break;
				case "--app-unreg": Apps.Remove(value); break;
			}
			return Task.FromResult(new Kopru.Core.Hiding.CommandResult(0, output, ""));
		}
	}

	private sealed class TrackingSource(Action onTryOpen) : IControllerSource
	{
		public ConcurrentQueue<IHidLink> Links { get; } = new();
		public IHidLink? TryOpen()
		{
			onTryOpen();
			return Links.TryDequeue(out IHidLink? l) ? l : null;
		}
	}

	private static KnownController RememberedBt(string id) =>
		new(id, ControllerModel.DualSense, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

	[Fact]
	public async Task Start_PreHidesRememberedBluetoothController_WhileOffline()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		var settings = new SettingsState(service, new MemorySettingsStore(new AppSettings
		{
			KnownControllers = [RememberedBt(BtId)]
		}));
		Assert.NotNull(settings.KnownControllers.Find(BtId));

		await service.StartBridgeAsync();

		Assert.Equal(["begin"], hiding.Calls);
		Assert.Equal([BtId], hiding.BeginDevices);
		await service.StopBridgeAsync();
	}

	[Fact]
	public async Task Start_PreHideFiltersNonBluetoothAndUsb_AndDeduplicatesCaseInsensitively()
	{
		const string usbHidId = @"HID\VID_054C&PID_0CE6&MI_03\4&DD106E1&0&0000";
		const string usbNodeId = @"USB\VID_054C&PID_0CE6\DPLS00";
		const string otherId = @"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}\test";
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		service.UseKnownControllers(() => [BtId, BtId.ToLowerInvariant(), usbHidId, usbNodeId, otherId]);

		await service.StartBridgeAsync();

		Assert.Equal([BtId], hiding.BeginDevices);
		await service.StopBridgeAsync();
	}

	[Fact]
	public async Task Start_PreHidesPresentBluetoothController_NotYetRemembered()
	{
		const string presentBtPath = @"\\?\HID#{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6#b&present&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
		const string presentBtId = @"HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&0CE6\b&present&0000";
		const string usbPath = @"\\?\HID#VID_054C&PID_0CE6&MI_03#4&dd106e1&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
		TestHiding hiding = new();
		controllers.Paired.Add(new HidDevice(presentBtPath, 0x054C, 0x0CE6, 78, 547, 64));
		controllers.Paired.Add(new HidDevice(usbPath, 0x054C, 0x0CE6, 64, 64, 64));
		using RealControllerService service = new(
			new BridgeHost(controllers, new TestIdentity(true), new TestAttacher())
			{
				PollInterval = TimeSpan.FromMilliseconds(10),
				MonitorInterval = TimeSpan.FromMilliseconds(10),
				NoInputTimeout = Timeout.InfiniteTimeSpan
			}, hiding, controllers, a => a(), d => Kopru.Core.Hid.DeviceInstance.FromInterfacePathText(d.Path), timers: false);
		service.UseKnownControllers(() => [BtId]);

		await service.StartBridgeAsync();

		Assert.Equal([BtId, presentBtId], hiding.BeginDevices);
		await service.StopBridgeAsync();
	}

	[Fact]
	public async Task ForgetController_ExcludesItFromNextPreHide()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		var settings = new SettingsState(service, new MemorySettingsStore(new AppSettings
		{
			KnownControllers = [RememberedBt(BtId)]
		}));

		await service.StartBridgeAsync();
		Assert.Equal([BtId], hiding.BeginDevices);
		await service.StopBridgeAsync();

		Assert.True(settings.ForgetController(BtId));

		await service.StartBridgeAsync();
		Assert.Empty(hiding.BeginDevices);
		await service.StopBridgeAsync();
	}

	[Fact]
	public async Task Start_WithRealHidHideService_HidesBeforeOpen_SkipsDuplicateHide_AndRestoresOnStop()
	{
		string dir = Path.Combine(Path.GetTempPath(), "kopru-prehide-" + Guid.NewGuid().ToString("N"));
		try
		{
			var runner = new FakeHidHideRunner();
			var events = new List<string>();
			runner.OnCall = args =>
			{
				if (args.StartsWith("--app-reg ", StringComparison.Ordinal) ||
					args.StartsWith("--dev-hide ", StringComparison.Ordinal) ||
					args == "--cloak-on")
				{
					lock (events)
					{
						events.Add(args);
					}
				}
			};
			bool openRecorded = false;
			var source = new TrackingSource(() =>
			{
				lock (events)
				{
					if (!openRecorded)
					{
						openRecorded = true;
						events.Add("try-open");
					}
				}
			});
			source.Links.Enqueue(new TestLink());
			var hiding = new HidHideHidingService(
				new Kopru.Core.Hiding.HidHideControl(runner, @"C:\HidHide\x64\HidHideCLI.exe"),
				new Kopru.Core.Hiding.HidingStateStore(Path.Combine(dir, "ledger.json")));
			using RealControllerService service = new(
				new BridgeHost(source, new TestIdentity(true), new TestAttacher())
				{
					PollInterval = TimeSpan.FromMilliseconds(10),
					MonitorInterval = TimeSpan.FromMilliseconds(10),
					NoInputTimeout = Timeout.InfiniteTimeSpan
				}, hiding, controllers, a => a(), _ => BtId, timers: false);
			service.UseKnownControllers(() => [BtId]);

			await service.StartBridgeAsync();
			WaitUntil(() => service.IsGameConnected);

			int appReg = runner.Calls.FindIndex(c => c.StartsWith("--app-reg ", StringComparison.Ordinal));
			int devHide = runner.Calls.IndexOf("--dev-hide " + Kopru.Core.Hiding.HidHideControl.Quote(BtId));
			int cloakOn = runner.Calls.IndexOf("--cloak-on");
			Assert.True(appReg >= 0 && devHide > appReg && cloakOn > devHide);
			Assert.Single(runner.Calls, c => c.StartsWith("--dev-hide ", StringComparison.Ordinal));
			lock (events)
			{
				Assert.Equal(4, events.Count);
				Assert.Equal("try-open", events[3]);
			}

			await service.StopBridgeAsync();

			int cloakOff = runner.Calls.IndexOf("--cloak-off");
			int devUnhide = runner.Calls.IndexOf("--dev-unhide " + Kopru.Core.Hiding.HidHideControl.Quote(BtId));
			Assert.True(cloakOff >= 0 && devUnhide > cloakOff);
			Assert.False(runner.CloakOn);
			Assert.Empty(runner.Devices);
			Assert.Empty(runner.Apps);
		}
		finally
		{
			if (Directory.Exists(dir))
			{
				Directory.Delete(dir, true);
			}
		}
	}

	[Fact]
	public void AutoStart_StandbyPreHidesWhileOffline_AndReleasesWhenDisabled()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		var settings = new SettingsState(service, new MemorySettingsStore(new AppSettings
		{
			AutoStartBridge = true,
			KnownControllers = [RememberedBt(BtId)]
		}));

		settings.AttachAutoStart();
		Assert.Equal(["prehide"], hiding.Calls);
		Assert.Equal([BtId], hiding.PreHideDevices);

		settings.AutoStartBridge = false;
		Assert.Equal(["prehide", "release standby"], hiding.Calls);

		settings.AutoStartBridge = true;
		Assert.Equal(["prehide", "release standby", "prehide"], hiding.Calls);
	}

	[Fact]
	public async Task AutoStart_ManualStopStaysDisarmedWhileOnline_AndReArmsStandbyAfterDisconnect()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);
		var settings = new SettingsState(service, new MemorySettingsStore(new AppSettings
		{
			AutoStartBridge = true,
			KnownControllers = [RememberedBt(BtId)]
		}));
		await service.RefreshHealthAsync();
		settings.AttachAutoStart();
		Assert.Equal(["prehide"], hiding.Calls);

		// Controller powers on -> auto-start hands off to bridge once health sees it as startable.
		controllers.Paired.Add(new HidDevice(TestLink.BtPath, 0x054C, 0x0CE6, 78, 547, 64));
		controllers.Links.Enqueue(new TestLink());
		service.RefreshPresence();
		await service.RefreshHealthAsync();
		WaitUntil(() => service.IsGameConnected);

		// Manual stop while controller stays connected -> stays disarmed (no standby re-hide).
		await service.StopBridgeAsync();
		settings.CheckAutoStart();
		Assert.Equal("restore", hiding.Calls[^1]);
		Assert.Equal(1, hiding.Calls.Count(c => c == "prehide"));

		// Controller disconnects -> auto-start re-arms standby pre-hide.
		controllers.Paired.Clear();
		service.RefreshPresence();
		Assert.False(service.IsConnected);
		Assert.Equal(2, hiding.Calls.Count(c => c == "prehide"));
	}

	[Fact]
	public async Task AutoStart_StandbyWithRealHidHideService_HandsOffWithZeroGapAndRestoresOnStop()
	{
		string dir = Path.Combine(Path.GetTempPath(), "kopru-standby-" + Guid.NewGuid().ToString("N"));
		try
		{
			var runner = new FakeHidHideRunner();
			var hiding = new HidHideHidingService(
				new Kopru.Core.Hiding.HidHideControl(runner, @"C:\HidHide\x64\HidHideCLI.exe"),
				new Kopru.Core.Hiding.HidingStateStore(Path.Combine(dir, "ledger.json")));
			using RealControllerService service = new(
				new BridgeHost(controllers, new TestIdentity(true), new TestAttacher())
				{
					PollInterval = TimeSpan.FromMilliseconds(10),
					MonitorInterval = TimeSpan.FromMilliseconds(10),
					NoInputTimeout = Timeout.InfiniteTimeSpan
				}, hiding, controllers, a => a(), _ => BtId, timers: false);
			var settings = new SettingsState(service, new MemorySettingsStore(new AppSettings
			{
				AutoStartBridge = true,
				KnownControllers = [RememberedBt(BtId)]
			}));
			await service.RefreshHealthAsync();
			settings.AttachAutoStart();

			Assert.True(runner.CloakOn);
			Assert.Equal([BtId], runner.Devices);
			Assert.Single(runner.Apps);
			int callsBeforeConnect = runner.Calls.Count;

			controllers.Paired.Add(new HidDevice(TestLink.BtPath, 0x054C, 0x0CE6, 78, 547, 64));
			controllers.Links.Enqueue(new TestLink());
			service.RefreshPresence();
			await service.RefreshHealthAsync();
			WaitUntil(() => service.IsGameConnected);

			string[] handoffCalls = runner.Calls.Skip(callsBeforeConnect).ToArray();
			Assert.DoesNotContain(handoffCalls, c =>
				c.StartsWith("--dev-hide", StringComparison.Ordinal) || c.StartsWith("--dev-unhide", StringComparison.Ordinal) ||
				c.StartsWith("--cloak-on", StringComparison.Ordinal) || c.StartsWith("--cloak-off", StringComparison.Ordinal) ||
				c.StartsWith("--app-reg", StringComparison.Ordinal) || c.StartsWith("--app-unreg", StringComparison.Ordinal));
			Assert.True(runner.CloakOn);
			Assert.Equal([BtId], runner.Devices);

			await service.StopBridgeAsync();
			Assert.False(runner.CloakOn);
			Assert.Empty(runner.Devices);
			Assert.Single(runner.Apps); // Early app registration stays until shutdown.

			await service.ShutdownAsync();
			Assert.Empty(runner.Apps);
		}
		finally
		{
			if (Directory.Exists(dir))
			{
				Directory.Delete(dir, true);
			}
		}
	}

	[Fact]
	public async Task StandbyHiding_RequestedBeforeKnownControllers_RetriesOnceRegistered()
	{
		TestHiding hiding = new();
		using RealControllerService service = Service(hiding);

		await service.SetStandbyHidingAsync(true);
		Assert.Empty(hiding.Calls);

		service.UseKnownControllers(() => [BtId]);
		Assert.Equal(["prehide"], hiding.Calls);
		Assert.Equal([BtId], hiding.PreHideDevices);
	}

	[Fact]
	public async Task AutoStart_FailedStart_ReleasesStandbyHiding()
	{
		var fake = new FakeControllerService(ControllerKind.None, animate: false)
		{
			StartOverride = () => Task.FromException(new InvalidOperationException("boom"))
		};
		var settings = new SettingsState(fake, new MemorySettingsStore(new AppSettings { AutoStartBridge = true }));

		settings.AttachAutoStart();
		Assert.Equal([true], fake.StandbyCalls);

		fake.IsConnected = true;
		fake.RaiseStateChanged();
		WaitUntil(() =>
		{
			lock (fake.StandbyCalls)
			{
				return fake.StandbyCalls.Count >= 2;
			}
		});
		Assert.Equal([true, false], fake.StandbyCalls);
		Assert.False(fake.IsBridgeRunning);
		await Task.CompletedTask;
	}

	[Fact]
	public async Task Shutdown_WaitsForInFlightStandbyPreHide_AndStopsHidingAfterIt()
	{
		TestHiding hiding = new()
		{
			PreHideEntered = new(TaskCreationOptions.RunContinuationsAsynchronously),
			HoldPreHide = new(TaskCreationOptions.RunContinuationsAsynchronously)
		};
		using RealControllerService service = Service(hiding);
		service.UseKnownControllers(() => [BtId]);

		Task preHide = service.SetStandbyHidingAsync(true);
		await hiding.PreHideEntered.Task;

		Task shutdown = service.ShutdownAsync();
		await Task.Delay(50);
		Assert.False(shutdown.IsCompleted);

		hiding.HoldPreHide.SetResult();
		await Task.WhenAll(preHide, shutdown);

		Assert.Equal(["prehide", "restore", "release early"], hiding.Calls);

		await service.SetStandbyHidingAsync(true);
		Assert.Equal(["prehide", "restore", "release early"], hiding.Calls);
	}
}
