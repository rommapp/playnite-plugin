using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using RomM.Models.RomM.Save;
using Xunit;

namespace RomM.Tests
{
    public class RomMSaveRecoveryTests
    {
        [Fact]
        public void Selects_the_newest_compatible_ps2_autosave_for_the_requested_rom()
        {
            var saves = new List<RomMSaveRecord>
            {
                Save(1, 6092, "retroarch", "autosave", "ps2", new DateTime(2026, 12, 14, 1, 0, 0, DateTimeKind.Utc)),
                Save(2, 6092, "armsx2", "autosave", "ps2", new DateTime(2026, 12, 14, 3, 0, 0, DateTimeKind.Utc)),
                Save(3, 2463, "armsx2", "autosave", "ps2", new DateTime(2026, 12, 14, 4, 0, 0, DateTimeKind.Utc)),
                Save(4, 6092, "retroarch", "state", "ps2", new DateTime(2026, 12, 14, 5, 0, 0, DateTimeKind.Utc)),
                Save(5, 6092, "retroarch", "autosave", "srm", new DateTime(2026, 12, 14, 6, 0, 0, DateTimeKind.Utc)),
                Save(6, 6092, "armsx2", "autosave", "ps2", new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc), missing: true),
            };

            var selected = RomMSaveRecovery.FindLatestPcsx2Save(saves, 6092, "autosave");

            Assert.NotNull(selected);
            Assert.Equal(2, selected.Id);
            Assert.Equal("armsx2", selected.Emulator);
        }

        [Fact]
        public void Parses_the_romm_save_list_shape_used_for_missing_card_recovery()
        {
            const string json = "{\"value\":[{\"id\":68,\"rom_id\":6092,\"file_name\":\"Game.ps2\",\"file_extension\":\"ps2\",\"slot\":\"autosave\",\"emulator\":\"retroarch\",\"updated_at\":\"2026-12-14T01:57:49+00:00\",\"missing_from_fs\":false}],\"Count\":1}";

            var saves = RomMSaveRecovery.ParseSaveList(json);
            var selected = RomMSaveRecovery.FindLatestPcsx2Save(saves, 6092, "autosave");

            Assert.NotNull(selected);
            Assert.Equal(68, selected.Id);
            Assert.Equal("Game.ps2", selected.FileName);
        }

        [Fact]
        public void Parses_the_raw_array_returned_by_the_saves_endpoint()
        {
            const string json = "[{\"id\":68,\"rom_id\":6092,\"file_name\":\"Game.ps2\",\"file_extension\":\"ps2\",\"slot\":\"autosave\",\"emulator\":\"retroarch\",\"updated_at\":\"2026-12-14T01:57:49+00:00\",\"missing_from_fs\":false}]";

            var saves = RomMSaveRecovery.ParseSaveList(json);
            var selected = RomMSaveRecovery.FindLatestPcsx2Save(saves, 6092, "autosave");

            Assert.NotNull(selected);
            Assert.Equal(68, selected.Id);
        }

        [Fact]
        public void Reads_a_timestamp_without_a_zone_as_utc()
        {
            const string json = "[{\"id\":68,\"rom_id\":6092,\"updated_at\":\"2026-12-14T01:57:49\"}]";
            var settings = new JsonSerializerSettings { DateTimeZoneHandling = DateTimeZoneHandling.Utc };

            var save = Assert.Single(RomMSaveRecovery.ParseSaveList(json, settings));

            Assert.Equal(DateTimeKind.Utc, save.UpdatedAt.Kind);
            Assert.Equal(new DateTime(2026, 12, 14, 1, 57, 49, DateTimeKind.Utc), save.UpdatedAt);
        }

        [Fact]
        public void Leaves_a_save_alone_when_this_device_stopped_tracking_it()
        {
            const string json = "[{\"id\":68,\"rom_id\":6092,\"file_name\":\"Game.ps2\",\"file_extension\":\"ps2\",\"slot\":\"autosave\",\"emulator\":\"retroarch\",\"updated_at\":\"2026-12-14T01:57:49+00:00\",\"device_syncs\":[{\"device_id\":\"this-pc\",\"is_untracked\":true},{\"device_id\":\"other-pc\",\"is_untracked\":false}]}]";

            var saves = RomMSaveRecovery.ParseSaveList(json);

            Assert.Null(RomMSaveRecovery.FindLatestPcsx2Save(saves, 6092, "autosave", "this-pc"));
            Assert.NotNull(RomMSaveRecovery.FindLatestPcsx2Save(saves, 6092, "autosave", "other-pc"));
        }

        private static RomMSaveRecord Save(
            int id,
            int romId,
            string emulator,
            string slot,
            string extension,
            DateTime updatedAt,
            bool missing = false)
        {
            return new RomMSaveRecord
            {
                Id = id,
                RomId = romId,
                FileName = "Game." + extension,
                FileExtension = extension,
                Slot = slot,
                Emulator = emulator,
                UpdatedAt = updatedAt,
                MissingFromFileSystem = missing,
            };
        }
    }
}
