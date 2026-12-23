using System;
using System.Collections.Generic;
using System.IO;

namespace RomM.Saves.Handlers
{
    /// <summary>
    /// Parses a retroarch.cfg and resolves where RetroArch writes a game's battery save (.srm).
    /// Pure, Playnite-free logic so it can be unit-tested; the filesystem/emulator lookups live in
    /// <see cref="RetroArchSaveHandler"/>.
    ///
    /// RetroArch save path rules (battery / SRAM), as observed against RetroArch itself:
    ///   base = savefile_directory (empty / "default" -> the content's own directory),
    ///          overridden entirely by savefiles_in_content_dir
    ///   + subfolder named after the content's *parent directory*, when
    ///     sort_savefiles_by_content_enable = true
    ///   + per-core subfolder, when sort_savefiles_enable = true
    ///   file = &lt;content base name&gt;.srm
    ///
    /// The order matters and is not the one the option names suggest: content-directory sorting
    /// is applied first and the core folder nests inside it, giving
    /// &lt;base&gt;/&lt;rom's folder&gt;/&lt;core&gt;/&lt;rom&gt;.srm.
    /// </summary>
    public static class RetroArchConfig
    {
        /// <summary>RetroArch battery-save extension. RetroArch always writes SRAM here regardless of core.</summary>
        public const string SaveExtension = ".srm";

        /// <summary>
        /// Parses retroarch.cfg text into a key/value map. Lines are "key = value"; values may be
        /// wrapped in double quotes and lines starting with '#' are comments.
        /// </summary>
        public static Dictionary<string, string> Parse(string cfgText)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(cfgText))
                return result;

            foreach (var rawLine in cfgText.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                int eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                var key = line.Substring(0, eq).Trim();
                var value = line.Substring(eq + 1).Trim();

                // Strip a single pair of surrounding double quotes.
                if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                    value = value.Substring(1, value.Length - 2);

                if (key.Length > 0)
                    result[key] = value;
            }

            return result;
        }

        /// <summary>
        /// Resolves the expected save path for <paramref name="contentFilePath"/> given the parsed
        /// config. <paramref name="coreName"/> may be null when unknown (the per-core subfolder is
        /// then skipped; <see cref="RetroArchSaveHandler"/> falls back to a recursive search at runtime).
        /// <paramref name="retroArchBaseDir"/> expands RetroArch's leading ':' base-directory token.
        /// <paramref name="saveExtension"/> is the save's file extension; RetroArch's own battery
        /// saves are .srm, but a core that keeps its own file type (LRPS2's per-game memory cards
        /// are .ps2) uses its extension so the path points at the file the core actually reads.
        /// Returns null when no content path is available.
        /// </summary>
        public static string ResolveSaveFilePath(
            IDictionary<string, string> cfg,
            string contentFilePath,
            string coreName = null,
            string retroArchBaseDir = null,
            string saveExtension = SaveExtension)
        {
            if (string.IsNullOrEmpty(contentFilePath))
                return null;

            var contentName = Path.GetFileNameWithoutExtension(contentFilePath);
            var saveDir = ResolveCoreFolderRoot(cfg, contentFilePath, retroArchBaseDir);

            if (SortsSaveFilesByCore(cfg) && !string.IsNullOrEmpty(coreName))
                saveDir = Path.Combine(saveDir, coreName);

            return Path.Combine(saveDir, contentName + (saveExtension ?? SaveExtension));
        }

        /// <summary>Whether RetroArch nests saves in a folder named after the running core.</summary>
        public static bool SortsSaveFilesByCore(IDictionary<string, string> cfg)
        {
            return GetBool(cfg, "sort_savefiles_enable");
        }

        /// <summary>
        /// The directory the per-core folders live in: the save base plus the content-sorting
        /// folder, but without the core folder itself. Callers that want to match the spelling of a
        /// core folder RetroArch already created have to look here and not in the plain base --
        /// content sorting wraps around the core folder, so with it enabled the core folders sit
        /// under &lt;base&gt;/&lt;rom's folder&gt; and never directly under &lt;base&gt;.
        /// </summary>
        public static string ResolveCoreFolderRoot(
            IDictionary<string, string> cfg,
            string contentFilePath,
            string retroArchBaseDir = null)
        {
            if (string.IsNullOrEmpty(contentFilePath))
                return null;

            var saveDir = ResolveSaveBaseDirectory(cfg, contentFilePath, retroArchBaseDir);

            // Sorting by content uses the name of the folder the ROM sits in, not the ROM's own
            // name, and it wraps around the per-core folder rather than nesting inside it.
            if (GetBool(cfg, "sort_savefiles_by_content_enable"))
            {
                var contentDirName = Path.GetFileName(Path.GetDirectoryName(contentFilePath) ?? string.Empty);
                if (!string.IsNullOrEmpty(contentDirName))
                    saveDir = Path.Combine(saveDir, contentDirName);
            }

            return saveDir;
        }

        /// <summary>
        /// Resolves the save base directory (without any per-core / per-content sorting), used as
        /// the root for a recursive ".srm" search when the exact path doesn't exist.
        ///
        /// savefiles_in_content_dir puts saves beside the ROM and takes precedence over
        /// savefile_directory rather than merely filling in for an empty one — searching the
        /// configured directory in that case looks in a tree the saves were never written to.
        /// </summary>
        public static string ResolveSaveBaseDirectory(
            IDictionary<string, string> cfg,
            string contentFilePath,
            string retroArchBaseDir = null)
        {
            var contentDir = string.IsNullOrEmpty(contentFilePath)
                ? null
                : Path.GetDirectoryName(contentFilePath);

            if (GetBool(cfg, "savefiles_in_content_dir"))
                return contentDir;

            var saveDir = ExpandPath(GetValue(cfg, "savefile_directory"), retroArchBaseDir);
            if (string.IsNullOrEmpty(saveDir))
                saveDir = contentDir;

            return saveDir;
        }

        /// <summary>
        /// A path setting such as rgui_config_directory with RetroArch's tokens expanded, or null
        /// when it is unset or left on its default.
        /// </summary>
        public static string ResolvePathSetting(IDictionary<string, string> cfg, string key, string retroArchBaseDir)
        {
            return ExpandPath(GetValue(cfg, key), retroArchBaseDir);
        }

        private static string GetValue(IDictionary<string, string> cfg, string key)
        {
            return cfg != null && cfg.TryGetValue(key, out var v) ? v : null;
        }

        private static bool GetBool(IDictionary<string, string> cfg, string key)
        {
            var v = GetValue(cfg, key);
            return string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Normalises a RetroArch directory value: empty / "default" -> null (use content dir),
        /// a leading ':' is RetroArch's base-directory token, and environment variables are expanded.
        /// </summary>
        private static string ExpandPath(string raw, string retroArchBaseDir)
        {
            if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, "default", StringComparison.OrdinalIgnoreCase))
                return null;

            raw = Environment.ExpandEnvironmentVariables(raw);

            if (raw.Length > 0 && raw[0] == ':')
            {
                var rest = raw.Substring(1).TrimStart('\\', '/');
                if (!string.IsNullOrEmpty(retroArchBaseDir))
                    return Path.Combine(retroArchBaseDir, rest);
                return rest;
            }

            return raw;
        }
    }
}
