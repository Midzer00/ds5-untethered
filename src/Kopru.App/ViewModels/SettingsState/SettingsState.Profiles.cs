// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;
using Kopru.App.Services;
using Kopru.Core.Input;
using Kopru.Core.Lighting;
using Kopru.Core.Localization;
using Kopru.Core.Profiles;

namespace Kopru.App.ViewModels;

// Profiles: the settings below (ProfileValues) are the active profile's; changing one updates that profile. A known game
// with its own profile activates it when it is recognised, any other game (or none) the default profile; a profile chosen
// by hand or with a shortcut stays until the game in front changes. Controller shortcuts are handled here too.
public sealed partial class SettingsState
{
	public const double HapticsStep = 10;
	public const double HapticsMax = 300;

	private ProfileBook _profiles = new();
	private bool _applyingProfile;
	private string? _profileGameKey;
	// The profile the running game resolved to when it was last followed (null: no game).
	private string? _profileGameTarget;
	private ProfilesViewModel? _profilesPanel;
	private ShortcutsViewModel? _shortcutsPanel;

	[ObservableProperty]
	private ShortcutBindings _psBindings = ShortcutBindings.Default;

	// Controller shortcuts with the PS button held.
	[ObservableProperty]
	private bool _shortcutsEnabled = true;

	// "PS: Open The App": a single PS tap with no game in front brings the window up independently of the shortcuts switch.
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PsOpensAppInGamesAvailable))]
	private bool _psOpensApp = true;

	// "Also In Games": the tap opens the window while a game is in front too (only with "PS: Open The App" on).
	[ObservableProperty]
	private bool _psOpensAppInGames = true;

	// "PS: Hold To Turn Off": holding PS alone turns the controller off independently of the shortcuts switch.
	[ObservableProperty]
	private bool _psHoldPowersOff;

	// Whether "Also In Games" can be changed (only the open-app switch is required).
	public bool PsOpensAppInGamesAvailable => PsOpensApp;

	public ProfileBook Profiles => _profiles;

	// How many reachable game keys (catalog, trigger list, user games, or external launcher) use this profile.
	public int ProfileGameCount(string profileId) =>
		_profiles.GameProfiles.Count(entry => entry.Value == profileId && _service.Games.IsKnownOrExternalKey(entry.Key));

	// The profiles and shortcuts groups on the Settings page.
	public ProfilesViewModel ProfilesPanel => _profilesPanel ??= new ProfilesViewModel(this, () => new GamePanelViewModel(this, () => _service.Games.ActiveGame?.Key,
		_service.TestTriggers, () => _service.Kind == ControllerKind.DualSenseEdge));

	public ShortcutsViewModel ShortcutsPanel => _shortcutsPanel ??= new ShortcutsViewModel(this);

	// The active profile's name as shown (Default localized).
	public string ActiveProfileName => DisplayName(_profiles.Active);

	// "Profile · Racing" for the sidebar card.
	public string ActiveProfileLine => Text.ProfileLabel() + " · " + ActiveProfileName;

	// Raised (UI thread) after the profiles or the active one changed.
	public event Action? ProfilesChanged;

	// A toast after a shortcut: title, body.
	public event Action<string, string>? ShortcutFeedback;

	public static string DisplayName(ControllerProfile profile) => profile.IsDefault ? Text.ProfileDefault() : profile.Name;

	public ProfileValues CaptureValues() => new()
	{
		GameHapticsLevel = GameHapticsLevel,
		TriggerStrength = TriggerStrength,
		LightFromGame = LightFromGame,
		RumbleLevel = RumbleLevel,
		RumbleFeel = RumbleFeel,
		FallbackTrigger = FallbackTrigger,
		FallbackStrength = FallbackStrength,
		FallbackShape = FallbackShape,
		LeftCustomTrigger = LeftCustomTrigger,
		RightCustomTrigger = RightCustomTrigger,
		TriggerRumble = TriggerRumble,
		AudioHaptics = AudioHapticsOn,
		AudioHapticsStrength = AudioHapticsStrength,
		AudioHapticsBand = AudioHapticsBand,
		AudioHapticsSensitivity = AudioHapticsSensitivity,
		Tuning = Tuning,
		LightbarColour = LightbarColour,
		Brightness = Brightness,
		PlayerLeds = PlayerLeds,
		Remap = Remap,
		Gyro = Gyro,
		LightMode = LightMode,
		BreathingPeriod = BreathingPeriod,
		BreathingMin = BreathingMin,
		BreathingMax = BreathingMax,
		RainbowSpeed = RainbowSpeed,
		PlayerLedPattern = PlayerLedPattern,
		PlayerLedBrightness = PlayerLedBrightness,
		SpeakerEnabled = SpeakerEnabled,
		SpeakerVolume = SpeakerVolume,
		HeadphoneVolume = HeadphoneVolume,
		MicEnabled = MicEnabled,
		MicGain = MicGain,
		MicNoiseGate = MicNoiseGate
	};

	// Makes a profile the active one and loads its values. feedback: show its number on the player LEDs and a toast.
	public bool ActivateProfile(string id, bool feedback = false)
	{
		ControllerProfile? profile = _profiles.Find(id);
		if (profile == null)
		{
			return false;
		}
		_profiles.Activate(id);
		LoadValues(profile.Values);
		if (feedback)
		{
			ProfileFeedback(profile, null);
		}
		return true;
	}

	// The profile's number on the player LEDs (of that slot's controller, or the selected one) and a toast.
	private void ProfileFeedback(ControllerProfile profile, int? slot)
	{
		int index = _profiles.IndexOf(profile.Id);
		if (slot is int s)
		{
			_service.ShowProfileIndicator(index, s);
		}
		else
		{
			_service.ShowProfileIndicator(index);
		}
		ShortcutFeedback?.Invoke(Text.ShortcutProfileTitle(), Text.ShortcutProfileBody(index, DisplayName(profile)));
	}

	// The id of the controller in a player slot (1-4), or null (no such controller, or the service has no list).
	private string? ControllerIdAt(int slot) => _service.Controllers.FirstOrDefault(c => c.Slot == slot)?.Id;

	// A controller shortcut acts on the controller that pressed it (slot 1-4; one controller alone works as it always did):
	// - power off (PS + Triangle), mouse mode (PS + Options, the touchpad double press, the PS tap that opens the app) and
	//   the mic button: that controller only;
	// - profile and haptics shortcuts on a controller that runs its own profile (AssignControllerProfile): that controller's
	//   profile assignment and that profile's values; the global settings stay as they are (unless that profile is also
	//   the active global one, whose values are the same profile);
	// - profile and haptics shortcuts on a controller on the global settings: the global (active) profile, as before.
	public void HandleShortcut(ShortcutAction action, int slot = 1)
	{
		string? controller = ControllerIdAt(slot);
		string? own = controller == null ? null : ControllerProfileId(controller);
		switch (action)
		{
			case ShortcutAction.NextProfile:
			case ShortcutAction.PreviousProfile:
				int direction = action == ShortcutAction.NextProfile ? 1 : -1;
				if (own != null)
				{
					string next = _profiles.Step(own, direction);
					AssignControllerProfile(controller!, next);
					ProfileFeedback(_profiles.Find(next)!, slot);
				}
				else
				{
					ActivateProfile(_profiles.Step(direction), feedback: true);
				}
				break;
			case ShortcutAction.HapticsUp:
			case ShortcutAction.HapticsDown:
				double step = action == ShortcutAction.HapticsUp ? HapticsStep : -HapticsStep;
				if (own != null && own != _profiles.ActiveId && _profiles.Find(own) is { } profile)
				{
					double level = StepHaptics(profile.Values.GameHapticsLevel, step);
					_profiles.Update(own, profile.Values with { GameHapticsLevel = level });
					ShortcutFeedback?.Invoke(Text.ShortcutHapticsTitle(), Text.ShortcutHapticsBody(level));
				}
				else
				{
					GameHapticsLevel = StepHaptics(GameHapticsLevel, step);
					ShortcutFeedback?.Invoke(Text.ShortcutHapticsTitle(), Text.ShortcutHapticsBody(GameHapticsLevel));
				}
				break;
			case ShortcutAction.ToggleDesktopMode:
				if (DesktopModeOn && MouseSlot() != slot)
				{
					// Another controller drives the mouse: this one takes it over.
					MoveDesktopMode(slot, ShortcutSource);
				}
				else
				{
					SetDesktopMode(!DesktopModeOn, ShortcutSource, slot);
				}
				break;
			case ShortcutAction.TouchpadDoublePress:
				// Only ever turns mouse mode on (while on, a touchpad press is a left click); raised only by a controller that
				// is not driving the mouse, so with mouse mode on another controller's double press takes the mouse over.
				if (DesktopModeOn)
				{
					MoveDesktopMode(slot, TouchpadDoublePressSource);
				}
				else
				{
					SetDesktopMode(true, TouchpadDoublePressSource, slot);
				}
				break;
			case ShortcutAction.OpenApp:
				// OpenWithPs (raised after this) turns mouse mode on for the controller that tapped PS.
				_psSlot = slot;
				break;
			case ShortcutAction.PowerOff:
				_ = _service.PowerOffAsync(slot);
				break;
			case ShortcutAction.MicButton:
				PressMicButton(fromButton: true, slot);
				break;
		}
	}

	private static double StepHaptics(double level, double step) =>
		Math.Clamp(Math.Round((level + step) / HapticsStep) * HapticsStep, 0, HapticsMax);

	// Constructor: the saved profiles (or the loaded settings as the default profile), then the active one's values.
	private void InitProfiles(AppSettings? saved)
	{
		_profiles = ProfileBook.Load(saved?.Profiles, saved?.ActiveProfile, saved?.GameProfiles, CaptureValues());
		ProfileValues active = _profiles.Active.Values;
		if (active != CaptureValues())
		{
			_applyingProfile = true;
			try
			{
				SetValues(active);
			}
			finally
			{
				_applyingProfile = false;
			}
		}
		_profiles.Changed += () => RunOnUi(() =>
		{
			FollowRunningGameProfile();
			NotifyProfileName();
			ProfilesChanged?.Invoke();
			ScheduleSave();
		});
		_profileGameKey = _service.Games.ActiveGame?.Key;
		_profileGameTarget = _profileGameKey == null ? null : _profiles.ResolveForGame(_profileGameKey);
		_service.Games.StateChanged += _ => RunOnUi(OnGameChanged);
		_service.ShortcutFromSlot += (_, e) => RunOnUi(() => HandleShortcut(e.Action, e.Slot));
		WeakLanguage.Subscribe(this, static s => RunOnUi(() => s.NotifyProfileName()));
	}

	// The known game in front changed: its profile, or the default one.
	private void OnGameChanged()
	{
		string? key = _service.Games.ActiveGame?.Key;
		if (string.Equals(key, _profileGameKey, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		_profileGameKey = key;
		string target = _profiles.ResolveForGame(key);
		_profileGameTarget = key == null ? null : target;
		if (target != _profiles.ActiveId)
		{
			ActivateProfile(target);
		}
	}

	// The running game was given another profile (the game pop-up's profile picker, its own settings, back to default, or
	// its profile removed): that one becomes active at once, so what is changed in the pop-up reaches the running game.
	// A profile the user picks by hand while the game runs stays (the game's own assignment did not change).
	private void FollowRunningGameProfile()
	{
		if (_profileGameKey == null)
		{
			return;
		}
		string target = _profiles.ResolveForGame(_profileGameKey);
		if (target == _profileGameTarget)
		{
			return;
		}
		_profileGameTarget = target;
		if (target != _profiles.ActiveId)
		{
			ActivateProfile(target);
		}
	}

	// A user change of a profile setting goes into the active profile.
	private void CaptureProfileValue(string property)
	{
		if (property is nameof(GameHapticsLevel) or nameof(TriggerStrength) or nameof(LightFromGame) or nameof(RumbleLevel)
			or nameof(RumbleFeel) or nameof(FallbackTrigger) or nameof(FallbackStrength) or nameof(FallbackShape) or nameof(LeftCustomTrigger) or nameof(RightCustomTrigger) or nameof(TriggerRumble) or nameof(Tuning) or nameof(LightbarColour)
			or nameof(Brightness) or nameof(PlayerLeds) or nameof(Remap) or nameof(Gyro) or nameof(LightMode) or nameof(BreathingPeriod)
			or nameof(BreathingMin) or nameof(BreathingMax) or nameof(RainbowSpeed) or nameof(PlayerLedPattern) or nameof(PlayerLedBrightness)
			or nameof(SpeakerEnabled) or nameof(SpeakerVolume) or nameof(HeadphoneVolume)
			or nameof(MicEnabled) or nameof(MicGain) or nameof(MicNoiseGate)
			or nameof(AudioHapticsOn) or nameof(AudioHapticsStrength) or nameof(AudioHapticsBand) or nameof(AudioHapticsSensitivity))
		{
			_profiles.Update(_profiles.ActiveId, CaptureValues());
		}
	}

	private void LoadValues(ProfileValues values)
	{
		if (values == CaptureValues())
		{
			NotifyProfileName();
			return;
		}
		_applyingProfile = true;
		try
		{
			SetValues(values);
		}
		finally
		{
			_applyingProfile = false;
		}
		NotifyProfileName();
		Push();
		ScheduleSave();
	}

	private void NotifyProfileName()
	{
		OnPropertyChanged(nameof(ActiveProfileName));
		OnPropertyChanged(nameof(ActiveProfileLine));
	}

	private void SetValues(ProfileValues v)
	{
		GameHapticsLevel = v.GameHapticsLevel;
		TriggerStrength = Math.Clamp(v.TriggerStrength, 0, 100);
		LightFromGame = v.LightFromGame;
		RumbleLevel = v.RumbleLevel;
		RumbleFeel = v.RumbleFeel;
		FallbackTrigger = v.FallbackTrigger;
		FallbackStrength = v.FallbackStrength;
		FallbackShape = (v.FallbackShape ?? Kopru.Core.Games.FallbackShape.Default).Normalized();
		LeftCustomTrigger = (v.LeftCustomTrigger ?? Kopru.Core.Games.CustomTrigger.Default).Normalized();
		RightCustomTrigger = (v.RightCustomTrigger ?? Kopru.Core.Games.CustomTrigger.Default).Normalized();
		TriggerRumble = Enum.IsDefined(v.TriggerRumble) ? v.TriggerRumble : Kopru.Core.Bridge.TriggerRumbleFeel.XboxLike;
		AudioHapticsOn = v.AudioHaptics;
		AudioHapticsStrength = Math.Clamp(v.AudioHapticsStrength, 0, AudioHapticsStrengthMax);
		AudioHapticsBand = Enum.IsDefined(v.AudioHapticsBand) ? v.AudioHapticsBand : Kopru.Core.Audio.AudioHapticsBand.Bass;
		AudioHapticsSensitivity = Kopru.Core.Audio.AudioHapticsDsp.ClampSensitivity(v.AudioHapticsSensitivity);
		Tuning = v.Tuning ?? InputTuning.Default;
		LightbarColour = v.LightbarColour;
		Brightness = v.Brightness;
		PlayerLeds = v.PlayerLeds;
		Remap = v.Remap ?? RemapSettings.Default;
		GyroSettings gyro = v.Gyro ?? GyroSettings.Default;
		Gyro = gyro with { BiasX = Gyro.BiasX, BiasY = Gyro.BiasY, BiasZ = Gyro.BiasZ };
		LightMode = Enum.IsDefined(v.LightMode) ? v.LightMode : LightMode.Static;
		BreathingPeriod = Math.Clamp(v.BreathingPeriod, 1, 10);
		BreathingMin = Math.Clamp(v.BreathingMin, 0, 100);
		BreathingMax = Math.Clamp(v.BreathingMax, 0, 100);
		RainbowSpeed = Math.Clamp(v.RainbowSpeed, 1, 10);
		// Last: the pattern and the PlayerLeds switch keep each other in step.
		PlayerLedPattern = v.PlayerLedPattern ?? (v.PlayerLeds ? PlayerLedPattern.One : PlayerLedPattern.Off);
		PlayerLedBrightness = v.PlayerLedBrightness;
		SpeakerEnabled = v.SpeakerEnabled;
		SpeakerVolume = Math.Clamp(v.SpeakerVolume, 0, 100);
		HeadphoneVolume = Math.Clamp(v.HeadphoneVolume, 0, 100);
		MicEnabled = v.MicEnabled;
		MicGain = Math.Clamp(v.MicGain, 0, MaxMicGain);
		MicNoiseGate = v.MicNoiseGate;
	}
}

public static class ProfileSettingsExtensions
{
	// Takes the profiles to save.
	public static AppSettings WithProfiles(this AppSettings settings, ProfileBook book)
	{
		settings.Profiles = book.Profiles.ToList();
		settings.ActiveProfile = book.ActiveId;
		settings.GameProfiles = new Dictionary<string, string>(book.GameProfiles, StringComparer.OrdinalIgnoreCase);
		return settings;
	}
}
