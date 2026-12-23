using Newtonsoft.Json;
using Playnite.SDK;
using RomM.Models.RomM.Rom;
using System;
using System.IO;

namespace RomM.Games
{
    /// <summary>
    /// The per-ROM sidecar ("{sha1}.json" under the plugin's data folder): the download
    /// descriptors for every revision, the emulator mapping the ROM was imported under, and what
    /// the importer last wrote onto the game's play action.
    ///
    /// Install, uninstall, the version menu and save sync all need it, and each used to carry its
    /// own copy of the path building, the id parsing and the try/catch around a corrupt file.
    /// </summary>
    internal static class RomMGameData
    {
        public static string PathFor(string romDataPath, string sha1) =>
            Path.Combine(romDataPath ?? string.Empty, $"{sha1}.json");

        /// <summary>
        /// The sidecar for a game id, or null when the id is malformed, the file is missing or its
        /// contents cannot be read. What a missing sidecar means is the caller's business.
        /// </summary>
        public static RomMRomLocal Load(string romDataPath, string gameId, ILogger logger, string gameName = null)
        {
            if (!RomMGameId.TryParse(gameId, out int _, out string sha1))
            {
                logger?.Error($"{gameName ?? gameId} GameID is malformed!");
                return null;
            }

            return LoadBySha1(romDataPath, sha1, logger, out string _, gameName);
        }

        /// <param name="rawJson">
        /// The file's text exactly as read, or null when there was none. A caller about to rewrite
        /// the sidecar compares against this to decide whether anything changed, rather than
        /// re-serialising what it has just parsed once per ROM.
        /// </param>
        public static RomMRomLocal LoadBySha1(string romDataPath, string sha1, ILogger logger, out string rawJson, string gameName = null)
        {
            rawJson = null;

            var path = PathFor(romDataPath, sha1);
            if (!File.Exists(path))
                return null;

            try
            {
                var text = File.ReadAllText(path);
                var data = JsonConvert.DeserializeObject<RomMRomLocal>(text);
                rawJson = text;
                return data;
            }
            catch (IOException ex)
            {
                // Save sync reads the sidecar off the UI thread while an import may be rewriting it;
                // that is a transient sharing violation, not a corrupt file.
                logger?.Warn(ex, $"{gameName ?? sha1} ROM data file could not be read.");
                return null;
            }
            catch (Exception ex)
            {
                logger?.Error(ex, $"{gameName ?? sha1} ROM data file is corrupted!");
                return null;
            }
        }

        public static void Save(string romDataPath, string sha1, RomMRomLocal data) =>
            SaveJson(romDataPath, sha1, JsonConvert.SerializeObject(data));

        /// <summary>
        /// For a caller that has already serialised the sidecar to compare it with what was on
        /// disk, so it is not serialised a second time just to be written.
        /// </summary>
        public static void SaveJson(string romDataPath, string sha1, string json) =>
            File.WriteAllText(PathFor(romDataPath, sha1), json);

        /// <summary>
        /// Carries a sidecar over to its ROM's new hash, leaving one already there alone. A failure
        /// is only logged: the import writes a fresh sidecar, minus the version the user had picked.
        /// </summary>
        public static void Rekey(string romDataPath, string oldSha1, string newSha1, bool keepOld, ILogger logger)
        {
            var oldPath = PathFor(romDataPath, oldSha1);
            var newPath = PathFor(romDataPath, newSha1);
            try
            {
                if (!File.Exists(oldPath))
                    return;

                if (!File.Exists(newPath))
                    File.Copy(oldPath, newPath);
                if (!keepOld)
                    File.Delete(oldPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                logger?.Warn(ex, $"Could not move the ROM data file {oldSha1} to {newSha1}.");
            }
        }
    }
}
