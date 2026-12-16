using RomM.Games;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RomM.Saves
{
    /// <summary>
    /// Argosy marks a save as "hardcore" by appending a fixed trailer to the card file, and hashes
    /// the whole file -- card plus trailer -- to decide whether it changed. RomM stores that hash,
    /// so a client that hashes the bare card sees a permanent mismatch against a save uploaded from
    /// Android, and a client that uploads no trailer silently drops the marker.
    ///
    /// The trailer is 28 bytes: the UTF-8 JSON <c>{"h":true,"v":1}</c>, its length as a
    /// little-endian int32, and the magic <c>ARGOSY\x01\x00</c>. Both sides of the sync here keep
    /// the card on disk bare -- that is what LRPS2 and ARMSX2 read -- and only add or remove the
    /// trailer on the way to and from the server.
    ///
    /// See argosy-launcher's SaveArchiver.appendHardcoreTrailer / readHardcoreTrailer.
    /// </summary>
    internal static class Pcsx2MemoryCard
    {
        public const string SaveExtension = ".ps2";

        /// <summary>Length of the trailer this plugin writes, used for the size reported to RomM.</summary>
        public const int TrailerLength = 28;

        private const string HardcoreJson = "{\"h\":true,\"v\":1}";

        // The trailer's own length field may describe anything up to this; a bigger value is not a
        // trailer but the last bytes of a card that happen to end in the magic.
        private const int MaxJsonLength = 1024;

        private static readonly byte[] TrailerMagic = { 0x41, 0x52, 0x47, 0x4F, 0x53, 0x59, 0x01, 0x00 };

        /// <summary>The exact trailer Argosy writes for a hardcore save.</summary>
        public static byte[] CreateTrailer()
        {
            var json = Encoding.UTF8.GetBytes(HardcoreJson);
            var trailer = new byte[json.Length + 4 + TrailerMagic.Length];

            Buffer.BlockCopy(json, 0, trailer, 0, json.Length);
            WriteInt32LittleEndian(trailer, json.Length, json.Length);
            Buffer.BlockCopy(TrailerMagic, 0, trailer, json.Length + 4, TrailerMagic.Length);

            return trailer;
        }

        /// <summary>
        /// The trailer's length when <paramref name="payload"/> ends with one, 0 otherwise.
        /// Validates the magic, the length field and the JSON marker, so a card whose last bytes
        /// merely look like the magic is not mistaken for one.
        /// </summary>
        public static int GetTrailerLength(byte[] payload)
        {
            if (payload == null)
                return 0;

            // Empty JSON still needs the length field and the magic.
            if (payload.Length < 12 + 1)
                return 0;

            var magicOffset = payload.Length - TrailerMagic.Length;
            for (int i = 0; i < TrailerMagic.Length; i++)
            {
                if (payload[magicOffset + i] != TrailerMagic[i])
                    return 0;
            }

            int jsonLength = ReadInt32LittleEndian(payload, payload.Length - 12);
            if (jsonLength < 1 || jsonLength > MaxJsonLength)
                return 0;

            var total = 12 + jsonLength;
            if (total > payload.Length)
                return 0;

            var json = Encoding.UTF8.GetString(payload, payload.Length - total, jsonLength);
            if (json.IndexOf("\"h\":true", StringComparison.Ordinal) < 0)
                return 0;

            return total;
        }

        /// <summary>Trailer length for a file, reading only its tail rather than loading the card.</summary>
        public static long GetTrailerLength(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var length = stream.Length;
                    var tailLength = (int)Math.Min(length, 12 + MaxJsonLength);
                    if (tailLength < 13)
                        return 0;

                    stream.Seek(length - tailLength, SeekOrigin.Begin);

                    var tail = new byte[tailLength];
                    var read = 0;
                    while (read < tailLength)
                    {
                        var chunk = stream.Read(tail, read, tailLength - read);
                        if (chunk <= 0)
                            return 0;
                        read += chunk;
                    }

                    return GetTrailerLength(tail);
                }
            }
            catch
            {
                return 0;
            }
        }

        public static bool HasTrailer(byte[] payload)
        {
            return GetTrailerLength(payload) > 0;
        }

        /// <summary>The card without a trailer, as the emulator expects it. Returns the input when there is none.</summary>
        public static byte[] StripTrailer(byte[] payload)
        {
            if (payload == null)
                return new byte[0];

            var trailerLength = GetTrailerLength(payload);
            if (trailerLength == 0)
                return payload;

            var card = new byte[payload.Length - trailerLength];
            Buffer.BlockCopy(payload, 0, card, 0, card.Length);
            return card;
        }

        /// <summary>
        /// The bytes to upload: the card with exactly one canonical trailer. A card that already
        /// carries one is normalised rather than double-marked.
        /// </summary>
        public static byte[] AppendTrailer(byte[] payload)
        {
            var card = StripTrailer(payload);
            var trailer = CreateTrailer();
            var withTrailer = new byte[card.Length + trailer.Length];

            Buffer.BlockCopy(card, 0, withTrailer, 0, card.Length);
            Buffer.BlockCopy(trailer, 0, withTrailer, card.Length, trailer.Length);

            return withTrailer;
        }

        /// <summary>The card's size without the trailer, i.e. what LRPS2/ARMSX2 see on disk.</summary>
        public static long GetCardLength(string path)
        {
            return new FileInfo(path).Length - GetTrailerLength(path);
        }

        /// <summary>
        /// MD5 of the file with the canonical trailer appended, streaming the card rather than
        /// copying it to a temp file. This is the digest RomM compares against, so it has to match
        /// the bytes <see cref="AppendTrailer"/> uploads. A trailer already on disk is skipped and
        /// replaced by the canonical one, exactly as the upload does.
        /// </summary>
        public static string Md5HexWithTrailer(string path)
        {
            var trailer = CreateTrailer();
            var trailerLength = GetTrailerLength(path);

            using (var stream = File.OpenRead(path))
            using (var md5 = MD5.Create())
            {
                long remaining = stream.Length - trailerLength;
                var buffer = new byte[81920];

                while (remaining > 0)
                {
                    var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (read <= 0)
                        break;

                    md5.TransformBlock(buffer, 0, read, buffer, 0);
                    remaining -= read;
                }

                md5.TransformFinalBlock(trailer, 0, trailer.Length);
                return RomMHash.ToHex(md5.Hash);
            }
        }

        /// <summary>
        /// MD5 of the bare card, ignoring any hardcore trailer that may already be on disk.
        /// Used when the save must be reported/uploaded without the hardcore marker.
        /// </summary>
        public static string Md5HexWithoutTrailer(string path)
        {
            var trailerLength = GetTrailerLength(path);

            using (var stream = File.OpenRead(path))
            using (var md5 = MD5.Create())
            {
                long remaining = stream.Length - trailerLength;
                var buffer = new byte[81920];

                while (remaining > 0)
                {
                    var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (read <= 0)
                        break;

                    md5.TransformBlock(buffer, 0, read, buffer, 0);
                    remaining -= read;
                }

                md5.TransformFinalBlock(new byte[0], 0, 0);
                return RomMHash.ToHex(md5.Hash);
            }
        }

        private static int ReadInt32LittleEndian(byte[] buffer, int offset)
        {
            return buffer[offset]
                   | (buffer[offset + 1] << 8)
                   | (buffer[offset + 2] << 16)
                   | (buffer[offset + 3] << 24);
        }

        private static void WriteInt32LittleEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
