using System.Buffers.Binary;
using System.Net;
using System.Text;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class DiscoveryTests
{
    [Fact]
    public void ProbeCarriesTheExpectedHeaderAndChecksum()
    {
        // python-kasa's fixed 16 byte probe ends in the checksum of itself with a placeholder in that place.
        Assert.Equal(0x463cb5d3u, TapoDiscovery.Crc32(Convert.FromHexString("0200000100000000000000005A6B7C8D")));

        var probe = TapoDiscovery.BuildProbe("key+/\n", [1, 2, 3, 4]);
        Assert.Equal(new byte[] { 2, 0, 0, 1 }, probe[..4]);
        Assert.Equal(probe.Length - 16, (int)BinaryPrimitives.ReadUInt16BigEndian(probe.AsSpan(4)));
        Assert.Contains("\"rsa_key\":\"key+/\\n\"", Encoding.UTF8.GetString(probe[16..]));
        var checksum = BinaryPrimitives.ReadUInt32BigEndian(probe.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(probe.AsSpan(12), 0x5A6B7C8D);
        Assert.Equal(checksum, TapoDiscovery.Crc32(probe));
    }

    [Fact]
    public void ReadsAnAnswerAndTrustsOnlyTheAddressItCameFrom()
    {
        byte[] answer = [.. new byte[16], .. Encoding.UTF8.GetBytes("""
            {"result":{"device_id":"seen","device_type":"SMART.TAPOBULB","device_model":"L530E(EU)","ip":"192.168.1.99",
             "mgt_encrypt_schm":{"is_support_https":false,"encrypt_type":"KLAP","http_port":80,"lv":2}},"error_code":0}
            """)];
        var sender = IPAddress.Parse("192.168.1.42");
        Assert.Equal(BulbServiceTests.Found("192.168.1.42"), TapoDiscovery.Parse(answer, sender));
        Assert.Null(TapoDiscovery.Parse(answer, IPAddress.Parse("8.8.8.8")));
        Assert.Null(TapoDiscovery.Parse(new byte[20], sender));
    }

    [Fact]
    public void AcceptsOtherTapoLightModelsAndIgnoresPlugs()
    {
        var ip = IPAddress.Parse("192.168.1.42");
        Assert.True(new TapoFound(ip, "1", "SMART.TAPOBULB", "L510E(EU)", "KLAP", 80).IsLight);
        Assert.True(new TapoFound(ip, "2", "SMART.TAPOBULB", "L630(EU)", "KLAP", 80).IsLight);
        Assert.True(new TapoFound(ip, "3", "SMART.TAPOBULB", "L900(EU)", "KLAP", 80).IsLight);
        Assert.False(new TapoFound(ip, "4", "SMART.TAPOPLUG", "P100(EU)", "KLAP", 80).IsLight);
    }
}
