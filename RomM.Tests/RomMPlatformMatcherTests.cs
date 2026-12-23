using System.Collections.Generic;
using Playnite.SDK.Models;
using RomM.Games;
using RomM.Models.RomM.Platform;
using Xunit;

namespace RomM.Tests
{
    public class RomMPlatformMatcherTests
    {
        // As shipped in Playnite's Platforms.yaml, shared Vectrex/Intellivision id included.
        private static readonly List<EmulatedPlatform> PlaynitePlatforms = new List<EmulatedPlatform>
        {
            new EmulatedPlatform { Id = "nintendo_wiiu", Name = "Nintendo Wii U", IgdbId = 41 },
            new EmulatedPlatform { Id = "nintendo_wii", Name = "Nintendo Wii", IgdbId = 5 },
            new EmulatedPlatform { Id = "vectrex", Name = "GCE Vectrex", IgdbId = 67 },
            new EmulatedPlatform { Id = "mattel_intellivision", Name = "Mattel Intellivision", IgdbId = 67 },
            new EmulatedPlatform { Id = "tic_80", Name = "TIC-80" },
        };

        private static string Match(string name, ulong? igdbId, string displayName = null) =>
            RomMPlatformMatcher.Match(
                new RomMPlatform { Id = 1, Name = name, DisplayName = displayName ?? name, IgdbId = igdbId },
                PlaynitePlatforms)?.Id;

        [Theory]
        [InlineData("Wii", 5, "nintendo_wii")]
        [InlineData("Wii U", 41, "nintendo_wiiu")]
        public void Matches_by_igdb_id(string name, int igdbId, string expected)
        {
            Assert.Equal(expected, Match(name, (ulong)igdbId));
        }

        [Fact]
        public void Name_decides_between_platforms_sharing_an_igdb_id()
        {
            Assert.Equal("mattel_intellivision", Match("Intellivision", 67));
            Assert.Null(Match("Something else", 67));
        }

        [Fact]
        public void Without_an_igdb_id_only_the_exact_name_matches()
        {
            Assert.Equal("tic_80", Match("tic-80", null));
            Assert.Equal("tic_80", Match("TIC-80", 0));
            Assert.Null(Match("Wii", null));
        }

        [Fact]
        public void Custom_name_in_romm_is_kept()
        {
            Assert.Null(Match("Wii", 5, "My Wii games"));
        }

        [Fact]
        public void Platforms_are_shared_by_match_or_else_by_name()
        {
            RomMPlatform Platform(string name, ulong igdbId) => new RomMPlatform { Name = name, IgdbId = igdbId };
            bool Shared(RomMPlatform a, RomMPlatform b) => RomMPlatformMatcher.SharePlatform(a, b, PlaynitePlatforms);

            Assert.True(Shared(Platform("Wii", 5), Platform("Nintendo Wii", 5)));
            Assert.True(Shared(Platform("Satellaview", 306), Platform("Satellaview", 306)));
            Assert.False(Shared(Platform("Wii", 5), Platform("Wii U", 41)));
            Assert.False(Shared(Platform("Wii", 5), Platform("Satellaview", 306)));
        }

        [Fact]
        public void Property_is_the_playnite_platform_or_else_romms_name()
        {
            var wii = RomMPlatformMatcher.ToProperty(new RomMPlatform { Name = "Wii", IgdbId = 5 }, PlaynitePlatforms);
            Assert.Equal("nintendo_wii", Assert.IsType<MetadataSpecProperty>(wii).Id);

            var other = RomMPlatformMatcher.ToProperty(new RomMPlatform { Name = "Satellaview", IgdbId = 306 }, PlaynitePlatforms);
            Assert.Equal("Satellaview", Assert.IsType<MetadataNameProperty>(other).Name);
        }
    }
}
