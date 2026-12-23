using System;
using System.IO;
using System.Text;
using Playnite.SDK.Models;
using RomM.Saves;
using RomM.Saves.Handlers;
using Xunit;

namespace RomM.Tests
{
    public class RetroArchPcsx2HandlerTests : IDisposable
    {
        private readonly string _dir;

        public RetroArchPcsx2HandlerTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { }
        }

        private string Path_(params string[] parts)
        {
            var path = _dir;
            foreach (var part in parts)
                path = Path.Combine(path, part);
            return path;
        }

        // PCSX2 reaches the handler through three different spellings: Playnite's built-in profile
        // ("PCSX2"), the .info file's core name ("LRPS2") and the core's runtime library name
        // ("ParaLLEl PS2") that RetroArch uses for its save folder.
        [Theory]
        [InlineData("PCSX2", true)]
        [InlineData("pcsx2", true)]
        [InlineData("LRPS2", true)]
        [InlineData("ParaLLEl PS2", true)]
        [InlineData("parallel-ps2", true)]
        [InlineData("mGBA", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Recognises_the_pcsx2_core_spellings(string coreName, bool expected)
        {
            Assert.Equal(expected, RetroArchSaveHandler.IsPcsx2Core(coreName));
        }

        // The folder RetroArch writes to is named after the core's runtime library name, not after
        // the Playnite profile. A decoy "pcsx2" folder must not win over the folder the core options
        // prove the core is using.
        [Fact]
        public void Prefers_the_folder_retroarchs_core_options_name()
        {
            var baseDir = CreateInstall("disabled");
            var saveRoot = Path.Combine(baseDir, "saves");
            Directory.CreateDirectory(Path.Combine(saveRoot, "pcsx2"));
            File.WriteAllBytes(Path.Combine(saveRoot, "pcsx2", "Game.ps2"), new byte[1]);

            Assert.Equal("ParaLLEl PS2", RetroArchSaveHandler.ResolvePcsx2CoreFolder(baseDir, saveRoot, null));
        }

        [Fact]
        public void Falls_back_to_an_existing_pcsx2_spelling_without_core_options()
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(Path.Combine(baseDir, "saves", "LRPS2"));

            Assert.Equal("LRPS2",
                RetroArchSaveHandler.ResolvePcsx2CoreFolder(baseDir, Path.Combine(baseDir, "saves"), null));
        }

        [Fact]
        public void Reads_the_per_core_option_over_the_global_one()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "retroarch-core-options.cfg"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");

            Assert.Equal("disabled",
                RetroArchSaveHandler.ReadPcsx2Option(baseDir, "ParaLLEl PS2", "Game", "pcsx2_shared_memory_cards"));
        }

        // RetroArch loads a game-specific .opt instead of the core/global options, so the guard has
        // to follow the value the core will actually use for this game.
        [Fact]
        public void Reads_the_game_specific_option_over_the_core_option()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "Game.opt"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        [Fact]
        public void Lets_a_game_specific_option_override_a_shared_card_core_option()
        {
            var baseDir = CreateInstall("enabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "Game.opt"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
        }

        // Shared cards send the game to system\pcsx2\memcards, so a per-game card the plugin writes
        // would never be read. Sync has to say so instead of silently copying the wrong file.
        [Fact]
        public void Refuses_to_sync_while_shared_memory_cards_are_enabled()
        {
            var baseDir = CreateInstall("enabled");
            var request = Request(baseDir);

            var target = new RetroArchSaveHandler().ResolveTarget(request);

            Assert.Null(target);
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        // An installed RetroArch keeps retroarch.cfg and config\<core>\<core>.opt under
        // %AppData%\RetroArch, not in the install directory. The options lookup has to follow the
        // config. Otherwise it finds nothing, assumes per-game cards, and syncs into a card that the
        // core never reads because it is still on shared cards.
        [Fact]
        public void Reads_shared_card_options_beside_a_config_outside_the_install_directory()
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(Path.Combine(baseDir, "saves", "ParaLLEl PS2"));

            var configDir = Path_("appdata", "RetroArch");
            var optionsFolder = Path.Combine(configDir, "config", "ParaLLEl PS2");
            Directory.CreateDirectory(optionsFolder);
            File.WriteAllText(Path.Combine(optionsFolder, "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");

            var cfgPath = Path.Combine(configDir, "retroarch.cfg");
            File.WriteAllText(cfgPath,
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n");

            var request = Request(baseDir);

            var target = new RetroArchSaveHandler().ResolveTarget(request, cfgPath);

            Assert.Null(target);
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        // The core folder name also comes from the options file. With the config under %AppData%,
        // a first download must still predict "ParaLLEl PS2" instead of failing because the
        // install directory has no options and no saves folder to search.
        [Fact]
        public void Creates_the_core_folder_from_options_beside_a_config_outside_the_install_directory()
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(baseDir);

            var configDir = Path_("appdata", "RetroArch");
            var optionsFolder = Path.Combine(configDir, "config", "ParaLLEl PS2");
            Directory.CreateDirectory(optionsFolder);
            File.WriteAllText(Path.Combine(optionsFolder, "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");

            var cfgPath = Path.Combine(configDir, "retroarch.cfg");
            File.WriteAllText(cfgPath,
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir), cfgPath);

            Assert.NotNull(target);
            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("abc")), null);

            Assert.True(File.Exists(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
        }

        [Fact]
        public void Resolves_the_card_under_the_core_folder_and_strips_the_trailer_on_download()
        {
            var baseDir = CreateInstall("disabled");
            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.IsType<Pcsx2MemoryCardSaveTarget>(target);
            Assert.Equal("Game.ps2", target.FileName);

            var card = Encoding.ASCII.GetBytes("a memory card");
            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(card), null);

            var cardPath = Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2");
            Assert.Equal(card, File.ReadAllBytes(cardPath));
        }

        // A download before the core has ever run has nowhere to go: the save root may exist but
        // no PCSX2 folder does, and guessing the profile name would create a folder RetroArch ignores.
        [Fact]
        public void Explains_that_the_core_has_not_created_its_folder_yet()
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(baseDir);
            File.WriteAllText(Path.Combine(baseDir, "retroarch.cfg"),
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("has not created", request.FailureReason);
        }

        // The first download can come before the game has ever run, so the saves tree may not exist
        // yet. The core options file already names the folder RetroArch will use, so the download
        // can create it instead of failing for lack of a directory.
        [Fact]
        public void Creates_the_core_folder_from_the_core_options_on_a_first_download()
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(baseDir);
            File.WriteAllText(Path.Combine(baseDir, "retroarch.cfg"),
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n");

            var optionsFolder = Path.Combine(baseDir, "config", "ParaLLEl PS2");
            Directory.CreateDirectory(optionsFolder);
            File.WriteAllText(Path.Combine(optionsFolder, "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("abc")), null);

            Assert.True(File.Exists(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
        }

        [Fact]
        public void Uses_an_existing_card_even_when_the_predicted_path_is_empty()
        {
            var baseDir = CreateInstall("disabled");
            var otherCoreFolder = Path.Combine(baseDir, "saves", "LRPS2");
            Directory.CreateDirectory(otherCoreFolder);
            File.WriteAllBytes(Path.Combine(otherCoreFolder, "Game.ps2"), Encoding.ASCII.GetBytes("abc"));

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.True(target.Exists);
            Assert.Equal("Game.ps2", target.FileName);

            // The fallback card has to be visible in the current core folder before negotiate,
            // because a no-op or an upload never writes it there later.
            Assert.Equal(Encoding.ASCII.GetBytes("abc"),
                File.ReadAllBytes(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
        }

        // The core options now name "ParaLLEl PS2", but a card may be left in the older "LRPS2"
        // folder. Reading it keeps the old progress visible for upload; a download, however, has
        // to land in the current folder or the running core would still start without the save.
        [Fact]
        public void Downloads_into_the_current_core_folder_even_when_an_older_card_exists()
        {
            var baseDir = CreateInstall("disabled");
            var oldFolder = Path.Combine(baseDir, "saves", "LRPS2");
            Directory.CreateDirectory(oldFolder);
            var oldCard = Path.Combine(oldFolder, "Game.ps2");
            File.WriteAllBytes(oldCard, Encoding.ASCII.GetBytes("old"));

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.True(target.Exists);

            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("new")), null);

            Assert.Equal(Encoding.ASCII.GetBytes("new"),
                File.ReadAllBytes(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
            Assert.Equal(Encoding.ASCII.GetBytes("old"), File.ReadAllBytes(oldCard));
        }

        // An old build's options file can be the most recently touched one. The launched core's
        // .info file names the folder it actually uses, so the shared-card guard and the download
        // must follow that folder instead of modification time.
        [Fact]
        public void Follows_the_launched_core_instead_of_the_newest_options_file()
        {
            var baseDir = CreateInstall("disabled");

            var oldFolder = Path.Combine(baseDir, "config", "LRPS2");
            Directory.CreateDirectory(oldFolder);
            var oldOptions = Path.Combine(oldFolder, "LRPS2.opt");
            File.WriteAllText(oldOptions, "pcsx2_shared_memory_cards = \"enabled\"\n");
            File.SetLastWriteTimeUtc(oldOptions, DateTime.UtcNow.AddHours(1));

            var infoFolder = Path.Combine(baseDir, "info");
            Directory.CreateDirectory(infoFolder);
            File.WriteAllText(Path.Combine(infoFolder, "pcsx2_libretro.info"),
                "display_name = \"Sony - PlayStation 2\"\ncorename = \"ParaLLEl PS2\"\n");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("abc")), null);

            Assert.True(File.Exists(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
            Assert.False(File.Exists(Path.Combine(baseDir, "saves", "LRPS2", "Game.ps2")));
        }

        // The .info file can name a core differently from the library name RetroArch files its options
        // under. A leftover save folder with the .info spelling must not win over the options.
        [Fact]
        public void Prefers_the_only_options_folder_over_a_leftover_folder_named_like_the_info_file()
        {
            var baseDir = CreateInstall("disabled");
            Directory.CreateDirectory(Path.Combine(baseDir, "saves", "LRPS2"));

            var infoFolder = Path.Combine(baseDir, "info");
            Directory.CreateDirectory(infoFolder);
            File.WriteAllText(Path.Combine(infoFolder, "pcsx2_libretro.info"), "corename = \"LRPS2\"\n");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
            target.ApplyDownload(Encoding.ASCII.GetBytes("abc"), null);

            Assert.True(File.Exists(Path.Combine(baseDir, "saves", "ParaLLEl PS2", "Game.ps2")));
            Assert.False(File.Exists(Path.Combine(baseDir, "saves", "LRPS2", "Game.ps2")));
        }

        // RetroArch also loads options saved for a whole content folder, after the game's own file
        // and instead of the core's.
        [Fact]
        public void Reads_the_content_folder_option_over_the_core_option()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "ps2.opt"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");

            var request = Request(baseDir);
            request.ContentPath = Path.Combine(baseDir, "roms", "ps2", "Game.iso");

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        [Fact]
        public void Reads_the_hardcore_setting_from_a_content_folder_override()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "ps2.cfg"),
                "cheevos_hardcore_mode_enable = \"false\"\n");
            var cfg = RetroArchConfig.Parse(
                "cheevos_enable = \"true\"\ncheevos_hardcore_mode_enable = \"true\"\n");

            Assert.False(RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, baseDir, "ParaLLEl PS2", "Game", "ps2"));
            Assert.True(RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, baseDir, "ParaLLEl PS2", "Game", "other"));
        }

        [Theory]
        [InlineData("true", "true", true)]
        [InlineData("true", "false", false)]
        [InlineData("false", "true", false)]
        public void Detects_hardcore_only_while_achievements_are_on(string hardcore, string achievements, bool expected)
        {
            var cfg = RetroArchConfig.Parse(
                "cheevos_hardcore_mode_enable = \"" + hardcore + "\"\ncheevos_enable = \"" + achievements + "\"\n");

            Assert.Equal(expected,
                RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, _dir, "ParaLLEl PS2", "Game"));
        }

        // RetroArch applies the game's override on top of the core's, and both on top of retroarch.cfg.
        [Fact]
        public void Reads_the_hardcore_setting_from_the_most_specific_override()
        {
            var baseDir = CreateInstall("disabled");
            var overrides = Path.Combine(baseDir, "config", "ParaLLEl PS2");
            File.WriteAllText(Path.Combine(overrides, "ParaLLEl PS2.cfg"), "cheevos_hardcore_mode_enable = \"false\"\n");
            File.WriteAllText(Path.Combine(overrides, "Game.cfg"), "cheevos_hardcore_mode_enable = \"true\"\n");
            var cfg = RetroArchConfig.Parse(
                "cheevos_enable = \"true\"\ncheevos_hardcore_mode_enable = \"true\"\n");

            Assert.True(RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, baseDir, "ParaLLEl PS2", "Game"));
            Assert.False(RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, baseDir, "ParaLLEl PS2", "Other game"));

            cfg["auto_overrides_enable"] = "false";
            Assert.True(RetroArchSaveHandler.IsRetroArchHardcoreEnabled(cfg, baseDir, "ParaLLEl PS2", "Other game"));
        }

        // The core shares its cards by default, so an install that never saved the option is on
        // shared cards and would not read a per-game one.
        [Fact]
        public void Refuses_to_sync_when_the_shared_card_option_was_never_saved()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "ParaLLEl PS2.opt"),
                "pcsx2_renderer = \"Auto\"\n");

            // RetroArch ignores the global file once a per-core one exists.
            File.WriteAllText(Path.Combine(baseDir, "retroarch-core-options.cfg"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        [Fact]
        public void Reads_options_from_the_configured_config_directory()
        {
            var baseDir = CreateInstall("disabled");
            var configDirectory = Path_("my configs");
            Directory.CreateDirectory(Path.Combine(configDirectory, "ParaLLEl PS2"));
            File.WriteAllText(Path.Combine(configDirectory, "ParaLLEl PS2", "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");
            File.AppendAllText(Path.Combine(baseDir, "retroarch.cfg"),
                "rgui_config_directory = \"" + configDirectory + "\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        [Fact]
        public void Reads_only_the_global_options_when_retroarch_is_set_to_use_them()
        {
            var baseDir = CreateInstall("disabled");
            File.WriteAllText(Path.Combine(baseDir, "retroarch-core-options.cfg"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");
            File.AppendAllText(Path.Combine(baseDir, "retroarch.cfg"), "global_core_options = \"true\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        [Fact]
        public void Ignores_a_game_specific_option_file_when_retroarch_does()
        {
            var baseDir = CreateInstall("enabled");
            File.WriteAllText(Path.Combine(baseDir, "config", "ParaLLEl PS2", "Game.opt"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");
            File.AppendAllText(Path.Combine(baseDir, "retroarch.cfg"), "game_specific_options = \"false\"\n");

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(Request(baseDir)));
        }

        // With options for more than one PS2 build and nothing tying either to the launched core,
        // writing into either folder can leave the running core without the save. Refuse with an
        // explanation instead of following the newest file.
        [Fact]
        public void Refuses_to_guess_between_several_pcsx2_core_folders()
        {
            var baseDir = CreateInstall("disabled");

            var oldFolder = Path.Combine(baseDir, "config", "LRPS2");
            Directory.CreateDirectory(oldFolder);
            var oldOptions = Path.Combine(oldFolder, "LRPS2.opt");
            File.WriteAllText(oldOptions, "pcsx2_shared_memory_cards = \"disabled\"\n");
            File.SetLastWriteTimeUtc(oldOptions, DateTime.UtcNow.AddHours(1));

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("more than one PS2 core", request.FailureReason);
        }

        // sort_savefiles_enable = false is a valid layout: the card sits directly in the save
        // directory and there is no core folder to discover. Sync must still work.
        [Fact]
        public void Syncs_an_unsorted_card_directly_in_the_save_directory()
        {
            var baseDir = CreateUnsortedInstall("disabled");
            Directory.CreateDirectory(Path.Combine(baseDir, "saves"));
            var card = Path.Combine(baseDir, "saves", "Game.ps2");
            File.WriteAllBytes(card, Encoding.ASCII.GetBytes("card"));

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
            Assert.True(target.Exists);
            Assert.Equal("Game.ps2", target.FileName);

            using (var prepared = target.PrepareUpload())
            {
                Assert.Equal(Encoding.ASCII.GetBytes("card"),
                    Pcsx2MemoryCard.StripTrailer(File.ReadAllBytes(prepared.FilePath)));
            }

            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("new")), null);

            Assert.Equal(Encoding.ASCII.GetBytes("new"), File.ReadAllBytes(card));
        }

        [Fact]
        public void Downloads_an_unsorted_card_when_the_save_directory_is_empty()
        {
            var baseDir = CreateUnsortedInstall("disabled");

            var target = new RetroArchSaveHandler().ResolveTarget(Request(baseDir));

            Assert.NotNull(target);
            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("new")), null);

            Assert.Equal(Encoding.ASCII.GetBytes("new"),
                File.ReadAllBytes(Path.Combine(baseDir, "saves", "Game.ps2")));
        }

        // Without a core folder the option comes from retroarch-core-options.cfg, and the
        // shared-card guard has to keep working from there.
        [Fact]
        public void Reads_the_global_shared_card_option_for_an_unsorted_setup()
        {
            var baseDir = CreateUnsortedInstall("enabled");
            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("Shared Memory Cards", request.FailureReason);
        }

        // Unsorted saves do not need a core save folder, but multiple .opt folders without a
        // launched-core hint make the shared-card option unknowable. Do not silently fall back to
        // the global setting because it might be overridden by the active core's .opt.
        [Fact]
        public void Refuses_unsorted_sync_when_multiple_core_option_folders_cannot_be_disambiguated()
        {
            var baseDir = CreateUnsortedInstall("disabled");
            var firstFolder = Path.Combine(baseDir, "config", "LRPS2");
            var secondFolder = Path.Combine(baseDir, "config", "ParaLLEl PS2");
            Directory.CreateDirectory(firstFolder);
            Directory.CreateDirectory(secondFolder);
            File.WriteAllText(Path.Combine(firstFolder, "LRPS2.opt"),
                "pcsx2_shared_memory_cards = \"disabled\"\n");
            File.WriteAllText(Path.Combine(secondFolder, "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"enabled\"\n");

            var request = Request(baseDir);

            Assert.Null(new RetroArchSaveHandler().ResolveTarget(request));
            Assert.Contains("more than one PS2 core", request.FailureReason);
            Assert.Contains("LRPS2", request.FailureReason);
            Assert.Contains("ParaLLEl PS2", request.FailureReason);
        }

        private SaveTargetRequest Request(string baseDir)
        {
            return new SaveTargetRequest
            {
                EmulatorInstallDir = baseDir,
                Profile = new BuiltInEmulatorProfile { Name = "PCSX2" },
                ContentPath = Path.Combine(baseDir, "roms", "Game", "Game.iso"),
            };
        }

        /// <summary>
        /// A RetroArch install that keeps PS2 cards directly in the save directory (no per-core
        /// sorting) and records the shared-card option in the global core options file.
        /// </summary>
        private string CreateUnsortedInstall(string sharedMemoryCards)
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(baseDir);

            File.WriteAllText(Path.Combine(baseDir, "retroarch.cfg"),
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"false\"\n");

            File.WriteAllText(Path.Combine(baseDir, "retroarch-core-options.cfg"),
                "pcsx2_shared_memory_cards = \"" + sharedMemoryCards + "\"\n");

            return baseDir;
        }

        /// <summary>
        /// A RetroArch install whose saves are sorted by core and whose PCSX2 core options name the
        /// folder the core actually writes to.
        /// </summary>
        private string CreateInstall(string sharedMemoryCards)
        {
            var baseDir = Path_("retroarch");
            Directory.CreateDirectory(baseDir);

            File.WriteAllText(Path.Combine(baseDir, "retroarch.cfg"),
                "savefile_directory = \":\\saves\"\nsort_savefiles_enable = \"true\"\n");

            var optionsFolder = Path.Combine(baseDir, "config", "ParaLLEl PS2");
            Directory.CreateDirectory(optionsFolder);
            File.WriteAllText(Path.Combine(optionsFolder, "ParaLLEl PS2.opt"),
                "pcsx2_shared_memory_cards = \"" + sharedMemoryCards + "\"\n");

            Directory.CreateDirectory(Path.Combine(baseDir, "saves", "ParaLLEl PS2"));

            return baseDir;
        }
    }
}
