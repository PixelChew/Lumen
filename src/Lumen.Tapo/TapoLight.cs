using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

internal sealed record TapoLight(Bulb Bulb, LightState State, int MinKelvin, int MaxKelvin)
{
    public static TapoLight Read(JsonElement device)
    {
        var id = device.GetProperty("device_id").GetString();
        var model = device.GetProperty("model").GetString();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(model)
            || !model.StartsWith("L", StringComparison.OrdinalIgnoreCase)
            || !device.TryGetProperty("hue", out var hue) || !device.TryGetProperty("saturation", out var saturation)
            || !device.TryGetProperty("color_temp", out var temperature))
            throw new InvalidOperationException("This is not a supported colour and white Tapo bulb");

        // This first adapter deliberately supports full-colour L530/L535 devices only; their advertised
        // colour-temperature range (when supplied) takes precedence over the model's documented range.
        if (!model.StartsWith("L530", StringComparison.OrdinalIgnoreCase) &&
            !model.StartsWith("L535", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This Tapo model has not been enabled");
        var min = 2500;
        var max = 6500;
        if (device.TryGetProperty("color_temp_range", out var range) && range.ValueKind == JsonValueKind.Array && range.GetArrayLength() == 2
            && range[0].TryGetInt32(out var low) && range[1].TryGetInt32(out var high)
            && low >= 1000 && high <= 12000 && high > low)
            (min, max) = (low, high);

        var name = model;
        if (device.TryGetProperty("nickname", out var nickname) && nickname.ValueKind == JsonValueKind.String)
        {
            try { name = Encoding.UTF8.GetString(Convert.FromBase64String(nickname.GetString()!)); }
            catch (FormatException) { /* Leave the model as the name. */ }
        }
        if (string.IsNullOrWhiteSpace(name)) name = model;
        var firmware = device.TryGetProperty("fw_ver", out var fw) ? fw.GetString() ?? "" : "";
        var kelvin = temperature.GetInt32();
        var rgb = RgbFromHs(hue.GetInt32(), saturation.GetInt32());
        var state = new LightState(device.GetProperty("device_on").GetBoolean(),
            Math.Clamp(device.GetProperty("brightness").GetInt32(), 1, 100),
            kelvin > 0 ? LightMode.White : LightMode.Colour, rgb.R, rgb.G, rgb.B,
            kelvin > 0 ? Math.Clamp((int)Math.Round((kelvin - min) * 100.0 / (max - min)), 0, 100) : 50);
        return new TapoLight(new Bulb(id, name, model, firmware), state, min, max);
    }

    public void WriteChange(Utf8JsonWriter writer, LightChange change)
    {
        if (change.IsOn is { } on) writer.WriteBoolean("device_on", on);
        if (change.Brightness is { } brightness) writer.WriteNumber("brightness", Math.Clamp(brightness, 1, 100));
        if (change.Colour is { } colour)
        {
            var (hue, saturation) = HsFromRgb(colour);
            writer.WriteNumber("color_temp", 0);
            writer.WriteNumber("hue", hue);
            writer.WriteNumber("saturation", saturation);
        }
        if (change.Warmth is { } warmth)
            writer.WriteNumber("color_temp", MinKelvin + (int)Math.Round((MaxKelvin - MinKelvin) * Math.Clamp(warmth, 0, 100) / 100.0));
    }

    internal static (byte R, byte G, byte B) RgbFromHs(int hue, int saturation)
    {
        var h = ((hue % 360) + 360) % 360 / 60.0;
        var c = Math.Clamp(saturation, 0, 100) / 100.0;
        var x = c * (1 - Math.Abs(h % 2 - 1));
        (double r, double g, double b) = (int)h switch
        {
            0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x),
            3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x)
        };
        byte Channel(double v) => (byte)Math.Round((v + 1 - c) * 255);
        return (Channel(r), Channel(g), Channel(b));
    }

    internal static (int Hue, int Saturation) HsFromRgb((byte R, byte G, byte B) rgb)
    {
        var r = rgb.R / 255.0;
        var g = rgb.G / 255.0;
        var b = rgb.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        if (d == 0) return (0, 0);
        var h = max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        var hue = ((int)Math.Round(h * 60) % 360 + 360) % 360;
        return (hue, (int)Math.Round(d / max * 100));
    }
}
