using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;
using RomM.Models.RomM.Platform;

namespace RomM.Games
{
    // Finds the built-in Playnite platform a RomM platform stands for. The two name most platforms
    // differently ("Wii" and "Nintendo Wii"), and only Playnite's own is what its emulator profiles,
    // filters and theme icons refer to.
    internal static class RomMPlatformMatcher
    {
        /// <summary>The matching platform, or null when RomM's own name should be used.</summary>
        public static EmulatedPlatform Match(RomMPlatform platform, IEnumerable<EmulatedPlatform> playnitePlatforms)
        {
            // A name the user gave the platform in RomM is what they want to see.
            if (platform == null || playnitePlatforms == null || platform.HasCustomName)
                return null;

            var sameIgdbId = platform.IgdbId > 0
                ? playnitePlatforms.Where(p => p.IgdbId == platform.IgdbId).ToList()
                : new List<EmulatedPlatform>();
            if (sameIgdbId.Count == 1)
                return sameIgdbId[0];

            // Playnite gives Vectrex and Intellivision the same IGDB id, so the name has to decide.
            if (sameIgdbId.Count > 1)
                return sameIgdbId.FirstOrDefault(p => !string.IsNullOrEmpty(platform.Name)
                    && p.Name?.IndexOf(platform.Name, StringComparison.OrdinalIgnoreCase) >= 0);

            return playnitePlatforms.FirstOrDefault(p => !string.IsNullOrEmpty(p.Name)
                && string.Equals(p.Name, platform.Name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Whether games of both RomM platforms end up on the same Playnite platform.</summary>
        public static bool SharePlatform(RomMPlatform left, RomMPlatform right, IEnumerable<EmulatedPlatform> playnitePlatforms)
        {
            var leftMatch = Match(left, playnitePlatforms);
            var rightMatch = Match(right, playnitePlatforms);
            return leftMatch == null && rightMatch == null
                ? left?.PlayniteName == right?.PlayniteName
                : leftMatch?.Id == rightMatch?.Id;
        }

        /// <summary>What to hand Playnite so it files a game under the right platform.</summary>
        public static MetadataProperty ToProperty(RomMPlatform platform, IEnumerable<EmulatedPlatform> playnitePlatforms)
        {
            var match = Match(platform, playnitePlatforms);
            return match != null
                ? (MetadataProperty)new MetadataSpecProperty(match.Id)
                : new MetadataNameProperty(platform?.PlayniteName ?? "");
        }
    }
}
