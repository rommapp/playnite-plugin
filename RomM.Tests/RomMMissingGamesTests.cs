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

        [Fact]
        public void Game_without_a_known_mapping_is_removed()
        {
            Assert.True(RomMMissingGames.ShouldRemove("2:bbb", Imported, () => null, 10));
        }
    }
}
