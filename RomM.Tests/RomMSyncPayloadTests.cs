using Newtonsoft.Json.Linq;
using RomM.Models.RomM.Save;
using Xunit;

namespace RomM.Tests
{
    public class RomMSyncPayloadTests
    {
        // Without the flag, RomM treats a save that went missing locally as deleted on purpose.
        [Fact]
        public void Negotiate_asks_for_missing_saves_of_the_one_rom()
        {
            var json = JObject.FromObject(new RomMSyncNegotiatePayload { DeviceId = "device", RomIds = { 142 } });

            Assert.True((bool)json["restore_unlisted"]);
            Assert.Equal(new[] { 142 }, json["rom_ids"].ToObject<int[]>());
        }
    }
}
