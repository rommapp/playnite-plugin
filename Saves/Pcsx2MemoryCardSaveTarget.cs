using System;
using System.IO;

namespace RomM.Saves
{
    /// <summary>
    /// A PS2 memory card kept per game, which is how argosy-launcher (ARMSX2/LRPS2) files PS2
    /// saves: one raw card named after the ROM. The file on disk is the bare card the emulator
    /// reads; the server copy carries Argosy's hardcore trailer, so upload and download translate
    /// between the two.
    ///
    /// The hash and size reported to RomM include the trailer even though the local file does not
    /// carry one. Reporting the bare card's digest would make every negotiate compare against a
    /// save that can never match, and the server would see a conflict on every sync.
    /// </summary>
    internal sealed class Pcsx2MemoryCardSaveTarget : SaveTarget
    {
        private readonly string _path;

        /// <param name="writePath">Where a downloaded card is written when none exists locally.</param>
        /// <param name="existingPath">
        /// The card the emulator is actually using, when one was found. Everything -- hashing,
        /// upload, download -- goes to this in preference to <paramref name="writePath"/>.
        /// </param>
        public Pcsx2MemoryCardSaveTarget(string emulatorTag, string writePath, string existingPath)
        {
            EmulatorTag = emulatorTag;
            _path = existingPath ?? writePath;
        }

        public override string EmulatorTag { get; }

        public override string Slot => "autosave";

        public override bool Exists => File.Exists(_path);

        public override string FileName => Path.GetFileName(_path);

        public override DateTime UpdatedAtUtc => new FileInfo(_path).LastWriteTimeUtc;

        public override long SizeBytes => Pcsx2MemoryCard.GetCardLength(_path) + Pcsx2MemoryCard.TrailerLength;

        public override string ContentHash() => Pcsx2MemoryCard.Md5HexWithTrailer(_path);

        public override PreparedUpload PrepareUpload()
        {
            var bytes = Pcsx2MemoryCard.AppendTrailer(File.ReadAllBytes(_path));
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

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllBytes(_path, card);

            if (serverUpdatedAtUtc.HasValue)
                File.SetLastWriteTimeUtc(_path, serverUpdatedAtUtc.Value.ToUniversalTime());
        }
    }
}
