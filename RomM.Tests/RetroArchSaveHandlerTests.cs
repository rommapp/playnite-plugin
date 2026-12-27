using Playnite.SDK.Models;
using RomM.Saves;
using RomM.Saves.Handlers;
using System;
using System.IO;
using Xunit;

namespace RomM.Tests
{
    public class RetroArchSaveHandlerTests
    {
        // Playnite names its built-in RetroArch profiles after the core, and RetroArch names the
        // per-core save folder the same way, so the profile name is the value we want verbatim.
        [Fact]
        public void Core_name_of_a_builtin_profile_is_its_name()
        {
            var profile = new BuiltInEmulatorProfile { Name = "mGBA" };

            Assert.Equal("mGBA", RetroArchSaveHandler.ResolveCoreName(profile));
        }

        // A custom profile only carries the core in its libretro argument, as a dll path.
        [Theory]
        [InlineData("-L \"cores\\mgba_libretro.dll\" \"{ImagePath}\"", "mgba")]
        [InlineData("-L cores\\snes9x_libretro.dll \"{ImagePath}\"", "snes9x")]
        [InlineData("-f -L \"D:\\RetroArch\\cores\\gambatte_libretro.dll\"", "gambatte")]
        [InlineData("-L \".\\cores\\pcsx_rearmed_libretro_neon.dll\"", "pcsx_rearmed")]
        // A quoted path may contain spaces; stopping at the first one would name the core "Program".
        [InlineData(@"-L ""C:\Program Files\RetroArch\cores\mgba_libretro.dll""", "mgba")]
        public void Core_name_of_a_custom_profile_comes_from_the_libretro_argument(string args, string expected)
        {
            var profile = new CustomEmulatorProfile { Arguments = args };

            Assert.Equal(expected, RetroArchSaveHandler.ResolveCoreName(profile));
        }

        // No core name means the per-core folder is simply left out of the path, which is the
        // behaviour that existed before — not a reason to fail resolution.
        [Theory]
        [InlineData("\"{ImagePath}\"")]
        [InlineData("")]
        [InlineData(null)]
        public void Core_name_is_null_when_the_arguments_carry_none(string args)
        {
            Assert.Null(RetroArchSaveHandler.ResolveCoreName(new CustomEmulatorProfile { Arguments = args }));
        }

        [Fact]
        public void Core_name_is_null_without_a_profile()
        {
            Assert.Null(RetroArchSaveHandler.ResolveCoreName(null));
        }

        [Fact]
        public void Builtin_profile_without_a_name_yields_null()
        {
            Assert.Null(RetroArchSaveHandler.ResolveCoreName(new BuiltInEmulatorProfile { Name = "  " }));
        }
    }

    public class RetroArchSaveLocationTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        public RetroArchSaveLocationTests()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "info"));
            File.WriteAllText(Path.Combine(_dir, "info", "tgbdual_libretro.info"),
                "display_name = \"Nintendo - Game Boy / Color (TGB Dual)\"\ncorename = \"TGB Dual\"\n");
        }

        public void Dispose() => Directory.Delete(_dir, true);

        // Downloads a save and returns where it landed, relative to the RetroArch folder.
        private string DownloadTo(string arguments, string cfg)
        {
            if (cfg != null)
                File.WriteAllText(Path.Combine(_dir, "retroarch.cfg"), cfg);

            var target = new RetroArchSaveHandler().ResolveTarget(new SaveTargetRequest
            {
                EmulatorInstallDir = _dir,
                Profile = new CustomEmulatorProfile { Arguments = arguments },
                LaunchArguments = arguments,
                ContentPath = Path.Combine(_dir, "roms", "Game.gb"),
            });
            target.ApplyDownload(new byte[] { 1 }, null);
            return Assert.Single(Directory.GetFiles(_dir, "*.srm", SearchOption.AllDirectories)).Substring(_dir.Length + 1);
        }

        private const string Sorted = "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n";

        [Fact]
        public void Core_folder_is_named_by_the_info_file_not_the_dll()
        {
            Assert.Equal(@"saves\TGB Dual\Game.srm", DownloadTo(@"-L ""cores\tgbdual_libretro.dll""", Sorted));
        }

        [Fact]
        public void Core_folder_falls_back_to_the_dll_name_without_an_info_file()
        {
            Assert.Equal(@"saves\gambatte\Game.srm", DownloadTo(@"-L ""cores\gambatte_libretro.dll""", Sorted));
        }

        [Fact]
        public void A_retroarch_that_never_ran_uses_its_default_location()
        {
            Assert.Equal(@"saves\TGB Dual\Game.srm", DownloadTo(@"-L ""cores\tgbdual_libretro.dll""", null));
        }

        [Fact]
        public void Builtin_profile_whose_name_is_not_the_core_uses_the_info_file()
        {
            Assert.Equal("TGB Dual", RetroArchSaveHandler.CoreNameFromInfo(
                @"-L "".\cores\tgbdual_libretro.dll"" ""{ImagePath}""", Path.Combine(_dir, "info")));
        }
    }
}
