using System.Net;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.LanLights.Tests;

public sealed class ProtocolTests
{
    private static readonly IPAddress Host = IPAddress.Parse("192.168.1.42");
    private const string Advertisement = "HTTP/1.1 200 OK\r\nLocation: yeelight://192.168.1.42:55443\r\nid: 0x1234\r\nmodel: color\r\nfw_ver: 18\r\nsupport: get_prop set_power set_bright set_rgb set_ct_abx\r\nname: Desk\r\n\r\n";

    [Fact]
    public void YeelightRequiresAdvertisedCapabilitiesAndMatchingAddress()
    {
        var device = Assert.IsType<FoundLight>(YeelightProtocol.ParseDiscovery(Advertisement, Host));
        Assert.Equal("0000000000001234", device.Bulb.Id);
        Assert.Equal("Desk", device.Bulb.Name);
        Assert.Null(YeelightProtocol.ParseDiscovery(Advertisement.Replace(" set_rgb", ""), Host));
        Assert.Null(YeelightProtocol.ParseDiscovery(Advertisement, IPAddress.Parse("192.168.1.44")));
        Assert.Null(YeelightProtocol.ParseDiscovery(Advertisement.Replace("55443", "80"), Host));
    }

    [Fact]
    public void YeelightJsonAndPropertiesUseDocumentedProtocol()
    {
        var encoded = YeelightProtocol.Encode(5, "set_rgb", writer => { writer.WriteNumberValue(16711680); writer.WriteStringValue("sudden"); writer.WriteNumberValue(0); });
        Assert.EndsWith("\r\n", Encoding.UTF8.GetString(encoded));
        using var json = JsonDocument.Parse(encoded);
        Assert.Equal(5, json.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("set_rgb", json.RootElement.GetProperty("method").GetString());
        Assert.Equal(16711680, json.RootElement.GetProperty("params")[0].GetInt32());
        var colour = YeelightProtocol.ParseState(["on","34","1","16711680","4000","0","100"]);
        Assert.Equal(new LightState(true,34,LightMode.Colour,255,0,0,48),colour);
        var white = YeelightProtocol.ParseState(["off","80","2","0","6500","0","0"]);
        Assert.False(white.IsOn); Assert.Equal(100,white.Warmth);
        var hsv = YeelightProtocol.ParseState(["on","50","3","0","4000","120","100"]);
        Assert.Equal((0,255,0), ((int)hsv.R,(int)hsv.G,(int)hsv.B));
        Assert.Throws<InvalidOperationException>(() => YeelightProtocol.ParseState(["on","100","1","no","","",""]));
    }

    [Fact]
    public void SurplifeRequiresMatchingIdentityAndChecksummedLegacyFrames()
    {
        var found = Assert.IsType<FoundLight>(SurplifeProtocol.ParseDiscovery("192.168.1.42,001122334455,Example",Host));
        Assert.Equal("001122334455",found.Bulb.Id);
        Assert.Null(SurplifeProtocol.ParseDiscovery("192.168.1.43,001122334455,Example",Host));
        Assert.Null(SurplifeProtocol.ParseDiscovery("192.168.1.42,bad,Example",Host));
        var packet = SurplifeProtocol.Frame([0x81,0x35,0x23,0x61,0x21,0x06,0x80,0,0,0,1,0,0xf0]);
        var state = SurplifeProtocol.ParseState(packet);
        Assert.Equal(50,state.Brightness); Assert.Equal(255,state.R); Assert.Equal(LightMode.Colour,state.Mode);
        Assert.Equal(new byte[] { 0x31,0x80,0,0,0,0,0xf0,0x0f,0xb0 }, SurplifeProtocol.Levels(state,new LightChange { Brightness = 50 }));
        packet[^1] ^= 1;
        Assert.Throws<InvalidOperationException>(() => SurplifeProtocol.ParseState(packet));
        Assert.Throws<InvalidOperationException>(() => SurplifeProtocol.ParseState(SurplifeProtocol.Frame([0x81,0x33,0x23,0x61,0x21,0x06,0x80,0,0,0,1,0,0xf0])));
    }

    [Fact]
    public void SurplifeWhiteLevelsSeparateWarmAndCoolChannels()
    {
        var state = new LightState(true,100,LightMode.White,0,0,0,50);
        var bytes = SurplifeProtocol.Levels(state,new LightChange { Brightness = 100, Warmth = 100 });
        Assert.Equal(new byte[] { 0x31,0,0,0,0,0xff,0x0f,0x0f,0x4e }, bytes);
    }
}
