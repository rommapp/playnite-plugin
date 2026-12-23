using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RomM.Saves.Handlers
{
    /// <summary>
    /// RetroArch's battery saves. The location comes out of retroarch.cfg rather than being fixed,
    /// so the file is found by reading the emulator's own configuration and then, if that path is
    /// empty, by looking for the save the emulator already wrote.
    ///
    /// The save is named after the ROM, not after any platform identifier, which is why this
    /// handler needs no title id and works for every core.
    /// </summary>
    internal sealed class RetroArchSaveHandler : ISaveHandler
    {
        public string EmulatorTag => "retroarch";

        // Playnite's own definition first, then the name the user gave it. Deliberately no probe for
        // retroarch.exe on disk: the only path available here is the unexpanded InstallDir, which is
        // "{PlayniteDir}\..." on a portable install and never exists.
        public bool CanHandle(Emulator emulator)
        {
            if (emulator == null)
                return false;

            if (string.Equals(emulator.BuiltInConfigId, "retroarch", StringComparison.OrdinalIgnoreCase))
                return true;

            return !string.IsNullOrEmpty(emulator.Name) &&
                   emulator.Name.IndexOf("retroarch", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public SaveTarget ResolveTarget(SaveTargetRequest request)
        {
            return ResolveTarget(request, request == null ? null : FindConfig(request.EmulatorInstallDir));
        }

        /// <summary>
        /// Resolves the save against an already-located retroarch.cfg. The public entry point
        /// discovers the file; this overload exists so the layout where RetroArch keeps its config
        /// under %AppData%\RetroArch can be exercised without touching the real profile.
        /// </summary>
        internal SaveTarget ResolveTarget(SaveTargetRequest request, string cfgPath)
        {
            try
            {
                if (string.IsNullOrEmpty(request.ContentPath))
                    return null;

                // The service hands over an install directory with Playnite's variables already
                // resolved: on a portable install Emulator.InstallDir still reads "{PlayniteDir}\..."
                // and every path built from it -- the config lookup, the ':' base-directory token --
                // would point at a folder that does not exist.
                var baseDir = request.EmulatorInstallDir;

                var cfg = cfgPath != null
                    ? RetroArchConfig.Parse(File.ReadAllText(cfgPath))
                    : new Dictionary<string, string>();

                // Core options live beside retroarch.cfg: in the install directory on a portable
                // build, under %AppData%\RetroArch on an installed one. Reading them from the
                // install directory alone misses the shared-card guard in the latter layout, and
                // sync would write a per-game card the core never reads.
                var configRoot = cfgPath != null ? Path.GetDirectoryName(cfgPath) : null;
                if (string.IsNullOrEmpty(configRoot))
                    configRoot = baseDir;

                // LRPS2 keeps PS2 saves in its own per-game memory card rather than RetroArch's
                // .srm, and Argosy's trailer makes the file format differ from a plain SRAM dump.
                if (IsPcsx2Core(ResolveCoreName(request.Profile)))
                    return ResolvePcsx2Target(request, cfg, baseDir, configRoot);

                var saveRoot = RetroArchConfig.ResolveSaveBaseDirectory(cfg, request.ContentPath, baseDir);

                // With sort_savefiles_enable the save sits in a folder named after the running core.
                // Resolving without that name only matters once a download has to create the file:
                // it would land beside the core folders instead of inside the right one, where
                // RetroArch never looks, and the game would start over on a save that is present.
                var coreRoot = RetroArchConfig.ResolveCoreFolderRoot(cfg, request.ContentPath, baseDir);
                var coreName = MatchExistingCoreFolder(coreRoot, ResolveCoreName(request.Profile));

                var expectedPath = RetroArchConfig.ResolveSaveFilePath(cfg, request.ContentPath, coreName, baseDir);
                if (string.IsNullOrEmpty(expectedPath))
                    return null;

                // The configured path is where RetroArch *would* write. When nothing is there, the
                // save may still exist under a subfolder we did not model, so fall back to
                // searching for it by ROM name before assuming there is none.
                var existing = File.Exists(expectedPath)
                    ? expectedPath
                    : FindExistingSave(saveRoot, Path.GetFileNameWithoutExtension(request.ContentPath));

                return new FileSaveTarget(EmulatorTag, expectedPath, existing);
            }
            catch (Exception ex)
            {
                request.Logger?.Error(ex, $"[SaveSync] Failed to resolve RetroArch save path for {request.Game?.Name}.");
                return null;
            }
        }

        /// <summary>
        /// Locates the per-game memory card LRPS2 writes when "Shared Memory Cards" is off. The card
        /// is a bare <c>&lt;rom&gt;.ps2</c> under RetroArch's save directory, which is the same
        /// place its .srm saves live -- but the core folder is named after the core's runtime
        /// library name ("ParaLLEl PS2"), which Playnite's profile name ("PCSX2") does not match.
        /// Treating the profile name as the folder is what put the old .srm somewhere RetroArch
        /// never read, so the folder is taken from RetroArch's own artefacts instead.
        /// </summary>
        private SaveTarget ResolvePcsx2Target(
            SaveTargetRequest request,
            IDictionary<string, string> cfg,
            string baseDir,
            string configRoot)
        {
            var saveRoot = RetroArchConfig.ResolveCoreFolderRoot(cfg, request.ContentPath, baseDir);
            var gameName = Path.GetFileNameWithoutExtension(request.ContentPath);
            var contentDirName = Path.GetFileName(Path.GetDirectoryName(request.ContentPath) ?? string.Empty);

            // RetroArch can keep core options, overrides and .info files outside its usual folders.
            // Reading only the usual ones would miss the options the core loads. A folder that does
            // not exist yet holds nothing, so the usual one still applies.
            var configDirectory = ExistingDirectory(
                RetroArchConfig.ResolvePathSetting(cfg, "rgui_config_directory", baseDir));
            var infoDirectory = ExistingDirectory(
                RetroArchConfig.ResolvePathSetting(cfg, "libretro_info_path", baseDir));

            // Which core build is running is decided by that core, never by which options file was
            // touched last: an old build's file being newer must not steer the shared-card guard or
            // the download destination to a folder the launched core never reads.
            var launchedFolder = FindLaunchedPcsx2CoreFolder(baseDir, request.Profile, infoDirectory);
            var coreFolder = ResolvePcsx2CoreFolder(configRoot, saveRoot, launchedFolder, configDirectory);
            var optionFolders = FindPcsx2OptionFolders(configRoot, configDirectory);
            var coreFolders = FindPcsx2CoreFolders(configRoot, saveRoot, configDirectory);
            var sortingByCore = RetroArchConfig.SortsSaveFilesByCore(cfg);
            var optionsAreAmbiguous = coreFolder == null && optionFolders.Count > 1;

            // A save folder is only required when sort_savefiles_enable is on. However, the active
            // options folder must still be known: without it we could miss Shared Memory Cards being
            // enabled in one of several core .opt files and sync a card the running core ignores.
            if (optionsAreAmbiguous || (sortingByCore && coreFolder == null))
            {
                var ambiguousFolders = optionsAreAmbiguous ? optionFolders : coreFolders;
                if (ambiguousFolders.Count > 1)
                {
                    request.FailureReason =
                        "RetroArch has options or saves for more than one PS2 core build (" +
                        string.Join(", ", ambiguousFolders) + "), so it is not clear which folder this game uses. " +
                        "Remove the folder of the core you no longer use, or make the launched core identifiable, then sync again.";
                    request.Logger?.Warn(
                        $"[SaveSync] {request.Game?.Name}: several PCSX2 core folders exist and none can be tied to the launched core.");
                }
                else
                {
                    request.FailureReason =
                        $"RetroArch has not created the save folder for its PCSX2 core yet, so there is nowhere for " +
                        $"{request.Game?.Name}'s memory card to go. Launch the game once with per-game memory cards enabled, then sync again.";
                    request.Logger?.Warn(
                        $"[SaveSync] {request.Game?.Name}: no PCSX2 save folder under '{saveRoot}' to place a memory card in.");
                }

                return null;
            }

            // An options file for the game or its content folder is loaded instead of the
            // core/global one, so the guard has to read the same value the core will actually use.
            // The core shares its cards unless the option says "disabled", so an option that was
            // never written means shared cards too.
            var sharedCards = ReadPcsx2Option(
                configRoot, coreFolder, gameName, "pcsx2_shared_memory_cards", contentDirName, configDirectory, cfg,
                RetroArchConfig.ResolvePathSetting(cfg, "core_options_path", baseDir));
            if (!string.Equals(sharedCards, "disabled", StringComparison.OrdinalIgnoreCase))
            {
                request.FailureReason =
                    "RetroArch is using shared PS2 memory cards, so it never reads the per-game card this save would sync. " +
                    "Set 'Shared Memory Cards (Restart)' to disabled in the PCSX2 core options and sync again.";
                request.Logger?.Warn(
                    $"[SaveSync] {request.Game?.Name}: PS2 save sync is off because pcsx2_shared_memory_cards is " +
                    (sharedCards == null ? "not set, which means enabled." : "enabled."));
                return null;
            }

            var hardcore = IsRetroArchHardcoreEnabled(
                cfg, configRoot, coreFolder, gameName, contentDirName, configDirectory);
            request.Logger?.Info(
                $"[SaveSync] {request.Game?.Name}: PS2 hardcore marker {(hardcore ? "enabled" : "disabled")} (cheevos_hardcore_mode_enable).");

            var expectedPath = RetroArchConfig.ResolveSaveFilePath(
                cfg, request.ContentPath, coreFolder, baseDir, Pcsx2MemoryCard.SaveExtension);
            if (string.IsNullOrEmpty(expectedPath))
                return null;

            // The configured path is where the core *would* write. When nothing is there, the card
            // may still exist under a folder we did not predict (a different core build names its
            // folder differently), so search by ROM name before assuming there is none. The found
            // card is only the read source: the target still writes downloads to the configured
            // path, so they land in the folder the current configuration says the core reads.
            var existing = File.Exists(expectedPath)
                ? expectedPath
                : FindExistingSave(saveRoot, gameName, Pcsx2MemoryCard.SaveExtension);

            return new Pcsx2MemoryCardSaveTarget(EmulatorTag, expectedPath, existing, hardcore);
        }

        /// <summary>
        /// The folder under the save root that RetroArch is using for the PCSX2 core, or null when
        /// it cannot be told apart from another core build.
        ///
        /// RetroArch names <c>config\&lt;core&gt;\&lt;core&gt;.opt</c> and <c>saves\&lt;core&gt;</c>
        /// with the same library name, and the PCSX2 core's options are recognisable by their
        /// <c>pcsx2_</c> keys. A profile name ("PCSX2") or a stale .info name ("LRPS2") would name
        /// the wrong folder, so the launched core's own .info is only used when the folder it names
        /// actually exists.
        /// </summary>
        internal static string ResolvePcsx2CoreFolder(string configRoot, string saveRoot)
        {
            return ResolvePcsx2CoreFolder(configRoot, saveRoot, null);
        }

        /// <summary>
        /// Resolves the core folder with an optional name taken from the launched core's .info file.
        /// An install that has been through more than one PS2 core build keeps several option and
        /// save folders; picking the newest file would let a stale build decide the shared-card
        /// guard and the download folder. The launched core wins, then a single remaining folder;
        /// several unexplained folders are reported as ambiguous instead of guessed.
        ///
        /// The .info name can differ from the runtime library name RetroArch files things under, so
        /// a save folder that merely matches it does not outrank the only folder with core options.
        /// </summary>
        internal static string ResolvePcsx2CoreFolder(
            string configRoot, string saveRoot, string launchedFolder, string configDirectory = null)
        {
            var optionFolders = FindPcsx2OptionFolders(configRoot, configDirectory);
            var saveFolders = FindPcsx2SaveFolders(saveRoot);

            if (!string.IsNullOrEmpty(launchedFolder))
            {
                var evidence = optionFolders.Count == 1 ? optionFolders : optionFolders.Concat(saveFolders);
                var launched = evidence
                    .FirstOrDefault(f => string.Equals(f, launchedFolder, StringComparison.OrdinalIgnoreCase));

                if (launched != null)
                    return launched;
            }

            var candidates = optionFolders
                .Concat(saveFolders)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (candidates.Count == 0)
                return null;

            if (candidates.Count == 1)
                return candidates[0];

            // Exactly one folder still holds core options: that is the build RetroArch actually
            // ran. A folder without options is not proof of anything (it can be an empty leftover
            // from an older layout), so it must not win here.
            if (optionFolders.Count == 1)
                return optionFolders[0];

            // Options for several builds with no way to tell which one was launched. Returning one
            // would write the card where the running core may never look, so let the caller report
            // the ambiguity.
            if (optionFolders.Count > 1)
                return null;

            // No options at all, but several save folders: only one the core has written cards into
            // is evidence of use.
            var withCards = candidates
                .Where(f => ContainsPcsx2Card(Path.Combine(saveRoot, f)))
                .ToList();

            return withCards.Count == 1 ? withCards[0] : null;
        }

        private static List<string> FindPcsx2SaveFolders(string saveRoot)
        {
            var folders = new List<string>();
            if (string.IsNullOrEmpty(saveRoot) || !Directory.Exists(saveRoot))
                return folders;

            try
            {
                folders.AddRange(Directory.EnumerateDirectories(saveRoot)
                    .Select(Path.GetFileName)
                    .Where(IsPcsx2FolderName));
            }
            catch
            {
                // An unreadable saves tree only costs the folder hint, not the sync.
            }

            return folders;
        }

        private static List<string> FindPcsx2CoreFolders(string configRoot, string saveRoot, string configDirectory)
        {
            return FindPcsx2OptionFolders(configRoot, configDirectory)
                .Concat(FindPcsx2SaveFolders(saveRoot))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        internal static bool IsPcsx2Core(string coreName)
        {
            var normalized = NormalizeCoreName(coreName);
            if (string.IsNullOrEmpty(normalized))
                return false;

            return Pcsx2CoreNames.Any(n => string.Equals(n, normalized, StringComparison.Ordinal));
        }

        /// <summary>
        /// The library name the launched core reports, taken from the .info file RetroArch loads
        /// alongside that core. This is the same name RetroArch uses for its config and save
        /// folders, so it ties the options to the running build. Null when the profile does not
        /// identify a core or the install has no matching .info file.
        /// </summary>
        internal static string FindLaunchedPcsx2CoreFolder(
            string installDir, EmulatorProfile profile, string infoDirectory = null)
        {
            var coreName = ResolveCoreName(profile);
            if (string.IsNullOrEmpty(coreName) || string.IsNullOrEmpty(installDir))
                return null;

            var infoFile = FindCoreInfoFile(infoDirectory ?? Path.Combine(installDir, "info"), coreName);
            if (infoFile == null)
                return null;

            var libraryName = ReadInfoValue(infoFile, "corename");
            return IsPcsx2FolderName(libraryName) ? libraryName : null;
        }

        private static string FindCoreInfoFile(string infoRoot, string coreName)
        {
            if (!Directory.Exists(infoRoot))
                return null;

            var normalized = NormalizeCoreName(coreName);
            if (string.IsNullOrEmpty(normalized))
                return null;

            try
            {
                foreach (var file in Directory.EnumerateFiles(infoRoot, "*.info"))
                {
                    var stem = Path.GetFileNameWithoutExtension(file);
                    if (stem.EndsWith("_libretro", StringComparison.OrdinalIgnoreCase))
                        stem = stem.Substring(0, stem.Length - "_libretro".Length);

                    if (string.Equals(NormalizeCoreName(stem), normalized, StringComparison.Ordinal))
                        return file;
                }
            }
            catch
            {
                // No readable info means no launched-core hint, not a failed sync.
            }

            return null;
        }

        private static string ReadInfoValue(string path, string key)
        {
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var rest = trimmed.Substring(key.Length).TrimStart();
                    if (rest.Length == 0 || rest[0] != '=')
                        continue;

                    var value = rest.Substring(1).Trim();
                    if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                        value = value.Substring(1, value.Length - 2);

                    return value;
                }
            }
            catch
            {
                // Treated as "no value".
            }

            return null;
        }

        /// <summary>
        /// Reads a PCSX2 core option, preferring the per-core file over the global one exactly as
        /// RetroArch does. Null when the option was never written, which leaves the core on its
        /// own default.
        /// </summary>
        internal static string ReadPcsx2Option(string configRoot, string key)
        {
            return ReadPcsx2Option(configRoot, null, null, key);
        }

        /// <summary>
        /// Detects RetroArch achievements hardcore mode for the given game/core. Mirrors the
        /// override precedence RetroArch uses: game override cfg, then content folder override cfg,
        /// then core override cfg, then the main retroarch.cfg. Missing/unknown values default to false so
        /// casual saves are never marked as hardcore by accident.
        /// </summary>
        internal static bool IsRetroArchHardcoreEnabled(
            IDictionary<string, string> cfg, string configRoot, string coreFolder, string gameName,
            string contentDirName = null, string configDirectory = null)
        {
            // Without a core folder no override file is read, which is what this setting asks for.
            if (IsSetTo(cfg, "auto_overrides_enable", "false"))
                coreFolder = null;

            var hardcore = ReadRetroArchCfgOption(
                configRoot, coreFolder, gameName, "cheevos_hardcore_mode_enable", contentDirName, configDirectory);
            if (hardcore == null && cfg != null && cfg.TryGetValue("cheevos_hardcore_mode_enable", out var globalHardcore))
                hardcore = globalHardcore;

            if (!string.Equals(hardcore, "true", StringComparison.OrdinalIgnoreCase))
                return false;

            // Hardcore has no effect when achievements are disabled; don't mark a casual save as hardcore.
            var cheevosEnabled = ReadRetroArchCfgOption(
                configRoot, coreFolder, gameName, "cheevos_enable", contentDirName, configDirectory);
            if (cheevosEnabled == null && cfg != null && cfg.TryGetValue("cheevos_enable", out var globalCheevosEnabled))
                cheevosEnabled = globalCheevosEnabled;

            return string.Equals(cheevosEnabled, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Reads a RetroArch cfg option with per-game, per-content-folder and per-core override
        /// precedence. An override file, when present, is authoritative for keys it defines (a
        /// missing key falls back to the next file and finally the main config), matching
        /// RetroArch's config-override behavior.
        /// </summary>
        internal static string ReadRetroArchCfgOption(
            string configRoot, string coreFolder, string gameName, string key, string contentDirName = null,
            string configDirectory = null)
        {
            if (string.IsNullOrEmpty(configRoot) || string.IsNullOrEmpty(coreFolder))
                return null;

            var coreDir = Path.Combine(ConfigDirectory(configRoot, configDirectory), coreFolder);
            if (!Directory.Exists(coreDir))
                return null;

            foreach (var overrideName in new[] { gameName, contentDirName })
            {
                var overrideFile = FindCfgFile(coreDir, overrideName);
                if (overrideFile == null)
                    continue;

                var overrideCfg = RetroArchConfig.Parse(File.ReadAllText(overrideFile));
                if (overrideCfg.TryGetValue(key, out var overrideValue) && !string.IsNullOrEmpty(overrideValue))
                    return overrideValue;
            }

            var coreFile = FindCoreCfgFile(coreDir);
            if (coreFile != null)
            {
                var coreCfg = RetroArchConfig.Parse(File.ReadAllText(coreFile));
                if (coreCfg.TryGetValue(key, out var coreValue) && !string.IsNullOrEmpty(coreValue))
                    return coreValue;
            }

            return null;
        }

        private static string FindCfgFile(string folder, string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var exact = Path.Combine(folder, name + ".cfg");
            return File.Exists(exact) ? exact : null;
        }

        private static string FindCoreCfgFile(string folder)
        {
            try
            {
                var dirName = Path.GetFileName(folder);
                if (!string.IsNullOrEmpty(dirName))
                {
                    var exact = Path.Combine(folder, dirName + ".cfg");
                    if (File.Exists(exact))
                        return exact;
                }
            }
            catch
            {
                // Treat as missing.
            }

            return null;
        }

        /// <summary>
        /// Reads a PCSX2 option for a specific core folder and game. RetroArch loads a game-specific
        /// .opt <em>instead of</em> the core and global files, or failing that one named after the
        /// content's folder, so when one exists its contents are authoritative -- a missing key
        /// means the core's default, not "look in another build's file". Without either the
        /// per-core file is loaded instead of the global one, which only applies while no per-core
        /// file exists. <paramref name="cfg"/> can turn the game and folder files off
        /// (game_specific_options) or make the global file the only one (global_core_options).
        /// </summary>
        internal static string ReadPcsx2Option(
            string configRoot, string coreFolder, string gameName, string key, string contentDirName = null,
            string configDirectory = null, IDictionary<string, string> cfg = null, string globalOptionsPath = null)
        {
            var optionFolder = string.IsNullOrEmpty(coreFolder)
                ? SinglePcsx2OptionFolder(configRoot, configDirectory)
                : Path.Combine(ConfigDirectory(configRoot, configDirectory), coreFolder);
            var overrideNames = IsSetTo(cfg, "game_specific_options", "false")
                ? new string[0]
                : new[] { gameName, contentDirName };

            if (!string.IsNullOrEmpty(optionFolder) && Directory.Exists(optionFolder))
            {
                foreach (var overrideName in overrideNames)
                {
                    var overrideFile = FindOptionFile(optionFolder, overrideName);
                    if (overrideFile == null || !ContainsPcsx2Option(overrideFile))
                        continue;

                    var overrideOptions = RetroArchConfig.Parse(File.ReadAllText(overrideFile));
                    return overrideOptions.TryGetValue(key, out var overrideValue) && !string.IsNullOrEmpty(overrideValue)
                        ? overrideValue
                        : null;
                }

                var coreFile = IsSetTo(cfg, "global_core_options", "true") ? null : FindCoreOptionFile(optionFolder);
                if (coreFile != null)
                {
                    var coreOptions = RetroArchConfig.Parse(File.ReadAllText(coreFile));
                    return coreOptions.TryGetValue(key, out var coreValue) && !string.IsNullOrEmpty(coreValue)
                        ? coreValue
                        : null;
                }
            }

            if (!string.IsNullOrEmpty(configRoot) || !string.IsNullOrEmpty(globalOptionsPath))
            {
                var globalPath = string.IsNullOrEmpty(globalOptionsPath)
                    ? Path.Combine(configRoot, "retroarch-core-options.cfg")
                    : globalOptionsPath;
                if (File.Exists(globalPath))
                {
                    var global = RetroArchConfig.Parse(File.ReadAllText(globalPath));
                    if (global.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
                        return value;
                }
            }

            return null;
        }

        /// <summary>
        /// The folder that holds the per-core option and override folders: the one retroarch.cfg
        /// names, or "config" beside retroarch.cfg.
        /// </summary>
        private static string ConfigDirectory(string configRoot, string configDirectory)
        {
            return string.IsNullOrEmpty(configDirectory)
                ? Path.Combine(configRoot ?? string.Empty, "config")
                : configDirectory;
        }

        private static string ExistingDirectory(string path)
        {
            return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
        }

        private static bool IsSetTo(IDictionary<string, string> cfg, string key, string expected)
        {
            return cfg != null && cfg.TryGetValue(key, out var value) &&
                   string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
        }

        private static string SinglePcsx2OptionFolder(string configRoot, string configDirectory)
        {
            var folders = FindPcsx2OptionFolders(configRoot, configDirectory);
            return folders.Count == 1
                ? Path.Combine(ConfigDirectory(configRoot, configDirectory), folders[0])
                : null;
        }

        private static List<string> FindPcsx2OptionFolders(string configRoot, string configDirectory)
        {
            var folders = new List<string>();
            if (string.IsNullOrEmpty(configRoot) && string.IsNullOrEmpty(configDirectory))
                return folders;

            var optionsRoot = ConfigDirectory(configRoot, configDirectory);
            if (!Directory.Exists(optionsRoot))
                return folders;

            try
            {
                foreach (var folder in Directory.EnumerateDirectories(optionsRoot))
                {
                    var hasPcsx2Options = Directory
                        .EnumerateFiles(folder, "*.opt", SearchOption.TopDirectoryOnly)
                        .Any(ContainsPcsx2Option);

                    if (hasPcsx2Options)
                        folders.Add(Path.GetFileName(folder));
                }
            }
            catch
            {
                // Without readable options the card counts as shared, so the game is skipped.
            }

            return folders;
        }

        private static string FindOptionFile(string folder, string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var expected = name + ".opt";

            try
            {
                return Directory
                    .EnumerateFiles(folder, "*.opt", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f => string.Equals(Path.GetFileName(f), expected, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return null;
            }
        }

        private static string FindCoreOptionFile(string optionFolder)
        {
            // RetroArch names the per-core file after the folder ("ParaLLEl PS2\ParaLLEl PS2.opt").
            var expected = Path.GetFileName(optionFolder) + ".opt";

            try
            {
                return Directory
                    .EnumerateFiles(optionFolder, "*.opt", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(f => string.Equals(Path.GetFileName(f), expected, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return null;
            }
        }

        private static bool ContainsPcsx2Option(string path)
        {
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    if (line.TrimStart().StartsWith("pcsx2_", StringComparison.Ordinal))
                        return true;
                }
            }
            catch
            {
                // Treated as "not a PCSX2 file".
            }

            return false;
        }

        private static bool ContainsPcsx2Card(string folder)
        {
            try
            {
                return Directory
                    .EnumerateFiles(folder, "*" + Pcsx2MemoryCard.SaveExtension, SearchOption.TopDirectoryOnly)
                    .Any();
            }
            catch
            {
                return false;
            }
        }

        private static readonly string[] Pcsx2CoreNames =
        {
            // "ParaLLEl PS2" normalises to the same string as "parallel-ps2".
            "pcsx2", "lrps2", "parallelps2", "parallellps2", "pcsx2libretro", "lrps2libretro",
        };

        private static bool IsPcsx2FolderName(string name)
        {
            var normalized = NormalizeCoreName(name);
            return !string.IsNullOrEmpty(normalized) &&
                   Pcsx2CoreNames.Any(n => string.Equals(n, normalized, StringComparison.Ordinal));
        }

        /// <summary>
        /// Core names differ in punctuation and case between Playnite, the .info file and the
        /// core's own library name; comparing the letters and digits is the only spelling that
        /// survives all three.
        /// </summary>
        private static string NormalizeCoreName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(char.ToLowerInvariant(c));
            }

            return sb.ToString();
        }

        /// <summary>
        /// The core a profile runs, as far as it can be told from Playnite. Built-in RetroArch
        /// profiles are named after the core ("mGBA"); a custom profile carries it in the libretro
        /// argument (`-L "cores\mgba_libretro.dll"`). Null when neither yields anything, which
        /// leaves the per-core folder out of the path exactly as before.
        /// </summary>
        internal static string ResolveCoreName(EmulatorProfile profile)
        {
            var builtIn = profile as BuiltInEmulatorProfile;
            if (builtIn != null)
                return string.IsNullOrWhiteSpace(builtIn.Name) ? null : builtIn.Name.Trim();

            var custom = profile as CustomEmulatorProfile;
            if (custom != null)
                return CoreFromArguments(custom.Arguments);

            return null;
        }

        // A quoted core path may contain spaces (RetroArch under "C:\Program Files\..."), so the
        // quoted form has to be matched as its own alternative -- treating the quotes as optional
        // around a run of non-space characters would stop at the first space and name the core
        // after a folder ("Program"), sending downloads to a directory RetroArch never reads.
        private static readonly Regex LibretroArgument =
            new Regex(@"-L\s+(?:""(?<path>[^""]+)""|(?<path>[^""\s]+))", RegexOptions.IgnoreCase);

        private static string CoreFromArguments(string arguments)
        {
            if (string.IsNullOrEmpty(arguments))
                return null;

            var match = LibretroArgument.Match(arguments);
            if (!match.Success)
                return null;

            var name = Path.GetFileNameWithoutExtension(match.Groups["path"].Value);
            if (string.IsNullOrEmpty(name))
                return null;

            if (name.EndsWith("_libretro", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - "_libretro".Length);

            return name.Length == 0 ? null : name;
        }

        /// <summary>
        /// RetroArch names the folder after the core's own display name, which is not always how
        /// Playnite spells it — a profile can yield "mgba" where the folder on disk is "mGBA".
        /// Where a matching folder already exists its spelling wins, so a download joins the saves
        /// RetroArch is already writing instead of creating a near-duplicate beside them.
        /// </summary>
        private static string MatchExistingCoreFolder(string saveRoot, string coreName)
        {
            if (string.IsNullOrEmpty(coreName) || string.IsNullOrEmpty(saveRoot) || !Directory.Exists(saveRoot))
                return coreName;

            try
            {
                var match = Directory.EnumerateDirectories(saveRoot)
                    .Select(Path.GetFileName)
                    .FirstOrDefault(n => string.Equals(n, coreName, StringComparison.OrdinalIgnoreCase));

                return match ?? coreName;
            }
            catch
            {
                return coreName;
            }
        }

        private static string FindConfig(string installDir)
        {
            if (!string.IsNullOrEmpty(installDir))
            {
                var inInstall = Path.Combine(installDir, "retroarch.cfg");
                if (File.Exists(inInstall))
                    return inInstall;
            }

            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "RetroArch", "retroarch.cfg");
            return File.Exists(appData) ? appData : null;
        }

        private static string FindExistingSave(
            string baseDir,
            string contentName,
            string saveExtension = RetroArchConfig.SaveExtension)
        {
            if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir) || string.IsNullOrEmpty(contentName))
                return null;

            try
            {
                // The same ROM can have an .srm under several core folders. Enumeration order is
                // arbitrary, so taking the first would hash and overwrite whichever the filesystem
                // happened to list first; the newest is the one the player actually last played.
                return Directory
                    .EnumerateFiles(baseDir, contentName + saveExtension, SearchOption.AllDirectories)
                    .OrderByDescending(p => new FileInfo(p).LastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }
    }
}
