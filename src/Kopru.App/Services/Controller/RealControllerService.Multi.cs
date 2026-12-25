// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Bridge;
using Kopru.Core.Diagnostics;
using Kopru.Core.Hid;
using Kopru.Core.Hiding;
using Kopru.Core.Localization;

namespace Kopru.App.Services;

// One controller of several (IControllerService.Controllers): its id (device instance id), player slot 1-4, name,
// battery and bridge state. HasOwnProfile: it runs its own profile instead of the global settings.
// Address: the controller's own Bluetooth address (0x09) once its host read it, else null. Link: how its Bluetooth link
// feels while its bridge runs (LinkQualityMonitor), else null.
public sealed record ControllerEntry(string Id, int Slot, string Name, bool IsEdge, bool HasBattery, double BatteryPercent, bool IsCharging,
	BridgeState State, bool HasOwnProfile = false, ulong? Address = null, Kopru.Core.Diagnostics.LinkQualityReading? Link = null);

// Several controllers: BridgeManager runs one host per controller; the existing host is slot 1. The single-controller
// members describe the selected controller; settings go to every controller (or its own profile when it has one).
public sealed partial class RealControllerService
{
	public static readonly TimeSpan ControllerScanInterval = TimeSpan.FromSeconds(2);

	private readonly Dictionary<string, ControllerSettings> controllerSettings = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<int, ControllerSettings?> slotProfiles = [];
	private BridgeManager? multi;
	private int selectedSlot = 1;

	// Adds the other controllers; the game mode controller should use the manager as its bridge (see App).
	public RealControllerService UseManager(BridgeManager manager, bool watch = true)
	{
		multi = manager;
		for (int slotNumber = 2; slotNumber <= BridgeManager.MaxControllers; slotNumber++)
		{
			int s = slotNumber;
			BridgeHost other = manager.Host(s);
			other.StatusUpdated += status => OnHostStatus(s, status, other.HeadphonesPlugged, other.MicrophonePlugged);
			other.InputSink = host.InputSink;
			other.PadTypeChanged += type => RaiseNotice(new ServiceNotice(ServiceNoticeKind.PadTypeChanged, type.ToString()));
			other.XboxSeriesFailed += Games.ReportXboxSeriesFailed;
			other.XboxSeriesStarted += Games.ReportXboxSeriesStarted;
			other.ControllerOpened = HideOtherAsync;
			other.RawInput += body => OnHostRawInput(s, body);
			other.Shortcuts.Triggered += action =>
			{
				Kopru.Core.Diagnostics.AppLog.Write($"shortcut: {action} (slot {s})");
				RaiseShortcut(s, action);
			};
			WireHost(other);
			other.MicButtonPressed += () => OnMicButton(s);
			other.PoweredOff += (ok, idle) =>
			{
				if (ok && idle)
				{
					RaiseNotice(new ServiceNotice(ServiceNoticeKind.PoweredOffIdle));
				}
			};
		}
		manager.ControllerIgnored += _ => RaiseNotice(new ServiceNotice(ServiceNoticeKind.ControllerIgnored));
		manager.ControllersChanged += () =>
		{
			ApplyOthers();
			Raise();
		};
		ApplyOthers();
		if (watch)
		{
			if (presenceTimer != null)
			{
				// The presence tick (every ControllerScanInterval) drives the manager's look, so both use one listing.
				driveManager = true;
				_ = manager.RefreshAsync();
			}
			else
			{
				manager.StartWatching(ControllerScanInterval);
			}
		}
		return this;
	}

	private volatile bool driveManager;

	public BridgeManager? Manager => multi;

	// The slot the pages show: the chosen one while its controller is here, else slot 1.
	public int SelectedSlot
	{
		get
		{
			BridgeManager? m = multi;
			int s = selectedSlot;
			return m == null || s == 1 || !m.Controllers.Any(c => c.Slot == s) ? 1 : s;
		}
	}

	internal BridgeHost Selected => multi?.Host(SelectedSlot) ?? host;

	private HidDevice? SelectedDevice
	{
		get
		{
			BridgeManager? m = multi;
			int s = SelectedSlot;
			if (m == null)
			{
				return host.Device ?? present;
			}
			IReadOnlyList<ControllerSlot> list = m.Controllers;
			HidDevice? listed = list.FirstOrDefault(c => c.Slot == s)?.Device;
			// Nothing bound yet: a paired controller over Bluetooth, else (wired mode) a remembered one on the cable alone.
			return s == 1 ? host.Device ?? listed ?? (list.Count == 0 ? present ?? Volatile.Read(ref cableOnlyPad) : null) : m.Host(s).Device ?? listed;
		}
	}

	public IReadOnlyList<ControllerEntry> Controllers => multi?.Controllers.Select(Entry).ToList() ?? [];

	public ControllerEntry? SelectedController
	{
		get
		{
			int s = SelectedSlot;
			return Controllers.FirstOrDefault(c => c.Slot == s);
		}
	}

	public void SelectController(string id)
	{
		if (multi?.SlotOf(id) is int s && s != selectedSlot)
		{
			selectedSlot = s;
			lock (rawInput)
			{
				rawInputAt = 0;
			}
			Raise();
		}
	}

	// Unchanged settings (the same profile pushed again) do nothing: no apply, no StateChanged.
	public void SetControllerProfile(string id, ControllerSettings? value)
	{
		lock (controllerSettings)
		{
			controllerSettings.TryGetValue(id, out ControllerSettings? before);
			if (before == value)
			{
				return;
			}
			if (value == null)
			{
				controllerSettings.Remove(id);
			}
			else
			{
				controllerSettings[id] = value;
			}
		}
		ApplyOthers();
		Raise();
	}

	// The controller's mic button: the settings decide what it does for that controller (SettingsState.PressMicButton).
	private void OnMicButton(int slotNumber) => RaiseShortcut(slotNumber, Kopru.Core.Input.ShortcutAction.MicButton);

	// The host of a player slot (slot 1 without a manager).
	private BridgeHost HostOf(int slotNumber) => multi?.Host(slotNumber) ?? host;

	private readonly Dictionary<string, ControllerMic> controllerMics = new(StringComparer.OrdinalIgnoreCase);

	public void SetControllerMic(string id, ControllerMic? mic)
	{
		lock (controllerMics)
		{
			controllerMics.TryGetValue(id, out ControllerMic before);
			bool had = controllerMics.ContainsKey(id);
			if (had == (mic != null) && (mic == null || before == mic.Value))
			{
				return;
			}
			if (mic == null)
			{
				controllerMics.Remove(id);
			}
			else
			{
				controllerMics[id] = mic.Value;
			}
		}
		if (settingsApplied && OwnSettings(1) == null)
		{
			AppliersFor(host).Mic.Post(MicFor(1, settings.Mic));
		}
		ApplyOthers();
	}

	// A slot's microphone: the given settings with that controller's own mute or turned-off state on top (the mute LED
	// follows it, since it lights from IsLive).
	private MicSettings MicFor(int slotNumber, MicSettings mic)
	{
		if (multi?.BoundId(slotNumber) is not { } id)
		{
			return mic;
		}
		ControllerMic own;
		lock (controllerMics)
		{
			if (!controllerMics.TryGetValue(id, out own))
			{
				return mic;
			}
		}
		return own == ControllerMic.Off ? mic with { Enabled = false, Muted = false } : mic with { Muted = mic.Enabled };
	}

	// Mouse mode drives the mouse with one controller only (ControllerSettings.DesktopSlot): the one that turned it on, or
	// slot 1 when the app did; when no controller is in that slot, the lowest slot with a controller. The others stay game
	// pads.
	private bool DrivesMouse(ControllerSettings value, int slotNumber) => value.DesktopModeOn && MouseSlot(value) == slotNumber;

	private int MouseSlot(ControllerSettings value)
	{
		BridgeManager? m = multi;
		if (m == null)
		{
			return 1;
		}
		// The controllers here now: a slot stays bound to its controller after that one leaves.
		IReadOnlyList<ControllerSlot> list = m.Controllers;
		return list.Count == 0 || list.Any(c => c.Slot == value.DesktopSlot) ? value.DesktopSlot : list.Min(c => c.Slot);
	}

	// The Windows playback and recording devices for the pickers and the mic button (set by the app; null in tests).
	public Kopru.Core.Audio.AudioDevices? AudioDevices { get; set; }

	public Kopru.Core.Audio.IAppAudioSessions? AppAudioSessions { get; set; }

	// The player slot whose virtual pad sits on that virtual hub port, or null.
	public int? SlotOfAudioPort(int port)
	{
		if (host.VirtualPort == port)
		{
			return 1;
		}
		BridgeManager? m = multi;
		if (m != null)
		{
			for (int s = 2; s <= BridgeManager.MaxControllers; s++)
			{
				if (m.Host(s).VirtualPort == port)
				{
					return s;
				}
			}
		}
		return null;
	}

	// Speaker, mic and light workers of one host (see LatestValueWorker).
	private sealed class HostAppliers(BridgeHost target)
	{
		public LatestValueWorker<SpeakerSettings> Speaker { get; } = new(target.ApplySpeaker);
		public LatestValueWorker<MicSettings> Mic { get; } = new(target.ApplyMic);
		public LatestValueWorker<LightSettings> Light { get; } = new(target.ApplyLight);

		public Task Idle => Task.WhenAll(Speaker.Idle, Mic.Idle, Light.Idle);
	}

	private readonly Dictionary<BridgeHost, HostAppliers> appliers = [];

	private HostAppliers AppliersFor(BridgeHost target)
	{
		lock (appliers)
		{
			if (!appliers.TryGetValue(target, out HostAppliers? a))
			{
				a = new HostAppliers(target);
				appliers[target] = a;
			}
			return a;
		}
	}

	// Completes when every speaker, mic and light change posted so far reached its host (tests).
	public Task SettleAppliesAsync()
	{
		lock (appliers)
		{
			return Task.WhenAll(appliers.Values.Select(a => a.Idle));
		}
	}

	// How many speaker / mic changes reached a host (tests).
	public (int Speaker, int Mic) AudioApplies(BridgeHost target)
	{
		HostAppliers a = AppliersFor(target);
		return (a.Speaker.Applied, a.Mic.Applied);
	}

	// The own profile of the controller bound to a slot, or null (global settings).
	private ControllerSettings? OwnSettings(int slotNumber)
	{
		if (multi?.BoundId(slotNumber) is not { } id)
		{
			return null;
		}
		lock (controllerSettings)
		{
			return controllerSettings.TryGetValue(id, out ControllerSettings? own) ? own : null;
		}
	}

	private ControllerEntry Entry(ControllerSlot c)
	{
		BridgeStatus s = c.Host.Status;
		bool own;
		lock (controllerSettings)
		{
			own = controllerSettings.ContainsKey(c.Id);
		}
		ulong? address = c.Host.Details is { Address: { } a } && !PairingInfo.IsVirtual(a) ? a : null;
		return new ControllerEntry(c.Id, c.Slot, c.Device.IsEdge ? "DualSense Edge" : "DualSense", c.Device.IsEdge, s.Battery is { LevelKnown: true },
			s.Battery is { LevelKnown: true } b ? b.Percent : 0, s.Battery?.State is ChargeState.Charging, s.State, own, address, s.Link);
	}

	// The weak link warning of one controller was shown.
	public void AcknowledgeLinkWarning(string id)
	{
		if (multi?.Controllers.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) is { } c)
		{
			c.Host.AcknowledgeLinkWarning();
		}
	}

	// The slots an earlier run saved (controller id to slot), so each controller gets its old slot back.
	public void RememberSlots(IEnumerable<KeyValuePair<string, int>> slots) => multi?.Remember(slots);

	// A controller is in slots 2-4 (the battery is read for those too while the bridge is stopped).
	private bool OthersPresent => multi?.Controllers.Any(c => c.Slot > 1) == true;

	// Reads the battery of every controller in slots 2-4 while the bridge is stopped (each host reads its own one).
	// True when any reading came in.
	private async Task<bool> ProbeOthersAsync()
	{
		if (multi is not { } m)
		{
			return false;
		}
		bool any = false;
		foreach (ControllerSlot c in m.Controllers.Where(c => c.Slot > 1))
		{
			any |= await c.Host.ProbeBatteryAsync().ConfigureAwait(false) != null;
		}
		return any;
	}

	// Every connected controller for the diagnostics zip (controller.txt), the selected one marked.
	private IReadOnlyList<ControllerInfo>? ControllerInfos()
	{
		if (multi is not { } m)
		{
			return null;
		}
		int selected = SelectedSlot;
		return [.. m.Controllers.Select(c =>
		{
			BridgeStatus s = c.Host.Status;
			HidDevice device = c.Host.Device ?? c.Device;
			return ControllerInfo.From(device, c.Host.Details) with
			{
				Slot = c.Slot,
				Selected = c.Slot == selected,
				State = s.State.ToString(),
				Battery = s.Battery is { LevelKnown: true } b
					? FormattableString.Invariant($"{b.Percent:F0}%{(b.State is ChargeState.Charging ? " charging" : "")}")
					: null
			};
		})];
	}

	private async Task StartOthersAsync()
	{
		if (multi != null)
		{
			await multi.StartAsync().ConfigureAwait(false);
		}
	}

	private async Task StopOthersAsync(string reason)
	{
		if (multi != null)
		{
			await multi.StopAsync(reason).ConfigureAwait(false);
		}
	}

	// Every slot gets its own profile or the global settings; slot 1's global settings were applied by ApplySettings.
	private void ApplyOthers()
	{
		BridgeManager? m = multi;
		if (m == null)
		{
			return;
		}
		for (int s = 1; s <= BridgeManager.MaxControllers; s++)
		{
			ControllerSettings? own = OwnSettings(s);
			slotProfiles.TryGetValue(s, out ControllerSettings? before);
			if (own != before)
			{
				slotProfiles[s] = own;
				m.SetProfileOverride(s, own?.Game);
			}
			if (s == 1 && own == null)
			{
				// The mouse may move to or from slot 1 when controllers come and go.
				if (settingsApplied)
				{
					host.Desktop.Active = DrivesMouse(settings, 1);
					AppliersFor(host).Mic.Post(MicFor(1, settings.Mic));
				}
				if (before != null)
				{
					ApplyTo(host, settings, 1);
				}
				continue;
			}
			ApplyTo(m.Host(s), own ?? settings, s);
		}
	}

	// Speaker, mic and light go through the host's workers, which skip a value equal to the last one posted.
	private void ApplyTo(BridgeHost target, ControllerSettings value, int slotNumber)
	{
		target.IdleMinutes = value.IdlePowerOffMinutes;
		target.PowerOffWhenIdle = value.PowerOffWhenIdle;
		target.SetPauseHapticsInSilence(value.PauseHapticsReason);
		target.Shortcuts.Bindings = value.PsBindings;
		target.Shortcuts.Enabled = value.ShortcutsEnabled;
		target.Shortcuts.OpenOnTap = value.PsOpensApp;
		target.Shortcuts.HoldPowersOff = value.PsHoldPowersOff;
		target.Desktop.Settings = value.Desktop;
		target.Desktop.Active = DrivesMouse(settings, slotNumber);
		target.Combos.Combos = value.Combos;
		HostAppliers a = AppliersFor(target);
		a.Speaker.Post(value.Speaker);
		a.Mic.Post(MicFor(slotNumber, value.Mic));
		Kopru.Core.Input.InputTransform t = target.InputTransform;
		if (t.Tuning != value.Tuning || t.RemapSettings != value.Remap || t.GyroSettings != value.Gyro)
		{
			target.InputTransform = new Kopru.Core.Input.InputTransform(value.Tuning, value.Remap, value.Gyro);
		}
		a.Light.Post(BridgeManager.LightForSlot(value.Light, slotNumber));
	}

	private void OnHostRawInput(int slotNumber, ReadOnlySpan<byte> body)
	{
		if (slotNumber == SelectedSlot)
		{
			OnRawInput(body);
		}
	}

	// The other controllers are hidden like the first one (the hiding session takes any number).
	private async Task HideOtherAsync(HidDevice device, CancellationToken cancel)
	{
		if (!hiding.IsInstalled || instanceId(device) is not { } id)
		{
			return;
		}
		try
		{
			await hiding.HideAsync(id).ConfigureAwait(false);
		}
		catch (Exception e) when (e is HidHideException or ArgumentException)
		{
			SetHidingWarning(Text.HidingFailed(e.Message));
		}
	}
}
