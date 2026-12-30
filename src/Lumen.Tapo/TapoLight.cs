using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

internal sealed record TapoLight(
    Bulb Bulb,
    LightState State,
    bool SupportsBrightness,
    bool SupportsColour,
    bool SupportsWarmth,
    int MinKelvin,
    int MaxKelvin)
{
    public static TapoLight Read(JsonElement device)
    {
        var id = device.TryGetProperty("device_id", out var idProp) && idProp.ValueKind == JsonValueKind.String
            ? idProp.GetString() : null;
        var model = device.TryGetProperty("model", out var modelProp) && modelProp.ValueKind == JsonValueKind.String
            ? modelProp.GetString() : null;
        var type = device.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String
            ? typeProp.GetString() ?? "" : "";
        var isLightType = string.Equals(type, "SMART.TAPOBULB", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "SMART.TAPOLIGHT", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(model)
            || (!model.StartsWith("L", StringComparison.OrdinalIgnoreCase) && !isLightType)
            || !device.TryGetProperty("device_on", out var onProp)
            || onProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidOperationException("This is not a supported Tapo light");

        var brightnessVal = 100;
        var supportsBrightness = device.TryGetProperty("brightness", out var brightnessProp) && brightnessProp.TryGetInt32(out brightnessVal);
        if (!supportsBrightness) brightnessVal = 100;

        int hueVal = 0, satVal = 0;
        var supportsColour = device.TryGetProperty("hue", out var hueProp) && hueProp.TryGetInt32(out hueVal)
            && device.TryGetProperty("saturation", out var satProp) && satProp.TryGetInt32(out satVal);
        if (!supportsColour) (hueVal, satVal) = (0, 0);

        var kelvin = 0;
        var supportsWarmth = device.TryGetProperty("color_temp", out var tempProp) && tempProp.TryGetInt32(out kelvin);
        if (!supportsWarmth) kelvin = 0;

        var min = 2500;
        var max = 6500;
        if (device.TryGetProperty("color_temp_range", out var range) && range.ValueKind == JsonValueKind.Array && range.GetArrayLength() == 2
            && range[0].TryGetInt32(out var low) && range[1].TryGetInt32(out var high)
            && low >= 1000 && high <= 12000 && high > low)
            (min, max) = (low, high);

        var name = model;
        if (device.TryGetProperty("nickname", out var nickname) && nickname.ValueKind == JsonValueKind.String)
        {
            var raw = nickname.GetString()!;
            try { name = Encoding.UTF8.GetString(Convert.FromBase64String(raw)); }
            catch (FormatException) { name = raw; }
        }
        if (string.IsNullOrWhiteSpace(name)) name = model;
        var firmware = device.TryGetProperty("fw_ver", out var fw) && fw.ValueKind == JsonValueKind.String ? fw.GetString() ?? "" : "";

        var isColourMode = supportsColour && (!supportsWarmth || kelvin <= 0);
        var rgb = isColourMode ? RgbFromHs(hueVal, satVal) : ((byte)255, (byte)255, (byte)255);
        var warmth = supportsWarmth && kelvin > 0
            ? Math.Clamp((int)Math.Round((kelvin - min) * 100.0 / (max - min)), 0, 100)
            : 50;

        var state = new LightState(
            onProp.GetBoolean(),
            Math.Clamp(brightnessVal, 1, 100),
            isColourMode ? LightMode.Colour : LightMode.White,
            rgb.Item1, rgb.Item2, rgb.Item3,
            warmth);

        return new TapoLight(new Bulb(id, name, model, firmware), state, supportsBrightness, supportsColour, supportsWarmth, min, max);
    }

    public bool HasChanges(LightChange change) =>
        change.IsOn is not null
        || (change.Brightness is not null && SupportsBrightness)
        || (change.Colour is not null && SupportsColour)
        || (change.Warmth is not null && SupportsWarmth);

    public void WriteChange(Utf8JsonWriter writer, LightChange change)
    {
        if (change.IsOn is { } on) writer.WriteBoolean("device_on", on);
        if (change.Brightness is { } brightness && SupportsBrightness)
            writer.WriteNumber("brightness", Math.Clamp(brightness, 1, 100));
        if (change.Colour is { } colour && SupportsColour)
        {
            var (hue, saturation) = HsFromRgb(colour);
            if (SupportsWarmth) writer.WriteNumber("color_temp", 0);
            writer.WriteNumber("hue", hue);
            writer.WriteNumber("saturation", saturation);
        }
        if (change.Warmth is { } warmth && SupportsWarmth)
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
