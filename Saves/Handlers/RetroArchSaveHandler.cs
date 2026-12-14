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
            // The option files follow retroarch.cfg, which is not always in the install directory:
            // an installed RetroArch keeps both under %AppData%\RetroArch.
            var sharedCards = ReadPcsx2Option(configRoot, "pcsx2_shared_memory_cards");
            if (string.Equals(sharedCards, "enabled", StringComparison.OrdinalIgnoreCase))
            {
                request.FailureReason =
                    "RetroArch is using shared PS2 memory cards, so it never reads the per-game card this save would sync. " +
                    "Set 'Shared Memory Cards (Restart)' to disabled in the PCSX2 core options and sync again.";
                request.Logger?.Warn(
                    $"[SaveSync] {request.Game?.Name}: PS2 save sync is off because pcsx2_shared_memory_cards is enabled.");
                return null;
            }

            if (sharedCards == null)
            {
                request.Logger?.Warn(
                    $"[SaveSync] {request.Game?.Name}: pcsx2_shared_memory_cards was not found; assuming per-game memory cards.");
            }

            var saveRoot = RetroArchConfig.ResolveCoreFolderRoot(cfg, request.ContentPath, baseDir);

            string coreFolder = null;
            if (RetroArchConfig.SortsSaveFilesByCore(cfg))
            {
                coreFolder = ResolvePcsx2CoreFolder(configRoot, saveRoot);
                if (coreFolder == null)
                {
                    request.FailureReason =
                        $"RetroArch has not created the save folder for its PCSX2 core yet, so there is nowhere for " +
                        $"{request.Game?.Name}'s memory card to go. Launch the game once with per-game memory cards enabled, then sync again.";
                    request.Logger?.Warn(
                        $"[SaveSync] {request.Game?.Name}: no PCSX2 save folder under '{saveRoot}' to place a memory card in.");
                    return null;
                }
            }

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
                : FindExistingSave(saveRoot, Path.GetFileNameWithoutExtension(request.ContentPath),
                    Pcsx2MemoryCard.SaveExtension);

            return new Pcsx2MemoryCardSaveTarget(EmulatorTag, expectedPath, existing);
        }

        /// <summary>
        /// The folder under the save root that RetroArch is using for the PCSX2 core, or null when
        /// it has never run with this core in a layout that sorts saves by core.
        ///
        /// The core options file is the authoritative signal: RetroArch names
        /// <c>config\&lt;core&gt;\&lt;core&gt;.opt</c> and <c>saves\&lt;core&gt;</c> with the same
        /// library name, and the PCSX2 core's options are recognisable by their <c>pcsx2_</c> keys.
        /// A profile name ("PCSX2") or the .info file's "LRPS2" would both name the wrong folder.
        /// </summary>
        internal static string ResolvePcsx2CoreFolder(string configRoot, string saveRoot)
        {
            if (string.IsNullOrEmpty(saveRoot))
                return null;

            // The core options file names the folder even before the first game has been launched,
            // which matters for the first download: the folder may not exist yet, but RetroArch
            // will look for it under the name its own options file records.
            var fromConfig = ConfiguredPcsx2CoreFolder(configRoot);

            List<string> folders = new List<string>();
            if (Directory.Exists(saveRoot))
            {
                try
                {
                    folders = Directory.EnumerateDirectories(saveRoot)
                        .Select(Path.GetFileName)
                        .Where(IsPcsx2FolderName)
                        .ToList();
                }
                catch
                {
                    folders = new List<string>();
                }
            }

            if (fromConfig != null)
            {
                var existing = folders.FirstOrDefault(f => string.Equals(f, fromConfig, StringComparison.OrdinalIgnoreCase));
                return existing ?? fromConfig;
            }

            if (folders.Count == 0)
                return null;

            if (folders.Count == 1)
                return folders[0];

            // More than one folder in the tree matches a PCSX2 spelling. A folder that already
            // holds a card is the one the core has actually written; otherwise the most recently
            // touched folder is the best guess.
            var withCard = folders.FirstOrDefault(f => ContainsPcsx2Card(Path.Combine(saveRoot, f)));
            if (withCard != null)
                return withCard;

            return folders
                .OrderByDescending(f => DirectoryTimestamp(Path.Combine(saveRoot, f)))
                .First();
        }

        internal static bool IsPcsx2Core(string coreName)
        {
            var normalized = NormalizeCoreName(coreName);
            if (string.IsNullOrEmpty(normalized))
                return false;

            return Pcsx2CoreNames.Any(n => string.Equals(n, normalized, StringComparison.Ordinal));
        }

        private static string ConfiguredPcsx2CoreFolder(string configRoot)
        {
            var optionFile = FindPcsx2CoreOptionFile(configRoot);
            if (optionFile == null)
                return null;

            var folder = Path.GetFileName(Path.GetDirectoryName(optionFile));
            return string.IsNullOrEmpty(folder) ? null : folder;
        }

        /// <summary>
        /// Reads a PCSX2 core option, preferring the per-core file over the global one exactly as
        /// RetroArch does. Null when neither file exists, which is not treated as "enabled": a
        /// fresh install has no options file yet, and blocking on a guess would break the very
        /// first sync.
        /// </summary>
        internal static string ReadPcsx2Option(string configRoot, string key)
        {
            var optionFile = FindPcsx2CoreOptionFile(configRoot);
            if (optionFile != null)
            {
                var options = RetroArchConfig.Parse(File.ReadAllText(optionFile));
                if (options.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
                    return value;
            }

            if (!string.IsNullOrEmpty(configRoot))
            {
                var globalPath = Path.Combine(configRoot, "retroarch-core-options.cfg");
                if (File.Exists(globalPath))
                {
                    var global = RetroArchConfig.Parse(File.ReadAllText(globalPath));
                    if (global.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
                        return value;
                }
            }

            return null;
        }

        private static string FindPcsx2CoreOptionFile(string configRoot)
        {
            if (string.IsNullOrEmpty(configRoot))
                return null;

            var optionsRoot = Path.Combine(configRoot, "config");
            if (!Directory.Exists(optionsRoot))
                return null;

            var matches = new List<string>();

            try
            {
                foreach (var folder in Directory.EnumerateDirectories(optionsRoot))
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*.opt", SearchOption.TopDirectoryOnly))
                    {
                        if (ContainsPcsx2Option(file))
                            matches.Add(file);
                    }
                }
            }
            catch
            {
                // An unreadable config tree only costs the guard, not the sync.
            }

            // An install that has been through more than one core build can keep several option
            // folders; the newest one belongs to the core that is actually installed.
            return matches
                .OrderByDescending(FileTimestamp)
                .FirstOrDefault();
        }

        private static DateTime FileTimestamp(string path)
        {
            try
            {
                return File.GetLastWriteTimeUtc(path);
            }
            catch
            {
                return DateTime.MinValue;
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

        private static DateTime DirectoryTimestamp(string folder)
        {
            try
            {
                return Directory.GetLastWriteTimeUtc(folder);
            }
            catch
            {
                return DateTime.MinValue;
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
