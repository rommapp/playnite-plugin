using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace RomM.Models.RomM.Platform
{
public class RomMPlatform : IEquatable<RomMPlatform>
    {
        public bool Equals(RomMPlatform other)
        {
            if (Object.ReferenceEquals(other, null)) return false;
            if (Object.ReferenceEquals(other, this)) return true;
            // Not Name: two platforms can share one, and the settings dropdown would then show and
            // save the first of them whichever was picked.
            return this.Id == other.Id;
        }

        public sealed override bool Equals(object obj)
        {
            var otherMyItem = obj as RomMPlatform;
            if (Object.ReferenceEquals(otherMyItem, null)) return false;
            return otherMyItem.Equals(this);
        }

        public static bool operator ==(RomMPlatform myItem1, RomMPlatform myItem2)
        {
            return Object.Equals(myItem1, myItem2);
        }

        public static bool operator !=(RomMPlatform myItem1, RomMPlatform myItem2)
        {
            return !(myItem1 == myItem2);
        }
        public override int GetHashCode()
        {
            // Must agree with Equals (which compares Id) to honour the equality/hashcode contract.
            return this.Id;
        }

        [JsonProperty("id")]
        public int Id { get; set; }

        [JsonProperty("slug")]
        public string Slug { get; set; }

        [JsonProperty("fs_slug")]
        public string FsSlug { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("display_name")]
        public string DisplayName { get; set; }

        [JsonIgnore]
        public string PlayniteName => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;

        /// <summary>Whether the user renamed the platform in RomM.</summary>
        [JsonIgnore]
        public bool HasCustomName => !string.IsNullOrWhiteSpace(DisplayName) && DisplayName != Name;

        [JsonProperty("rom_count")]
        public int RomCount { get; set; }

        [JsonProperty("igdb_id")]
        public ulong? IgdbId { get; set; }

        [JsonProperty("sgdb_id")]
        public object SgdbId { get; set; }

        [JsonProperty("moby_id")]
        public object MobyId { get; set; }

        [JsonProperty("logo_path")]
        public string LogoPath { get; set; }

        [JsonProperty("firmware")]
        public List<RomMPlatformFirmware> Firmware { get; set; }

        [JsonProperty("created_at")]
        public DateTime CreatedAt { get; set; }

        [JsonProperty("updated_at")]
        public DateTime UpdatedAt { get; set; }
    }


}