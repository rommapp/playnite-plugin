using System;
using System.Collections.Generic;
using RomM.Games;
using RomM.Models.RomM.Rom;
using Xunit;

namespace RomM.Tests
{
    public class RomMMissingGamesTests
    {
        private static readonly HashSet<string> Imported = new HashSet<string> { "1:aaa" };

        [Fact]
        public void Imported_game_is_kept()
        {
            Assert.False(RomMMissingGames.ShouldRemove("1:aaa", Imported, () => 10, 10));
        }

        [Fact]
        public void Game_missing_from_its_own_platform_is_removed()
        {
            Assert.True(RomMMissingGames.ShouldRemove("2:bbb", Imported, () => 10, 10));
        }

        [Fact]
        public void Game_of_another_platform_with_the_same_name_is_kept()
        {
            Assert.False(RomMMissingGames.ShouldRemove("2:bbb", Imported, () => 11, 10));
        }

        [Fact]
        public void Data_file_describes_only_the_roms_it_lists()
        {
            var data = new RomMRomLocal { ROMVersions = new List<RomMRevision> { new RomMRevision { Id = 7 } } };

            Assert.True(RomMMissingGames.Describes(data, "7:aaa"));
            Assert.False(RomMMissingGames.Describes(data, "8:aaa"));
            Assert.False(RomMMissingGames.Describes(null, "7:aaa"));
        }

        private static readonly Guid MappingA = Guid.NewGuid();
        private static readonly Guid MappingB = Guid.NewGuid();

        private static RomMRomLocal Data(Guid mapping, int? platformId) => new RomMRomLocal
        {
            MappingID = mapping,
            RomMPlatformID = platformId,
            ROMVersions = new List<RomMRevision> { new RomMRevision { Id = 7 } }
        };

        private static int? Owner(RomMRomLocal data, string gameId, int? skipped, int platformOfA, int platformOfB)
            => RomMMissingGames.OwnerPlatformId(data, gameId, skipped,
                new Dictionary<Guid, int> { [MappingA] = platformOfA, [MappingB] = platformOfB });

        [Fact]
        public void Owner_is_the_recorded_platform_after_its_mapping_is_repointed()
        {
            Assert.Equal(10, Owner(Data(MappingA, 10), "7:aaa", null, platformOfA: 12, platformOfB: 10));
        }

        [Fact]
        public void Owner_is_unknown_once_no_mapping_covers_the_recorded_platform()
        {
            Assert.Null(Owner(Data(MappingA, 10), "7:aaa", null, platformOfA: 11, platformOfB: 12));
        }

        [Fact]
        public void Owner_falls_back_to_the_mapping_when_no_platform_was_recorded()
        {
            Assert.Equal(11, Owner(Data(MappingA, null), "7:aaa", null, platformOfA: 11, platformOfB: 10));
            Assert.Null(Owner(Data(Guid.NewGuid(), null), "7:aaa", null, platformOfA: 11, platformOfB: 10));
        }

        [Fact]
        public void Owner_is_the_skipped_platform_when_an_identical_rom_took_over_the_data_file()
        {
            Assert.Equal(11, Owner(Data(MappingA, 10), "8:aaa", 11, platformOfA: 10, platformOfB: 11));
        }

        [Fact]
        public void Game_without_a_known_mapping_is_removed()
        {
            Assert.True(RomMMissingGames.ShouldRemove("2:bbb", Imported, () => null, 10));
        }
    }
}
