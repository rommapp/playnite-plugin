using System;
using System.Linq;
using RomM.Models.RomM.Rom;

namespace RomM.Games
{
    // Tells a ROM whose files changed on the server from a different ROM that took over its id.
    internal static class RomMRomIdentity
    {
        /// <summary>
        /// Whether <paramref name="rom"/> is the ROM a game with the same RomM id was imported from.
        ///
        /// The id alone is not proof: rebuilding RomM's database hands the same ids to other ROMs,
        /// and adopting one of those would put another game's play time and metadata on it. The name
        /// or the file name (fs_name) must match too; either may change on its own, through a
        /// metadata match or a rename.
        /// </summary>
        /// <param name="sidecar">What the last import recorded for the game, or null.</param>
        public static bool IsSameRom(RomMRom rom, RomMRomLocal sidecar, string gameName)
        {
            if (Same(rom.Name, sidecar?.Name) || Same(rom.Name, gameName))
                return true;

            var revision = sidecar?.ROMVersions?.FirstOrDefault(v => v.Id == rom.Id);
            return revision != null
                   && Same(rom.FileName, string.IsNullOrEmpty(revision.FolderName) ? revision.FileName : revision.FolderName);
        }

        private static bool Same(string left, string right)
            => !string.IsNullOrEmpty(left) && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
