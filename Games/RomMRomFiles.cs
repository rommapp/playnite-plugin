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
    }
}
