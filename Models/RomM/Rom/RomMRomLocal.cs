using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RomM.Models.RomM.Rom
{
    enum MainSibling
    {
        None = -1,
        Current = 0,
        Other = 1
    }

    public class RomMRevision
    {
        public int Id { get; set; }
        public string FileName { get; set; }

        // The ROM's folder on the RomM filesystem (fs_name) for folder-based ROMs (nested single file
        // or multiple files). Null/empty for a "simple" single file that lives directly in the platform
        // folder. Install paths use this so they mirror RomM's on-disk layout instead of being derived
        // from the download file name (which can carry region tags / an extension the folder doesn't).
        public string FolderName { get; set; }

        public bool HasMultipleFiles { get; set; }

        // True when the download is the ROM's whole folder as one archive instead of a single file.
        // Deliberately separate from HasMultipleFiles: RomM reports a Switch game that has an update
        // or DLC beside it as a *single* file -- the game is the only file at the folder's root -- yet
        // the folder still has to be fetched whole. Keeping the two apart is what lets a genuine
        // multi-file ROM go on exposing every extracted file as a playable disc while these do not.
        // Absent from sidecars written before this existed; see OnDeserialized.
        public bool DownloadAsArchive { get; set; }

        // The file to launch, relative to the ROM folder: the file inside the extracted folder for an
        // archive download, the downloaded file itself otherwise. Null in pre-existing sidecars.
        public string PlayableFile { get; set; }

        public string DownloadURL { get; set; }
        public bool IsSelected { get; set; }

        // A sidecar written before DownloadAsArchive existed reads it back as false, which would stop
        // a ROM imported by an earlier version from being treated as the archive it still downloads
        // as. A ROM RomM itself calls multi-file has always been fetched whole, so the flag is
        // restored here, once, for every reader, until the next library update rewrites the sidecar.
        [OnDeserialized]
        internal void OnDeserialized(StreamingContext context)
        {
            if (HasMultipleFiles)
                DownloadAsArchive = true;
        }
    }

    public class RomMRomLocal
    {
        public string Name { get; set; }
        public string SHA1 { get; set; }
        public Guid MappingID { get; set; }

        // The RomM platform the ROM was imported from, which the mapping may since have been pointed
        // away from. Null on sidecars written before the plugin recorded this.
        public int? RomMPlatformID { get; set; }

        // The emulator and profile the importer last wrote onto the game's play action. An action
        // that still carries them has not been touched since, so a later import may repoint it at
        // the mapping's current emulator; one that differs is the user's own choice and is left
        // alone. Empty on sidecars written before the plugin recorded this.
        public Guid AppliedEmulatorID { get; set; }
        public string AppliedEmulatorProfileID { get; set; }

        public List<RomMRevision> ROMVersions { get; set; }

    }
}
