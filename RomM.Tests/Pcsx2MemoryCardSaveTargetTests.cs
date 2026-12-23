using System;
using System.IO;
using System.Text;
using RomM.Saves;
using Xunit;

namespace RomM.Tests
{
    public class Pcsx2MemoryCardSaveTargetTests : IDisposable
    {
        private readonly string _dir;

        public Pcsx2MemoryCardSaveTargetTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { }
        }

        private string Path_(string name) => Path.Combine(_dir, name);

        [Fact]
        public void Reports_absent_when_the_card_has_not_been_created_yet()
        {
            var target = new Pcsx2MemoryCardSaveTarget("retroarch", Path_("Game.ps2"), null);

            Assert.False(target.Exists);
        }

        [Fact]
        public void Keeps_the_slot_and_name_argosy_uses()
        {
            var target = new Pcsx2MemoryCardSaveTarget("retroarch", Path_("Game.ps2"), null);

            Assert.Equal("autosave", target.Slot);
            Assert.Equal("Game.ps2", target.FileName);
            Assert.Equal("retroarch", target.EmulatorTag);
        }

        // The card is written beside its final path first, so nothing may be left there afterwards.
        [Fact]
        public void Replaces_an_existing_card_without_leaving_other_files_behind()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("old"));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null);
            target.ApplyDownload(Encoding.ASCII.GetBytes("new"), null);

            Assert.Equal(Encoding.ASCII.GetBytes("new"), File.ReadAllBytes(path));
            Assert.Equal(new[] { path }, Directory.GetFiles(_dir));
        }

        // RomM pairs saves on rom and slot alone, so it can offer another emulator's save here.
        [Theory]
        [InlineData("Game [2026-12-14_01-57-49].ps2", true)]
        [InlineData("Game.PS2", true)]
        [InlineData(null, true)]
        [InlineData("Game.srm", false)]
        [InlineData("Game.ps2.zip", false)]
        public void Only_accepts_server_saves_that_are_raw_cards(string serverFileName, bool expected)
        {
            var target = new Pcsx2MemoryCardSaveTarget("retroarch", Path_("Game.ps2"), null);

            Assert.Equal(expected, target.IsCompatibleWith(serverFileName));
        }

        // The server stores card + trailer, so negotiate has to see that size or it compares our
        // state against a file that is 28 bytes longer and concludes the save changed.
        [Fact]
        public void Reports_the_server_size_including_the_trailer()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("abc"));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null, markHardcore: true);

            Assert.Equal(3 + 28, target.SizeBytes);
        }

        [Fact]
        public void Hashes_the_bytes_it_uploads()
        {
            var path = Path_("Game.ps2");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("abc"));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null, markHardcore: true);

            using (var prepared = target.PrepareUpload())
            {
                Assert.Equal(SaveFileHash.Md5HexFile(prepared.FilePath), target.ContentHash());
                Assert.Equal(3 + 28, new FileInfo(prepared.FilePath).Length);
            }
        }

        // LRPS2 reads the bare card. The marker only exists so Argosy and RomM agree on the hash.
        [Fact]
        public void Uploads_a_temporary_marked_copy_and_leaves_the_card_bare()
        {
            var path = Path_("Game.ps2");
            var card = Encoding.ASCII.GetBytes("abc");
            File.WriteAllBytes(path, card);

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null, markHardcore: true);

            string preparedPath;
            using (var prepared = target.PrepareUpload())
            {
                Assert.True(prepared.IsTemporary);
                preparedPath = prepared.FilePath;
                Assert.True(Pcsx2MemoryCard.HasTrailer(File.ReadAllBytes(preparedPath)));
                Assert.Equal("Game.ps2", prepared.FileName);
            }

            Assert.False(File.Exists(preparedPath));
            Assert.Equal(card, File.ReadAllBytes(path));
        }

        // Casual (non-hardcore) saves must not be tagged: reporting/uploading a trailer would mark
        // a casual playthrough as hardcore on the server and desync hashes with Argosy.
        [Fact]
        public void Reports_bare_size_and_hash_when_hardcore_is_not_detected()
        {
            var path = Path_("Game.ps2");
            var card = Encoding.ASCII.GetBytes("abc");
            File.WriteAllBytes(path, card);

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null, markHardcore: false);

            Assert.Equal(card.Length, target.SizeBytes);
            using (var prepared = target.PrepareUpload())
            {
                Assert.False(Pcsx2MemoryCard.HasTrailer(File.ReadAllBytes(prepared.FilePath)));
                Assert.Equal(SaveFileHash.Md5HexFile(prepared.FilePath), target.ContentHash());
                Assert.Equal(card.Length, new FileInfo(prepared.FilePath).Length);
            }
        }

        // Defensive: a stray trailer on disk must not leak into a casual upload.
        [Fact]
        public void Strips_an_existing_trailer_when_uploading_a_casual_save()
        {
            var path = Path_("Game.ps2");
            var card = Encoding.ASCII.GetBytes("abc");
            File.WriteAllBytes(path, Pcsx2MemoryCard.AppendTrailer(card));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null, markHardcore: false);

            using (var prepared = target.PrepareUpload())
            {
                Assert.Equal(card, File.ReadAllBytes(prepared.FilePath));
                Assert.Equal(SaveFileHash.Md5HexFile(prepared.FilePath), target.ContentHash());
            }
        }

        [Fact]
        public void Strips_the_trailer_when_downloading()
        {
            var path = Path_("Game.ps2");
            var card = Encoding.ASCII.GetBytes("a memory card");
            var payload = Pcsx2MemoryCard.AppendTrailer(card);

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null);
            target.ApplyDownload(payload, null);

            Assert.Equal(card, File.ReadAllBytes(path));
        }

        [Fact]
        public void Writes_a_download_without_a_trailer_as_is()
        {
            var path = Path_("Game.ps2");
            var card = Encoding.ASCII.GetBytes("a memory card");

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null);
            target.ApplyDownload(card, null);

            Assert.Equal(card, File.ReadAllBytes(path));
        }

        // Begins the card's directory too: a first download happens before the game has ever run,
        // and RetroArch's per-core folder may not exist yet.
        [Fact]
        public void Creates_the_core_folder_for_a_first_download()
        {
            var path = Path.Combine(_dir, "saves", "ParaLLEl PS2", "Game.ps2");
            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null);

            target.ApplyDownload(Pcsx2MemoryCard.AppendTrailer(Encoding.ASCII.GetBytes("abc")), null);

            Assert.True(File.Exists(path));
        }

        [Fact]
        public void Stamps_the_downloaded_card_with_the_server_time()
        {
            var path = Path_("Game.ps2");
            var serverTime = new DateTime(2026, 12, 12, 16, 39, 2, DateTimeKind.Utc);

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", path, null);
            target.ApplyDownload(Encoding.ASCII.GetBytes("abc"), serverTime);

            Assert.Equal(serverTime, target.UpdatedAtUtc);
        }

        // A card left in an older core folder has to be copied to the configured path before it is
        // reported. Otherwise a no-op (identical server bytes) or an upload would finish without
        // ever putting the progress where the current core reads it.
        [Fact]
        public void Copies_the_card_it_found_to_the_configured_path_before_reporting_it()
        {
            var configured = Path_("Game.ps2");
            var existing = Path.Combine(_dir, "other-folder", "Game.ps2");
            Directory.CreateDirectory(Path.GetDirectoryName(existing));
            File.WriteAllBytes(existing, Encoding.ASCII.GetBytes("old"));
            var updatedAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(existing, updatedAt);

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", configured, existing, markHardcore: true);

            Assert.True(target.Exists);
            Assert.Equal(Encoding.ASCII.GetBytes("old"), File.ReadAllBytes(configured));
            Assert.Equal(Encoding.ASCII.GetBytes("old"), File.ReadAllBytes(existing));
            Assert.Equal(updatedAt, target.UpdatedAtUtc);
            Assert.Equal(Pcsx2MemoryCard.Md5HexWithTrailer(configured), target.ContentHash());

            using (var prepared = target.PrepareUpload())
            {
                Assert.Equal(Encoding.ASCII.GetBytes("old"),
                    Pcsx2MemoryCard.StripTrailer(File.ReadAllBytes(prepared.FilePath)));
            }
        }

        // Once the current location exists it is the truth; an older folder must not shadow it.
        [Fact]
        public void Keeps_the_configured_card_when_it_already_exists()
        {
            var configured = Path_("Game.ps2");
            var existing = Path.Combine(_dir, "other-folder", "Game.ps2");
            Directory.CreateDirectory(Path.GetDirectoryName(existing));
            File.WriteAllBytes(configured, Encoding.ASCII.GetBytes("current"));
            File.WriteAllBytes(existing, Encoding.ASCII.GetBytes("old"));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", configured, existing, markHardcore: true);

            Assert.Equal(Encoding.ASCII.GetBytes("current"), File.ReadAllBytes(configured));
            Assert.Equal(Pcsx2MemoryCard.Md5HexWithTrailer(configured), target.ContentHash());
        }

        // A card left in an older core folder is copied into the current location first, and a
        // download then replaces it there. Writing the old location would leave the running core
        // starting without the save that was just downloaded.
        [Fact]
        public void Writes_a_download_to_the_configured_path_even_when_an_older_card_exists()
        {
            var configured = Path_("Game.ps2");
            var existing = Path.Combine(_dir, "other-folder", "Game.ps2");
            Directory.CreateDirectory(Path.GetDirectoryName(existing));
            File.WriteAllBytes(existing, Encoding.ASCII.GetBytes("old"));

            var target = new Pcsx2MemoryCardSaveTarget("retroarch", configured, existing, markHardcore: true);
            target.ApplyDownload(Encoding.ASCII.GetBytes("new"), null);

            Assert.Equal(Encoding.ASCII.GetBytes("new"), File.ReadAllBytes(configured));
            Assert.Equal(Encoding.ASCII.GetBytes("old"), File.ReadAllBytes(existing));

            // From now on the downloaded card is what negotiate sees, not the stale old one.
            Assert.Equal(Pcsx2MemoryCard.Md5HexWithTrailer(configured), target.ContentHash());
        }
    }
}
