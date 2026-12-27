using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RomM.Games
{
    // Finds a ROM's files in its install directory by the file types an emulator profile supports.
    internal static class RomMRomFiles
    {
        // How Playnite's emulator profiles spell "a file with no extension".
        public const string NoExtension = "<none>";

        public static string[] Find(string installDir, List<string> supportedFileTypes)
        {
            // NOTE: this traversal check is weak; containment checks should be done via GetFullPath
            // against a trusted root. Keeping your existing checks as-is for now.
            if (installDir == null || installDir.Contains("../") || installDir.Contains(@"..\"))
            {
                throw new ArgumentException("Invalid file path");
            }

            if (supportedFileTypes == null || supportedFileTypes.Count == 0)
            {
                return Directory.GetFiles(installDir, "*", SearchOption.AllDirectories);
            }

            return supportedFileTypes.SelectMany(fileType =>
            {
                if (fileType == null || fileType.Contains("../") || fileType.Contains(@"..\"))
                {
                    throw new ArgumentException("Invalid file path");
                }

                // Not a search pattern: "<" and ">" are illegal in a Windows path.
                if (fileType.Equals(NoExtension, StringComparison.OrdinalIgnoreCase))
                {
                    return Directory.GetFiles(installDir, "*", SearchOption.AllDirectories)
                        .Where(file => !Path.HasExtension(file))
                        .ToArray();
                }

                return Directory.GetFiles(installDir, "*." + fileType, SearchOption.AllDirectories);
            }).ToArray();
        }

        /// <summary>
        /// The files to offer as a game's ROMs: the .m3u playlist alone when the mapping asks for it and
        /// the profile accepts one, otherwise every file but the playlists, which would duplicate the discs.
        /// </summary>
        /// <param name="supportedFileTypes">Null or empty when the profile does not limit file types.</param>
        public static string[] SelectPlayable(string[] files, List<string> supportedFileTypes, bool useM3u)
        {
            bool acceptsM3u = supportedFileTypes == null || supportedFileTypes.Count == 0
                || supportedFileTypes.Any(t => string.Equals(t, "m3u", StringComparison.OrdinalIgnoreCase));

            var playlist = useM3u && acceptsM3u ? files.FirstOrDefault(IsPlaylist) : null;
            return playlist != null ? new[] { playlist } : files.Where(f => !IsPlaylist(f)).ToArray();
        }

        private static bool IsPlaylist(string file) => file.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
    }
}
