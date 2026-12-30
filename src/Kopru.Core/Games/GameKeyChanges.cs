// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Kopru.Core.Games;

// One per-game key migration when the supported games catalog changes.
public sealed record GameKeyChange(string OldKey, string NewKey);

// Pure key reconciliation rules shared by live catalog updates (SetCatalog) and reachable-key counts in the UI.
public static class GameKeyChanges
{
	// External launcher keys ("steam:<appId>", "epic:<AppName>"). Never use Contains(':'): catalog names often contain ':'.
	public static bool IsExternalLauncherKey(string key) =>
		key.StartsWith("steam:", StringComparison.OrdinalIgnoreCase)
		|| key.StartsWith("epic:", StringComparison.OrdinalIgnoreCase);

	// Whether a stored per-game key can still be reached by GameWatcher or SupportedGamesViewModel, or belongs to an
	// external launcher (kept even when uninstalled). Returns true for any non-blank key when catalog is empty.
	public static bool IsKnownOrExternalKey(string key, GameCatalog catalog, XboxTriggerGames triggers, IReadOnlyList<UserGame> userGames)
	{
		if (string.IsNullOrWhiteSpace(key))
		{
			return false;
		}
		if (catalog.Games.Count == 0)
		{
			return true;
		}
		if (IsExternalLauncherKey(key) || catalog.FindByKey(key) != null || triggers.FindByKey(key) != null)
		{
			return true;
		}
		foreach (UserGame game in userGames)
		{
			if (string.Equals(ForegroundGame.KeyOf(catalog.Find(game.Exe), game.Exe), key, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	// Key migrations between two versions of the supported games catalog:
	// - removed catalog entries migrate to a renamed catalog entry (same SteamAppId), a matching user game's new key, or
	//   "steam:<appId>"; entries with no known target key are left alone so nothing is deleted;
	// - newly added catalog entries migrate from "steam:<appId>" or a user game's bare exe key to the new catalog name.
	public static IReadOnlyList<GameKeyChange> ComputeCatalogChanges(GameCatalog before, GameCatalog after, XboxTriggerGames triggers,
		IReadOnlyList<UserGame> userGames)
	{
		var changes = new List<GameKeyChange>();
		var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (CatalogGame removed in before.Games)
		{
			if (after.FindByKey(removed.Name) != null || triggers.FindByKey(removed.Name) != null)
			{
				continue;
			}
			string? target = null;
			if (removed.SteamAppId is long renamedAppId && after.FindBySteamAppId(renamedAppId) is { } renamed)
			{
				target = renamed.Name;
			}
			else if (userGames.FirstOrDefault(u => string.Equals(before.Find(u.Exe)?.Name, removed.Name, StringComparison.OrdinalIgnoreCase)) is { } userGame)
			{
				target = ForegroundGame.KeyOf(after.Find(userGame.Exe), userGame.Exe);
			}
			else if (removed.SteamAppId is long appId)
			{
				target = FoundGame.KeyFor(InstalledSource.Steam, appId.ToString(CultureInfo.InvariantCulture));
			}
			if (!string.IsNullOrWhiteSpace(target) && !string.Equals(removed.Name, target, StringComparison.OrdinalIgnoreCase) && emitted.Add(removed.Name))
			{
				changes.Add(new GameKeyChange(removed.Name, target));
			}
		}

		foreach (CatalogGame added in after.Games)
		{
			if (before.FindByKey(added.Name) != null)
			{
				continue;
			}
			if (added.SteamAppId is long appId && before.FindBySteamAppId(appId) == null)
			{
				string steamKey = FoundGame.KeyFor(InstalledSource.Steam, appId.ToString(CultureInfo.InvariantCulture));
				if (emitted.Add(steamKey))
				{
					changes.Add(new GameKeyChange(steamKey, added.Name));
				}
			}
		}

		foreach (UserGame userGame in userGames)
		{
			if (before.Find(userGame.Exe) != null || after.Find(userGame.Exe) is not { } nowMatched)
			{
				continue;
			}
			string oldKey = GameCatalog.Normalize(userGame.Exe);
			if (oldKey.Length > 0 && !string.Equals(oldKey, nowMatched.Name, StringComparison.OrdinalIgnoreCase) && emitted.Add(oldKey))
			{
				changes.Add(new GameKeyChange(oldKey, nowMatched.Name));
			}
		}

		return changes;
	}
}
