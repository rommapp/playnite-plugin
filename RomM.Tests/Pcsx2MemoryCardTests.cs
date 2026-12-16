using System;
using System.IO;
using System.Text;
using RomM.Saves;
using Xunit;

namespace RomM.Tests
{
    public class Pcsx2MemoryCardTests : IDisposable
    {
        private readonly string _dir;

        public Pcsx2MemoryCardTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { }
        }

        private string Path_(string name) => Path.Combine(_dir, name);

        private static readonly byte[] Trailer =
        {
            0x7B, 0x22, 0x68, 0x22, 0x3A, 0x74, 0x72, 0x75, 0x65, 0x2C, 0x22, 0x76, 0x22, 0x3A, 0x31, 0x7D,
            0x10, 0x00, 0x00, 0x00,
            0x41, 0x52, 0x47, 0x4F, 0x53, 0x59, 0x01, 0x00,
        };

        // The exact bytes argosy-launcher appends (SaveArchiver.appendHardcoreTrailer). The server's
        // content hash covers them, so any difference here desynchronises the two clients.
        [Fact]
        public void Creates_the_same_trailer_argosy_writes()
        {
            Assert.Equal(Trailer, Pcsx2MemoryCard.CreateTrailer());
            Assert.Equal(28, Pcsx2MemoryCard.TrailerLength);
        }

        [Fact]
        public void Finds_and_strips_the_trailer()
        {
            var card = Encoding.ASCII.GetBytes("a memory card");
            var marked = Concat(card, Trailer);

            Assert.Equal(28, Pcsx2MemoryCard.GetTrailerLength(marked));
            Assert.True(Pcsx2MemoryCard.HasTrailer(marked));
            Assert.Equal(card, Pcsx2MemoryCard.StripTrailer(marked));
        }

        [Fact]
        public void Leaves_a_bare_card_untouched()
        {
            var card = Encoding.ASCII.GetBytes("a memory card");

            Assert.Equal(0, Pcsx2MemoryCard.GetTrailerLength(card));
            Assert.Equal(card, Pcsx2MemoryCard.StripTrailer(card));
        }

        // A card that was already marked once must not be marked twice: the second trailer would
        // change the hash and the size on every sync.
        [Fact]
        public void Appending_normalises_an_existing_trailer()
        {
            var card = Encoding.ASCII.GetBytes("a memory card");
            var marked = Concat(card, Trailer);

            Assert.Equal(Concat(card, Trailer), Pcsx2MemoryCard.AppendTrailer(marked));
            Assert.Equal(28, Pcsx2MemoryCard.GetTrailerLength(Pcsx2MemoryCard.AppendTrailer(marked)));
        }

        // A card whose final bytes happen to end in "ARGOSY\1\0" is not a marked save: the length
        // field would point at gigabytes of JSON.
        [Fact]
        public void Ignores_the_magic_when_the_length_is_impossible()
        {
            var fake = new byte[40];
            Buffer.BlockCopy(Trailer, 16, fake, 32, 8); // magic only
            fake[28] = 0xFF;                             // length = 4,294,967,295
            fake[29] = 0xFF;
            fake[30] = 0xFF;
            fake[31] = 0xFF;

            Assert.Equal(0, Pcsx2MemoryCard.GetTrailerLength(fake));
        }

        [Fact]
        public void Ignores_a_trailer_that_is_not_hardcore()
        {
            var card = Encoding.ASCII.GetBytes("a memory card");
            var notHardcore = JsonTrailer("{\"h\":false,\"v\":1}");

            Assert.Equal(0, Pcsx2MemoryCard.GetTrailerLength(Concat(card, notHardcore)));
        }

        [Fact]
        public void Hash_covers_the_trailer_even_though_the_file_does_not()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("abc"));

            // MD5 of "abc" followed by the 28-byte trailer. Pinned rather than recomputed so a
            // change to the trailer layout fails the test instead of agreeing with itself.
            Assert.Equal("44c3d713c7492f5e0a843134d0a8e9bd", Pcsx2MemoryCard.Md5HexWithTrailer(path));
        }

        [Fact]
        public void Card_length_ignores_a_trailer_already_on_disk()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Concat(Encoding.ASCII.GetBytes("abc"), Trailer));

            Assert.Equal(3, Pcsx2MemoryCard.GetCardLength(path));
        }

        // A card that already carries a trailer (say, copied straight out of an upload by hand)
        // must hash exactly like the bare card plus one trailer, or negotiate sees two different
        // states for the same save.
        [Fact]
        public void Hashing_tolerates_a_trailer_already_on_disk()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Concat(Encoding.ASCII.GetBytes("abc"), Trailer));

            Assert.Equal("44c3d713c7492f5e0a843134d0a8e9bd", Pcsx2MemoryCard.Md5HexWithTrailer(path));
        }

        [Fact]
        public void Hash_without_trailer_ignores_a_trailer_already_on_disk()
        {
            var bare = Path_("bare.ps2");
            File.WriteAllBytes(bare, Encoding.ASCII.GetBytes("abc"));

            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Concat(Encoding.ASCII.GetBytes("abc"), Trailer));

            // MD5 of the bare card "abc" (no trailer appended).
            Assert.Equal(SaveFileHash.Md5HexFile(bare), Pcsx2MemoryCard.Md5HexWithoutTrailer(path));
        }

        [Fact]
        public void Hash_without_trailer_matches_bare_card()
        {
            var bare = Path_("bare2.ps2");
            File.WriteAllBytes(bare, Encoding.ASCII.GetBytes("abc"));

            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("abc"));

            Assert.Equal(SaveFileHash.Md5HexFile(bare), Pcsx2MemoryCard.Md5HexWithoutTrailer(path));
        }

        [Fact]
        public void Reads_the_trailer_length_from_a_file_without_loading_the_card()
        {
            var path = Path_("Game.ps2");
            var card = new byte[4096];
            File.WriteAllBytes(path, Concat(card, Trailer));

            Assert.Equal(28, Pcsx2MemoryCard.GetTrailerLength(path));
        }

        private static byte[] JsonTrailer(string json)
        {
            var jsonBytes = Encoding.UTF8.GetBytes(json);
            var trailer = new byte[jsonBytes.Length + 12];
            Buffer.BlockCopy(jsonBytes, 0, trailer, 0, jsonBytes.Length);
            trailer[jsonBytes.Length] = (byte)(jsonBytes.Length & 0xFF);
            trailer[jsonBytes.Length + 1] = (byte)((jsonBytes.Length >> 8) & 0xFF);
            trailer[jsonBytes.Length + 2] = (byte)((jsonBytes.Length >> 16) & 0xFF);
            trailer[jsonBytes.Length + 3] = (byte)((jsonBytes.Length >> 24) & 0xFF);
            Buffer.BlockCopy(Trailer, 16, trailer, jsonBytes.Length + 4, 8);
            return trailer;
        }

        private static byte[] Concat(byte[] first, byte[] second)
        {
            var result = new byte[first.Length + second.Length];
            Buffer.BlockCopy(first, 0, result, 0, first.Length);
            Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
            return result;
        }
    }
}
