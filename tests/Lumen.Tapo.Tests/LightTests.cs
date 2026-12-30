using System.Text.Json;
using Lumen.Core;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class LightTests
{
    internal const string Fixture = """
        {"device_id":"test-bulb","model":"L530E","nickname":"S2l0Y2hlbg==","fw_ver":"1.1.0",
         "device_on":true,"brightness":64,"color_temp":0,"hue":120,"saturation":100,"color_temp_range":[2500,6500]}
        """;

    internal static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void ReadsStableIdAndColour()
    {
        var bulb = TapoLight.Read(Parse(Fixture));
        Assert.Equal("test-bulb", bulb.Bulb.Id);
        Assert.Equal("Kitchen", bulb.Bulb.Name);
        Assert.Equal(new LightState(true, 64, LightMode.Colour, 0, 255, 0, 50), bulb.State);
    }

    [Fact]
    public void ReadsWhiteTemperatureAndDoesNotTurnOnWhenOnlyBrightnessChanges()
    {
        var bulb = TapoLight.Read(Parse(Fixture.Replace("\"color_temp\":0", "\"color_temp\":3500", StringComparison.Ordinal)));
        Assert.Equal(LightMode.White, bulb.State.Mode);
        Assert.Equal(25, bulb.State.Warmth);
        var change = Write(bulb, new LightChange { Brightness = 30 });
        Assert.Equal(30, change.GetProperty("brightness").GetInt32());
        Assert.False(change.TryGetProperty("device_on", out _));
        Assert.False(change.TryGetProperty("color_temp", out _));
    }

    [Fact]
    public void WritesRgbOrWhiteAndPower()
    {
        var bulb = TapoLight.Read(Parse(Fixture));
        var rgb = Write(bulb, new LightChange { Colour = (0, 0, 255), IsOn = true });
        Assert.Equal(240, rgb.GetProperty("hue").GetInt32());
        Assert.Equal(100, rgb.GetProperty("saturation").GetInt32());
        Assert.Equal(0, rgb.GetProperty("color_temp").GetInt32());
        Assert.True(rgb.GetProperty("device_on").GetBoolean());
        var white = Write(bulb, new LightChange { Warmth = 75 });
        Assert.Equal(5500, white.GetProperty("color_temp").GetInt32());
        Assert.False(white.TryGetProperty("hue", out _));
    }

    [Fact]
    public void SupportsDimmableWhiteBulbsAndSkipsUnsupportedProperties()
    {
        var bulb = TapoLight.Read(Parse("""
            {"device_id":"l510-1","model":"L510E","nickname":"SGFsbHdheQ==","fw_ver":"1.2.0",
             "device_on":true,"brightness":45}
            """));
        Assert.Equal("Hallway", bulb.Bulb.Name);
        Assert.True(bulb.SupportsBrightness);
        Assert.False(bulb.SupportsColour);
        Assert.False(bulb.SupportsWarmth);
        Assert.Equal(LightMode.White, bulb.State.Mode);
        Assert.Equal(45, bulb.State.Brightness);
        Assert.False(bulb.HasChanges(new LightChange { Colour = (255, 0, 0) }));
        Assert.True(bulb.HasChanges(new LightChange { Brightness = 80, Colour = (255, 0, 0) }));

        var written = Write(bulb, new LightChange { Brightness = 80, Colour = (255, 0, 0) });
        Assert.Equal(80, written.GetProperty("brightness").GetInt32());
        Assert.False(written.TryGetProperty("hue", out _));
        Assert.False(written.TryGetProperty("color_temp", out _));
    }

    [Fact]
    public void SupportsRgbOnlyLightStripsWithoutColorTemp()
    {
        var strip = TapoLight.Read(Parse("""
            {"device_id":"l900-1","model":"L900","nickname":"RGVzaw==","fw_ver":"1.0.5",
             "device_on":true,"brightness":70,"hue":240,"saturation":100}
            """));
        Assert.Equal("Desk", strip.Bulb.Name);
        Assert.True(strip.SupportsColour);
        Assert.False(strip.SupportsWarmth);
        Assert.Equal(LightMode.Colour, strip.State.Mode);

        var written = Write(strip, new LightChange { Colour = (0, 255, 0) });
        Assert.Equal(120, written.GetProperty("hue").GetInt32());
        Assert.False(written.TryGetProperty("color_temp", out _));
    }

    [Fact]
    public void RejectsUnsupportedDeviceType()
    {
        Assert.Throws<InvalidOperationException>(() => TapoLight.Read(Parse(Fixture.Replace("L530E", "P100", StringComparison.Ordinal))));
    }

    private static JsonElement Write(TapoLight bulb, LightChange change)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            bulb.WriteChange(json, change);
            json.WriteEndObject();
        }
        using var doc = JsonDocument.Parse(stream.ToArray());
        return doc.RootElement.Clone();
    }
}
