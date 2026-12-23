using System;
using System.IO;

namespace RomM.Saves
{
    /// <summary>
    /// A PS2 memory card kept per game, which is how argosy-launcher (ARMSX2/LRPS2) files PS2
    /// saves: one raw card named after the ROM. The file on disk is the bare card the emulator
    /// reads. The server copy carries Argosy's hardcore trailer only when the game was played in
    /// RetroArch hardcore mode, so upload and download translate between the two.
    ///
    /// When hardcore is marked, the hash and size reported to RomM include the trailer even though
    /// the local file does not carry one. Reporting the bare card's digest would make every
    /// negotiate compare against a save that can never match, and the server would see a conflict
    /// on every sync. When not hardcore, the bare card is reported/uploaded as-is (and any stray
    /// trailer on disk is ignored defensively).
    /// </summary>
    internal sealed class Pcsx2MemoryCardSaveTarget : SaveTarget
    {
        private readonly string _writePath;
        private readonly bool _markHardcore;
        private string _readPath;

        /// <param name="writePath">
        /// The card the current configuration points at. A download always lands here, even when
        /// the card it replaces was found in an older core folder -- otherwise the running core
        /// would keep starting without the save that was just downloaded.
        /// </param>
        /// <param name="existingPath">
        /// The card found when the configured path is empty, usually in an older core folder. It is
        /// copied to <paramref name="writePath"/> immediately: negotiating from the old location
        /// alone would let a no-op (identical server bytes) or an upload finish without ever putting
        /// the progress where the current core reads it.
        /// </param>
        /// <param name="markHardcore">
        /// True when RetroArch hardcore mode is detected for this game/core, in which case the
        /// Argosy hardcore trailer is appended on upload and included in hash/size.
        /// </param>
        public Pcsx2MemoryCardSaveTarget(string emulatorTag, string writePath, string existingPath, bool markHardcore = false)
        {
            EmulatorTag = emulatorTag;
            _writePath = writePath;
            _markHardcore = markHardcore;

            // The configured card wins when it exists; otherwise the older card is the fallback.
            _readPath = File.Exists(writePath) || string.IsNullOrEmpty(existingPath)
                ? writePath
                : existingPath;

            // A card left in an older core folder is not the file the current core reads. Move a
            // copy into place before negotiate can decide there is nothing to do; otherwise a
            // no-op or an upload leaves the progress behind and the next launch starts without the
            // save that sync just reported as present.
            if (!SamePath(_readPath, _writePath) && File.Exists(_readPath) && !File.Exists(_writePath))
            {
                var directory = Path.GetDirectoryName(_writePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var updatedAtUtc = File.GetLastWriteTimeUtc(_readPath);
                ReplaceCard(temporaryPath => File.Copy(_readPath, temporaryPath, overwrite: true));

                try
                {
                    File.SetLastWriteTimeUtc(_writePath, updatedAtUtc);
                }
                catch
                {
                    // The bytes are what matters; the timestamp only affects which side wins a tie.
                }

                _readPath = _writePath;
            }
        }

        /// <summary>
        /// Puts a new card at the configured path only once it is completely written. A card cut
        /// short by a full disk or a crash would look like the newest save and be uploaded over the
        /// good one.
        /// </summary>
        private void ReplaceCard(Action<string> writeCard)
        {
            // Short, so a long ROM name does not push the path past Windows' limit. Only one sync runs
            // per ROM, so a file already there is a leftover and is overwritten.
            var temporaryPath = _writePath + ".tmp";

            try
            {
                writeCard(temporaryPath);

                if (File.Exists(_writePath))
                    File.Replace(temporaryPath, _writePath, null, ignoreMetadataErrors: true);
                else
                    File.Move(temporaryPath, _writePath);
            }
            catch
            {
                try { File.Delete(temporaryPath); } catch { }
                throw;
            }
        }

        private static bool SamePath(string first, string second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
                return false;

            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        }

        public override string EmulatorTag { get; }

        public override string Slot => "autosave";

        public override bool Exists => File.Exists(_readPath);

        public override string FileName => Path.GetFileName(_readPath);

        public override DateTime UpdatedAtUtc => new FileInfo(_readPath).LastWriteTimeUtc;

        public override long SizeBytes => _markHardcore
            ? Pcsx2MemoryCard.GetCardLength(_readPath) + Pcsx2MemoryCard.TrailerLength
            : Pcsx2MemoryCard.GetCardLength(_readPath);

        public override string ContentHash() => _markHardcore
            ? Pcsx2MemoryCard.Md5HexWithTrailer(_readPath)
            : Pcsx2MemoryCard.Md5HexWithoutTrailer(_readPath);

        // A .srm or a zipped folder card in the same slot would destroy the card if it were written
        // over it. An operation without a name says nothing either way, so it is not refused.
        public override bool IsCompatibleWith(string serverFileName)
        {
            return string.IsNullOrEmpty(serverFileName) ||
                   serverFileName.EndsWith(Pcsx2MemoryCard.SaveExtension, StringComparison.OrdinalIgnoreCase);
        }

        public override PreparedUpload PrepareUpload()
        {
            var card = Pcsx2MemoryCard.StripTrailer(File.ReadAllBytes(_readPath));
            var bytes = _markHardcore ? Pcsx2MemoryCard.AppendTrailer(card) : card;
            var temporaryPath = Path.Combine(
                Path.GetTempPath(),
                "romm-pcsx2-" + Guid.NewGuid().ToString("N") + Pcsx2MemoryCard.SaveExtension);

            File.WriteAllBytes(temporaryPath, bytes);

            return new PreparedUpload(temporaryPath, FileName, isTemporary: true);
        }

        public override void ApplyDownload(byte[] payload, DateTime? serverUpdatedAtUtc)
        {
            // The emulator reads the bare card: Argosy's marker is a sync artefact, not part of the
            // memory card format, and leaving it in place would corrupt the image.
            var card = Pcsx2MemoryCard.StripTrailer(payload);

            var directory = Path.GetDirectoryName(_writePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            ReplaceCard(temporaryPath => File.WriteAllBytes(temporaryPath, card));

            if (serverUpdatedAtUtc.HasValue)
                File.SetLastWriteTimeUtc(_writePath, serverUpdatedAtUtc.Value.ToUniversalTime());

            // The downloaded card is the local truth from now on; the older card that was read
            // before must not shadow it on the next negotiate.
            _readPath = _writePath;
        }
    }
}
