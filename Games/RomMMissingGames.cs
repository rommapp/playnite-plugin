using System;
using System.Collections.Generic;
using System.Linq;
using RomM.Models.RomM.Rom;

namespace RomM.Games
{
    // Decides which games a library update may remove as no longer on the RomM server.
    internal static class RomMMissingGames
    {
        /// <param name="importedGameIds">Every game id the update saw, across all mappings.</param>
        /// <param name="ownerPlatformId">
        /// The RomM platform of the mapping the game was imported under, or null when that mapping
        /// is unknown or gone. Costs a file read, so it is only asked for a game the update did not see.
        /// </param>
        /// <param name="platformId">The RomM platform being cleaned up.</param>
        public static bool ShouldRemove(string gameId, ICollection<string> importedGameIds, Func<int?> ownerPlatformId, int platformId)
        {
            if (importedGameIds.Contains(gameId))
                return false;

            // RomM platforms can share a name ("gba" and "gba [T-En]" are both Game Boy Advance), and
            // Playnite then files their games under one platform. A game from the other one says
            // nothing about this one, even when its own mapping was disabled or failed to fetch.
            var owner = ownerPlatformId();
            return owner == null || owner == platformId;
        }

        /// <summary>Whether a data file was written for this game, not for an identical ROM.</summary>
        public static bool Describes(RomMRomLocal data, string gameId)
            => RomMGameId.TryParse(gameId, out int romMId, out string _)
               && data?.ROMVersions?.Any(v => v.Id == romMId) == true;
    }
}
