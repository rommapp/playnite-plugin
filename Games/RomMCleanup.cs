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

        public RomMCleanup(RomM plugin, LibraryImportGamesArgs args, EmulatorMapping mapping)
        {
            _plugin = plugin;
            _args = args;
            _mapping = mapping;
        }

        /// <param name="importedGameIds">Every game id the update saw, across all mappings.</param>
        /// <param name="importedPlatformIds">The RomM platforms the update imported.</param>
        public void RemoveMissingGames(HashSet<string> importedGameIds, HashSet<int> importedPlatformIds)
        {
            var platformName = _mapping.RomMPlatform.PlayniteName;

            // A same-named platform this update did not import, because its mapping is disabled or its
            // games could not be fetched.
            int? skippedPlatformId = _plugin.Settings.Mappings
                .FirstOrDefault(m => m.HasRomMPlatform && !importedPlatformIds.Contains(m.RomMPlatformId) && SharesPlatform(m))
                ?.RomMPlatformId;

            var platformByMapping = _plugin.Settings.Mappings
                .GroupBy(m => m.MappingId)
                .ToDictionary(g => g.Key, g => g.First().RomMPlatformId);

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
                                                   () => RomMMissingGames.OwnerPlatformId(_plugin.LoadGameData(game), game.GameId, skippedPlatformId, platformByMapping),
                                                   _mapping.RomMPlatformId))
                {
                    continue;
                }

                _plugin.Playnite.Database.Games.Remove(game.Id);
                _plugin.Logger.Info($"[Importer] Removing {game.Name} - {game.Id} for {platformName}");
            }

            _plugin.Logger.Info($"[Importer] Finished removing not found games for {platformName}");
        }

        private bool SharesPlatform(EmulatorMapping other)
            => other.RomMPlatform.PlayniteName == _mapping.RomMPlatform.PlayniteName;

        private bool IsOnPlatform(Game game)
            => game.Platforms != null && game.Platforms.Any(p => p.Name == _mapping.RomMPlatform.PlayniteName);
    }
}
