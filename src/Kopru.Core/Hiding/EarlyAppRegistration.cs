// SPDX-License-Identifier: GPL-3.0-or-later
using Kopru.Core.Diagnostics;

namespace Kopru.Core.Hiding;

// Registers our exe in the HidHide app list at app start, so a controller already hidden by another tool is
// visible to us before the bridge starts. Claimed in the ledger (scope Early), so HidingSession.RecoverAsync undoes it
// after a crash. Sessions share it and never unregister it.
// Call order: RecoverAsync -> EnsureAppAllowedAsync at start; dispose any session, then ReleaseAsync on exit.
public static class EarlyAppRegistration
{
	// Returns true when our exe is allowed (already or now). False when HidHide is not installed.
	public static async Task<bool> EnsureAppAllowedAsync(HidHideControl control, HidingStateStore store,
		string? appPath = null, CancellationToken cancellationToken = default)
	{
		if (!control.IsInstalled)
		{
			return false;
		}
		appPath ??= Environment.ProcessPath ?? throw new HidHideException(Localization.Text.HidHideNoAppPath());
		using IDisposable _ = await store.LockAsync(cancellationToken).ConfigureAwait(false);
		HidingLedger ledger = store.Load();
		if (ledger.Claims.Any(c => c.Owner == store.Owner && c.Scope == HidingClaimScope.Early && c.SameEntry(HidingClaimKind.App, appPath)))
		{
			return true;
		}
		HidHideState state = await control.GetStateAsync(cancellationToken).ConfigureAwait(false);
		HidingClaim claim = HidingClaim.For(store.Owner, HidingClaimScope.Early, HidingClaimKind.App, appPath);
		if (state.AllowedApps.Contains(appPath, StringComparer.OrdinalIgnoreCase))
		{
			if (ledger.IsClaimed(HidingClaimKind.App, appPath))
			{
				ledger.Claims.Add(claim); // allowed by another running copy of ours: shared
				store.Save(ledger);
				AppLog.Write("hiding: early: our exe is already allowed by another running copy of ours (shared)");
			}
			else
			{
				AppLog.Write("hiding: early: our exe is already allowed by another tool or the user (left alone)");
			}
			return true;
		}
		ledger.Claims.Add(claim);
		store.Save(ledger); // claimed first so a crash mid-way is still undone
		await control.AllowAppAsync(appPath, cancellationToken).ConfigureAwait(false);
		AppLog.Write("hiding: early: allowed our exe");
		return true;
	}

	// Pre-hides known Bluetooth controllers while the bridge is stopped (standby auto-start), keeping our exe allowed
	// first so racing with app-start registration never cloaks us out. Uses Early claims so HidingSession.StartAsync
	// takes them over with zero gap and HidingSession.RecoverAsync undoes them after a crash.
	public static async Task PreHideDevicesAsync(HidHideControl control, HidingStateStore store,
		IEnumerable<string> deviceInstanceIds, string? appPath = null, CancellationToken cancellationToken = default)
	{
		if (!control.IsInstalled)
		{
			return;
		}
		List<string> btIds = HidingSession.BluetoothOnly(deviceInstanceIds).ToList();
		if (btIds.Count == 0)
		{
			return;
		}
		appPath ??= Environment.ProcessPath ?? throw new HidHideException(Localization.Text.HidHideNoAppPath());
		using IDisposable _ = await store.LockAsync(cancellationToken).ConfigureAwait(false);
		HidingLedger ledger = store.Load();
		HidHideState state = await control.GetStateAsync(cancellationToken).ConfigureAwait(false);
		var plan = new HidingSession.Plan(store, ledger, state, HidingClaimScope.Early);
		plan.Want(HidingClaimKind.App, appPath);
		foreach (string id in btIds)
		{
			plan.Want(HidingClaimKind.Device, id);
		}
		plan.Want(HidingClaimKind.Cloak, "");
		if (!plan.HasChanges)
		{
			return;
		}
		plan.Log("early pre-hide");
		if (plan.Claims.Count > 0)
		{
			ledger.Claims.AddRange(plan.Claims);
			store.Save(ledger);
		}
		var rollback = new HashSet<(HidingClaimKind Kind, string Value)>();
		foreach (HidingClaim claim in plan.Claims.Where(c => c.Kind != HidingClaimKind.App))
		{
			rollback.Add((claim.Kind, claim.Value.ToUpperInvariant()));
		}
		foreach (string id in plan.Add(HidingClaimKind.Device))
		{
			rollback.Add((HidingClaimKind.Device, id.ToUpperInvariant()));
		}
		bool turnCloakOn = plan.Add(HidingClaimKind.Cloak).Count > 0;
		if (turnCloakOn)
		{
			rollback.Add((HidingClaimKind.Cloak, ""));
		}
		try
		{
			// Allow our app before hiding anything or turning cloak on.
			foreach (string app in plan.Add(HidingClaimKind.App))
			{
				var key = (HidingClaimKind.App, app.ToUpperInvariant());
				rollback.Add(key);
				await control.AllowAppAsync(app, cancellationToken).ConfigureAwait(false);
				rollback.Remove(key);
			}
			foreach (string id in plan.Add(HidingClaimKind.Device))
			{
				await control.HideAsync(id, cancellationToken).ConfigureAwait(false);
			}
			if (turnCloakOn)
			{
				await control.CloakOnAsync(cancellationToken).ConfigureAwait(false);
			}
		}
		catch (Exception e)
		{
			try
			{
				await HidingSession.ReleaseAsync(control, store, ledger,
					c => c.Owner == store.Owner && c.Scope == HidingClaimScope.Early &&
						rollback.Contains((c.Kind, c.Value.ToUpperInvariant())),
					"rollback after a failed early pre-hide", CancellationToken.None).ConfigureAwait(false);
			}
			catch (HidHideException)
			{
				// The claims stay in the ledger; recovery or a later release retries.
			}
			throw e is HidHideException ? e : new HidHideException(Localization.Text.HidHideHideFailed(e.Message));
		}
	}

	// Undoes standby pre-hiding (Early Device and Cloak claims) while keeping our Early App claim intact.
	// Entries already handed off to a Session claim stay hidden with zero gap.
	public static async Task ReleaseStandbyDevicesAsync(HidHideControl control, HidingStateStore store, CancellationToken cancellationToken = default)
	{
		if (!control.IsInstalled)
		{
			return;
		}
		using IDisposable _ = await store.LockAsync(cancellationToken).ConfigureAwait(false);
		HidingLedger ledger = store.Load();
		await HidingSession.ReleaseAsync(control, store, ledger,
			c => c.Owner == store.Owner && c.Scope == HidingClaimScope.Early && c.Kind != HidingClaimKind.App,
			"standby pre-hide ended", cancellationToken).ConfigureAwait(false);
	}

	// Undoes the early registration (app exit). Other claims in the ledger stay.
	public static async Task ReleaseAsync(HidHideControl control, HidingStateStore store, CancellationToken cancellationToken = default)
	{
		if (!control.IsInstalled)
		{
			return;
		}
		using IDisposable _ = await store.LockAsync(cancellationToken).ConfigureAwait(false);
		HidingLedger ledger = store.Load();
		await HidingSession.ReleaseAsync(control, store, ledger, c => c.Owner == store.Owner && c.Scope == HidingClaimScope.Early,
			"exit (early registration)", cancellationToken).ConfigureAwait(false);
	}
}
