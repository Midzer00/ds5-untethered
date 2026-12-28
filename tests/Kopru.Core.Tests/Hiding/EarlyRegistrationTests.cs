// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Hiding;
using Xunit;

namespace Kopru.Core.Tests;

public sealed class EarlyRegistrationTests : IDisposable
{
	private const string BtPad = @"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0ce6\b&24ba9c0d&2&0000";
	private const string OurExe = @"C:\Program Files\Kopru App\Kopru.exe";
	private const string OtherExe = @"C:\Tools\Other.exe";

	private readonly string _dir = Path.Combine(Path.GetTempPath(), "kopru-early-" + Guid.NewGuid().ToString("N"));
	private readonly FakeHidHide _fake = new();
	private readonly HidHideControl _control;
	private readonly HidingStateStore _store;

	public EarlyRegistrationTests()
	{
		_control = new HidHideControl(_fake, @"C:\HidHideCLI.exe");
		_store = new HidingStateStore(Path.Combine(_dir, "hiding-state.json"));
	}

	public void Dispose()
	{
		if (Directory.Exists(_dir))
		{
			Directory.Delete(_dir, true);
		}
	}

	private int Count(string prefix) => _fake.Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal));

	private string[] EarlyClaims() =>
		_store.Load().Claims.Where(c => c.Scope == HidingClaimScope.Early && c.Kind == HidingClaimKind.App).Select(c => c.Value).ToArray();

	[Fact]
	public async Task Registers_at_start_and_records_it()
	{
		Assert.True(await EarlyAppRegistration.EnsureAppAllowedAsync(_control, _store, OurExe));
		Assert.Equal(new[] { OurExe }, _fake.Apps);
		Assert.Equal(new[] { OurExe }, EarlyClaims());
		Assert.True(await EarlyAppRegistration.EnsureAppAllowedAsync(_control, _store, OurExe));
		Assert.Equal(1, Count("--app-reg"));
	}

	[Fact]
	public async Task Start_and_stop_reuse_and_keep_the_registration()
	{
		await EarlyAppRegistration.EnsureAppAllowedAsync(_control, _store, OurExe);
		HidingSession session = await HidingSession.StartAsync(_control, _store, [BtPad], OurExe);
		Assert.Empty(session.AddedApps);
		Assert.Equal(new[] { OurExe }, EarlyClaims());
		await session.DisposeAsync();
		Assert.Equal(new[] { OurExe }, _fake.Apps);
		Assert.Empty(_fake.Devices);
		Assert.Equal(new[] { OurExe }, EarlyClaims());

		await using (await HidingSession.StartAsync(_control, _store, [BtPad], OurExe))
		{
		}
		Assert.Equal(1, Count("--app-reg"));
		Assert.Equal(0, Count("--app-unreg"));
	}

	[Fact]
	public async Task Exit_unregisters()
	{
		_fake.Apps.Add(OtherExe);
		await EarlyAppRegistration.EnsureAppAllowedAsync(_control, _store, OurExe);
		await EarlyAppRegistration.ReleaseAsync(_control, _store);
		Assert.Equal(new[] { OtherExe }, _fake.Apps);
		Assert.False(File.Exists(_store.Path));
	}

	[Fact]
	public async Task Crash_recovery_unregisters()
	{
		var live = new HashSet<HidingOwner> { new(1, 1) };
		var crashed = new HidingStateStore(_store.Path, new HidingOwner(1, 1), live.Contains);
		await EarlyAppRegistration.EnsureAppAllowedAsync(_control, crashed, OurExe);
		await HidingSession.StartAsync(_control, crashed, [BtPad], OurExe); // never disposed: crash
		Assert.True(_fake.CloakOn);
		live.Clear();

		await HidingSession.RecoverAsync(_control, new HidingStateStore(_store.Path, new HidingOwner(2, 2), live.Contains));
		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Empty(_fake.Apps);
		Assert.False(File.Exists(_store.Path));
	}

	[Fact]
	public async Task Already_present_app_is_untouched()
	{
		_fake.Apps.Add(OurExe);
		Assert.True(await EarlyAppRegistration.EnsureAppAllowedAsync(_control, _store, OurExe));
		Assert.Empty(_store.Load().Claims);
		await EarlyAppRegistration.ReleaseAsync(_control, _store);
		await HidingSession.RecoverAsync(_control, _store);
		Assert.Equal(new[] { OurExe }, _fake.Apps);
		Assert.Equal(0, Count("--app-reg"));
		Assert.Equal(0, Count("--app-unreg"));
	}

	[Fact]
	public async Task Not_installed_returns_false()
	{
		var control = new HidHideControl(_fake, null);
		Assert.False(await EarlyAppRegistration.EnsureAppAllowedAsync(control, _store, OurExe));
		Assert.Empty(_fake.Calls);
	}

	[Fact]
	public async Task PreHide_allows_app_before_hiding_bluetooth_devices_and_turning_cloak_on()
	{
		const string usbHid = @"HID\VID_054C&PID_0CE6&MI_03\4&DD106E1&0&0000";
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad, BtPad.ToLowerInvariant(), usbHid], OurExe);

		int appReg = _fake.Calls.IndexOf("--app-reg " + HidHideControl.Quote(OurExe));
		int devHide = _fake.Calls.IndexOf("--dev-hide " + HidHideControl.Quote(BtPad));
		int cloakOn = _fake.Calls.IndexOf("--cloak-on");
		Assert.True(appReg >= 0 && devHide > appReg && cloakOn > devHide);
		Assert.Equal([BtPad], _fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
		Assert.True(_fake.CloakOn);
		Assert.DoesNotContain(_fake.Calls, c => c.Contains(usbHid, StringComparison.OrdinalIgnoreCase));

		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe);
		Assert.Equal(1, Count("--app-reg"));
		Assert.Equal(1, Count("--dev-hide"));
		Assert.Equal(1, Count("--cloak-on"));
	}

	[Fact]
	public async Task PreHide_skips_cloak_when_empty_or_usb_only_or_not_installed()
	{
		const string usbHid = @"HID\VID_054C&PID_0CE6&MI_03\4&DD106E1&0&0000";
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [], OurExe);
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [usbHid], OurExe);
		await EarlyAppRegistration.PreHideDevicesAsync(new HidHideControl(_fake, null), _store, [BtPad], OurExe);

		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Empty(_fake.Apps);
		Assert.Empty(_fake.Calls);
	}

	[Fact]
	public async Task PreHide_respects_foreign_entries_and_leaves_them_alone_on_release()
	{
		_fake.CloakOn = true;
		_fake.Devices.Add(BtPad);
		_fake.Apps.Add(OtherExe);

		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe);
		Assert.Equal([OtherExe, OurExe], _fake.Apps);
		Assert.Equal([BtPad], _fake.Devices);
		Assert.True(_fake.CloakOn);
		Assert.Equal(0, Count("--dev-hide"));
		Assert.Equal(0, Count("--cloak-on"));

		await EarlyAppRegistration.ReleaseStandbyDevicesAsync(_control, _store);
		Assert.Equal([OtherExe, OurExe], _fake.Apps);
		Assert.Equal([BtPad], _fake.Devices);
		Assert.True(_fake.CloakOn);
		Assert.Equal(0, Count("--dev-unhide"));
		Assert.Equal(0, Count("--cloak-off"));
	}

	[Fact]
	public async Task PreHide_rolls_back_device_and_cloak_claims_on_failure_and_keeps_allowed_app()
	{
		_fake.FailOn = "--cloak-on";
		await Assert.ThrowsAsync<HidHideException>(() => EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe));

		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
		Assert.All(_store.Load().Claims, c => Assert.Equal(HidingClaimKind.App, c.Kind));
		Assert.Single(_store.Load().Claims);
	}

	[Fact]
	public async Task PreHide_rolls_back_app_claim_when_app_reg_fails()
	{
		_fake.FailOn = "--app-reg";
		await Assert.ThrowsAsync<HidHideException>(() => EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe));

		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Empty(_fake.Apps);
		Assert.False(File.Exists(_store.Path));
	}

	[Fact]
	public async Task PreHide_second_call_failure_keeps_previously_hidden_device()
	{
		const string secondPad = @"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0df2\c&1&0&0000";
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe);

		_fake.FailOn = "--dev-hide";
		await Assert.ThrowsAsync<HidHideException>(() => EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad, secondPad], OurExe));

		Assert.True(_fake.CloakOn);
		Assert.Equal([BtPad], _fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
		Assert.False(_store.Load().IsClaimed(HidingClaimKind.Device, secondPad));
		Assert.True(_store.Load().IsClaimed(HidingClaimKind.Device, BtPad));
	}

	[Fact]
	public async Task PreHide_hands_off_to_session_with_zero_gap_and_session_dispose_unhides()
	{
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe);
		int callsBeforeHandoff = _fake.Calls.Count;

		HidingSession session = await HidingSession.StartAsync(_control, _store, [BtPad], OurExe);
		await EarlyAppRegistration.ReleaseStandbyDevicesAsync(_control, _store);

		string[] handoffCalls = _fake.Calls.Skip(callsBeforeHandoff).ToArray();
		Assert.DoesNotContain(handoffCalls, c =>
			c.StartsWith("--dev-hide", StringComparison.Ordinal) || c.StartsWith("--dev-unhide", StringComparison.Ordinal) ||
			c.StartsWith("--cloak-on", StringComparison.Ordinal) || c.StartsWith("--cloak-off", StringComparison.Ordinal) ||
			c.StartsWith("--app-reg", StringComparison.Ordinal) || c.StartsWith("--app-unreg", StringComparison.Ordinal));
		Assert.True(_fake.CloakOn);
		Assert.Equal([BtPad], _fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
		Assert.DoesNotContain(_store.Load().Claims, c => c.Scope == HidingClaimScope.Early && c.Kind != HidingClaimKind.App);
		Assert.Equal([OurExe], EarlyClaims());

		await session.DisposeAsync();
		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
	}

	[Fact]
	public async Task PreHide_release_keeps_early_app_claim_and_unhides_standby_devices()
	{
		await EarlyAppRegistration.PreHideDevicesAsync(_control, _store, [BtPad], OurExe);
		await EarlyAppRegistration.ReleaseStandbyDevicesAsync(_control, _store);

		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Equal([OurExe], _fake.Apps);
		Assert.Equal([OurExe], EarlyClaims());
	}

	[Fact]
	public async Task Crash_recovery_undoes_early_standby_device_cloak_and_app()
	{
		var live = new HashSet<HidingOwner> { new(1, 1) };
		var crashed = new HidingStateStore(_store.Path, new HidingOwner(1, 1), live.Contains);
		await EarlyAppRegistration.PreHideDevicesAsync(_control, crashed, [BtPad], OurExe);
		Assert.True(_fake.CloakOn);
		live.Clear();

		await HidingSession.RecoverAsync(_control, new HidingStateStore(_store.Path, new HidingOwner(2, 2), live.Contains));
		Assert.False(_fake.CloakOn);
		Assert.Empty(_fake.Devices);
		Assert.Empty(_fake.Apps);
		Assert.False(File.Exists(_store.Path));
	}

	[Fact]
	public async Task PreHide_failure_rolls_back_shared_cloak_claim_without_undoing_other_copy()
	{
		const string otherPad = @"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0df2\c&1&0&0000";
		var live = new HashSet<HidingOwner> { new(1, 1), new(2, 2) };
		var copyA = new HidingStateStore(_store.Path, new HidingOwner(1, 1), live.Contains);
		var copyB = new HidingStateStore(_store.Path, new HidingOwner(2, 2), live.Contains);

		await using HidingSession sessionA = await HidingSession.StartAsync(_control, copyA, [otherPad], OtherExe);
		Assert.True(_fake.CloakOn);

		// copyB shares copyA's cloak claim; hiding copyB's new device fails.
		_fake.FailOn = "--dev-hide";
		await Assert.ThrowsAsync<HidHideException>(() => EarlyAppRegistration.PreHideDevicesAsync(_control, copyB, [BtPad], OurExe));

		Assert.True(_fake.CloakOn);
		Assert.DoesNotContain(_store.Load().Claims, c => c.Owner == copyB.Owner && c.Kind != HidingClaimKind.App);

		await sessionA.DisposeAsync();
		Assert.False(_fake.CloakOn);
	}
}
