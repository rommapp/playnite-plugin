using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using RomM.Settings;

namespace RomM.Games
{
    // Removes one mapping's games that are no longer on the server. Only safe once every mapping has
    // been imported: until then a game of a same-named platform looks missing. Kept apart from
    // RomMImport so waiting for that does not hold every platform's ROM list in memory.
    internal class RomMCleanup
    {
        private readonly RomM _plugin;
        private readonly LibraryImportGamesArgs _args;
        private readonly EmulatorMapping _mapping;
        private readonly List<Guid> _platformIds;

        /// <param name="platformIds">The Playnite platforms the mapping's games may be on.</param>
        public RomMCleanup(RomM plugin, LibraryImportGamesArgs args, EmulatorMapping mapping, List<Guid> platformIds)
        {
            _plugin = plugin;
            _args = args;
            _mapping = mapping;
            _platformIds = platformIds;
        }

        /// <param name="importedGameIds">Every game id the update saw, across all mappings.</param>
        /// <param name="importedPlatformIds">The RomM platforms the update imported.</param>
        public void RemoveMissingGames(HashSet<string> importedGameIds, HashSet<int> importedPlatformIds)
        {
            var platformName = _mapping.RomMPlatform.PlayniteName;

            var playnitePlatforms = _plugin.Playnite.Emulation.Platforms;

            // A platform filed under the same Playnite one that this update did not import, because its
            // mapping is disabled or its games could not be fetched.
            int? skippedPlatformId = _plugin.Settings.Mappings
                .FirstOrDefault(m => m.HasRomMPlatform && !importedPlatformIds.Contains(m.RomMPlatformId) &&
                    RomMPlatformMatcher.SharePlatform(m.RomMPlatform, _mapping.RomMPlatform, playnitePlatforms))
                ?.RomMPlatformId;

            // Snapshot before mutating; removing while enumerating the live query is unsafe.
            var gamesInDatabase = _plugin.Playnite.Database.Games.Where(g =>
                        g.Source != null && g.Source.Name == _plugin.Source.ToString() && IsOnPlatform(g)
                    ).ToList();

            _plugin.Logger.Info($"[Importer] Starting to remove not found games for {platformName}.");

            foreach (var game in gamesInDatabase)
            {
                if (_args.CancelToken.IsCancellationRequested)
                    break;

                if (!RomMMissingGames.ShouldRemove(game.GameId, importedGameIds,
                                                   () => OwnerPlatformId(game, skippedPlatformId), _mapping.RomMPlatformId))
                {
                    continue;
                }

                _plugin.Playnite.Database.Games.Remove(game.Id);
                _plugin.Logger.Info($"[Importer] Removing {game.Name} - {game.Id} for {platformName}");
            }

            _plugin.Logger.Info($"[Importer] Finished removing not found games for {platformName}");
        }

        private bool IsOnPlatform(Game game)
            => game.PlatformIds != null && game.PlatformIds.Any(_platformIds.Contains);

        private int? OwnerPlatformId(Game game, int? skippedPlatformId)
        {
            var data = _plugin.LoadGameData(game);
            if (data == null)
                return null;

            // Identical ROMs share one data file, which describes whichever was imported last. When
            // that is not this game, it may belong to the platform that was skipped.
            if (!RomMMissingGames.Describes(data, game.GameId))
                return skippedPlatformId;

            return _plugin.Settings.MappingById(data.MappingID)?.RomMPlatformId;
        }
    }
}
