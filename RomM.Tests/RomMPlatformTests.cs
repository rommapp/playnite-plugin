using RomM.Models.RomM.Platform;
using Xunit;

namespace RomM.Tests
{
    public class RomMPlatformTests
    {
        [Fact]
        public void Equal_when_ids_match_regardless_of_name()
        {
            var a = new RomMPlatform { Name = "Game Boy Advance", Id = 1 };
            var b = new RomMPlatform { Name = "GBA", Id = 1 };

            Assert.True(a.Equals(b));
            Assert.True(a == b);
            Assert.False(a != b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void Not_equal_when_ids_differ_even_if_names_match()
        {
            var a = new RomMPlatform { Name = "Game Boy Advance", Id = 1 };
            var b = new RomMPlatform { Name = "Game Boy Advance", Id = 2 };

            Assert.False(a.Equals(b));
            Assert.True(a != b);
        }

        [Fact]
        public void Comparisons_with_null_are_safe()
        {
            var a = new RomMPlatform { Name = "Game Boy Advance" };

            Assert.False(a == null);
            Assert.True(a != null);
            Assert.False(a.Equals((object)null));
            Assert.False(a.Equals((RomMPlatform)null));
        }

        [Fact]
        public void PlayniteName_prefers_display_name_when_available()
        {
            var platform = new RomMPlatform
            {
                Name = "gba",
                DisplayName = "Game Boy Advance",
            };

            Assert.Equal("Game Boy Advance", platform.PlayniteName);
        }

        [Fact]
        public void PlayniteName_falls_back_to_name_when_display_name_missing()
        {
            var platform = new RomMPlatform
            {
                Name = "Nintendo DS",
                DisplayName = "",
            };

            Assert.Equal("Nintendo DS", platform.PlayniteName);
        }
    }
}
