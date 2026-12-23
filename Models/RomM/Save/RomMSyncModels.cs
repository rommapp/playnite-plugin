using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RomM.Models.RomM.Save
{
    /// <summary>
    /// A single locally-known save reported to POST /sync/negotiate. The server keys saves by
    /// (rom_id, slot) and compares <see cref="ContentHash"/> (MD5 hex) then <see cref="UpdatedAt"/>
    /// against its own copy to decide the sync action.
    /// </summary>
    public class RomMClientSaveState
    {
        [JsonProperty("rom_id")]
        public int RomId { get; set; }

        [JsonProperty("file_name")]
        public string FileName { get; set; }

        [JsonProperty("slot")]
        public string Slot { get; set; }

        [JsonProperty("emulator")]
        public string Emulator { get; set; }

        [JsonProperty("content_hash")]
        public string ContentHash { get; set; }

        [JsonProperty("updated_at")]
        public DateTime UpdatedAt { get; set; }

        [JsonProperty("file_size_bytes")]
        public long FileSizeBytes { get; set; }
    }

    public class RomMSyncNegotiatePayload
    {
        [JsonProperty("device_id")]
        public string DeviceId { get; set; }

        [JsonProperty("saves")]
        public List<RomMClientSaveState> Saves { get; set; } = new List<RomMClientSaveState>();
    }

    /// <summary>The action the server wants the client to perform for a given save.</summary>
    public static class RomMSyncAction
    {
        public const string Upload = "upload";
        public const string Download = "download";
        public const string Conflict = "conflict";
        public const string NoOp = "no_op";
    }

    public class RomMSyncOperation
    {
        [JsonProperty("action")]
        public string Action { get; set; }

        [JsonProperty("rom_id")]
        public int RomId { get; set; }

        [JsonProperty("save_id")]
        public int? SaveId { get; set; }

        [JsonProperty("file_name")]
        public string FileName { get; set; }

        [JsonProperty("slot")]
        public string Slot { get; set; }

        [JsonProperty("emulator")]
        public string Emulator { get; set; }

        [JsonProperty("reason")]
        public string Reason { get; set; }

        [JsonProperty("server_updated_at")]
        public DateTime? ServerUpdatedAt { get; set; }

        [JsonProperty("server_content_hash")]
        public string ServerContentHash { get; set; }
    }

    public class RomMSyncNegotiateResponse
    {
        [JsonProperty("session_id")]
        public int SessionId { get; set; }

        [JsonProperty("operations")]
        public List<RomMSyncOperation> Operations { get; set; } = new List<RomMSyncOperation>();

        [JsonProperty("total_upload")]
        public int TotalUpload { get; set; }

        [JsonProperty("total_download")]
        public int TotalDownload { get; set; }

        [JsonProperty("total_conflict")]
        public int TotalConflict { get; set; }

        [JsonProperty("total_no_op")]
        public int TotalNoOp { get; set; }
    }

    /// <summary>
    /// A save returned by GET /api/saves?rom_id=... . The sync recovery path uses this only when
    /// a PS2 memory card is missing locally and negotiate has no download operation (for example,
    /// because the device already confirmed an earlier download that was later deleted locally).
    /// </summary>
    public class RomMSaveRecord
    {
        [JsonProperty("id")]
        public int Id { get; set; }

        [JsonProperty("rom_id")]
        public int RomId { get; set; }

        [JsonProperty("file_name")]
        public string FileName { get; set; }

        [JsonProperty("file_extension")]
        public string FileExtension { get; set; }

        [JsonProperty("slot")]
        public string Slot { get; set; }

        [JsonProperty("emulator")]
        public string Emulator { get; set; }

        [JsonProperty("updated_at")]
        public DateTime UpdatedAt { get; set; }

        [JsonProperty("missing_from_fs")]
        public bool MissingFromFileSystem { get; set; }

        /// <summary>Each device's sync state for this save. Only sent when the request names a device.</summary>
        [JsonProperty("device_syncs")]
        public List<RomMDeviceSync> DeviceSyncs { get; set; }
    }

    public class RomMDeviceSync
    {
        [JsonProperty("device_id")]
        public string DeviceId { get; set; }

        [JsonProperty("is_untracked")]
        public bool IsUntracked { get; set; }
    }

    public class RomMSaveListResponse
    {
        [JsonProperty("value")]
        public List<RomMSaveRecord> Value { get; set; } = new List<RomMSaveRecord>();
    }

    internal static class RomMSaveRecovery
    {
        /// <summary>Parses both RomM API response shapes: a raw array or an object containing value.</summary>
        internal static List<RomMSaveRecord> ParseSaveList(string json, JsonSerializerSettings settings = null)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new List<RomMSaveRecord>();

            // Dates stay strings here so the serializer settings decide their zone. JToken.Parse
            // would turn a timestamp without one into an unspecified date first, which is later
            // read as local time.
            JToken token;
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
                token = JToken.ReadFrom(reader);

            if (token.Type == JTokenType.Array)
                return token.ToObject<List<RomMSaveRecord>>(JsonSerializer.Create(settings)) ?? new List<RomMSaveRecord>();

            if (token.Type == JTokenType.Object)
            {
                var value = token["value"] ?? token["items"];
                if (value is JArray)
                    return value.ToObject<List<RomMSaveRecord>>(JsonSerializer.Create(settings)) ?? new List<RomMSaveRecord>();
            }

            return new List<RomMSaveRecord>();
        }

        /// <summary>
        /// Selects the newest compatible Argosy/RetroArch PS2 autosave for a ROM. Other emulator
        /// formats are deliberately excluded because they cannot be written as a raw .ps2 card.
        /// Null when <paramref name="deviceId"/> stopped tracking that save: downloading it would
        /// start tracking it again.
        /// </summary>
        internal static RomMSaveRecord FindLatestPcsx2Save(
            IEnumerable<RomMSaveRecord> saves, int romId, string slot, string deviceId = null)
        {
            if (saves == null)
                return null;

            var latest = saves
                .Where(save => save != null &&
                               save.RomId == romId &&
                               !save.MissingFromFileSystem &&
                               string.Equals(save.Slot, slot, StringComparison.OrdinalIgnoreCase) &&
                               (string.Equals(save.Emulator, "retroarch", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(save.Emulator, "armsx2", StringComparison.OrdinalIgnoreCase)) &&
                               string.Equals(
                                   string.IsNullOrEmpty(save.FileExtension) ? Path.GetExtension(save.FileName) : "." + save.FileExtension.TrimStart('.'),
                                   ".ps2",
                                   StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(save => save.UpdatedAt)
                .ThenByDescending(save => save.Id)
                .FirstOrDefault();

            var untracked = latest?.DeviceSyncs != null &&
                            latest.DeviceSyncs.Any(sync => sync != null && sync.IsUntracked &&
                                                           string.Equals(sync.DeviceId, deviceId, StringComparison.Ordinal));

            return untracked ? null : latest;
        }
    }

    /// <summary>Payload for POST /sync/sessions/{id}/complete. play_sessions is omitted (null).</summary>
    public class RomMSyncCompletePayload
    {
        [JsonProperty("operations_completed")]
        public int OperationsCompleted { get; set; }

        [JsonProperty("operations_failed")]
        public int OperationsFailed { get; set; }
    }
}
