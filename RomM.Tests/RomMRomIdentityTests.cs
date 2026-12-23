using System.Collections.Generic;
using RomM.Games;
using RomM.Models.RomM.Rom;
using Xunit;

namespace RomM.Tests
{
    public class RomMRomIdentityTests
    {
        private static RomMRom Rom(string name, string fsName) => new RomMRom { Id = 5, Name = name, FileName = fsName };

        private static RomMRomLocal Sidecar(string name, string fileName, string folderName = null) => new RomMRomLocal
        {
            Name = name,
            ROMVersions = new List<RomMRevision>
            {
                new RomMRevision { Id = 5, FileName = fileName, FolderName = folderName }
            }
        };

        [Fact]
        public void Same_name_is_the_same_rom()
        {
            Assert.True(RomMRomIdentity.IsSameRom(Rom("Zelda", "Zelda v2.zip"), Sidecar("Zelda", "Zelda.zip"), "My Zelda"));
        }

        [Fact]
        public void Renamed_rom_is_recognised_by_its_folder()
        {
            // A nested single file that gained a second version: the download name changes, the folder does not.
            Assert.True(RomMRomIdentity.IsSameRom(Rom("Zelda II", "Zelda"), Sidecar("Zelda", "Zelda (USA).nes", "Zelda"), "Zelda"));
        }

        [Fact]
        public void Renamed_single_file_rom_is_recognised_by_its_file()
        {
            Assert.True(RomMRomIdentity.IsSameRom(Rom("Zelda II", "Zelda.nes"), Sidecar("Zelda", "Zelda.nes"), "Zelda"));
        }

        [Fact]
        public void Reused_id_is_a_different_rom()
        {
            Assert.False(RomMRomIdentity.IsSameRom(Rom("Mario", "Mario.nes"), Sidecar("Zelda", "Zelda.nes"), "Zelda"));
        }

        [Fact]
        public void Game_name_decides_when_there_is_no_sidecar()
        {
            Assert.True(RomMRomIdentity.IsSameRom(Rom("Zelda", "Zelda.nes"), null, "Zelda"));
            Assert.False(RomMRomIdentity.IsSameRom(Rom("Mario", "Mario.nes"), null, "Zelda"));
        }

        [Fact]
        public void Missing_names_never_match()
        {
            Assert.False(RomMRomIdentity.IsSameRom(Rom(null, null), Sidecar(null, null), null));
        }
    }
}
