using System.Globalization;
using Lumen.Core;

namespace Lumen.Presentation.Lights;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static bool TryParse(string? text, out Rgb colour)
    {
        colour = default;
        if (text is not { Length: 7 } || text[0] != '#') return false;
        if (!int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) return false;
        colour = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <param name="hue">0 to 360.</param>
    /// <param name="saturation">0 to 1.</param>
    /// <param name="value">0 to 1.</param>
    public static Rgb FromHsv(double hue, double saturation, double value)
    {
        byte Part(double n)
        {
            var k = (n + hue / 60) % 6;
            return (byte)Math.Round(255 * (value - value * saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return new Rgb(Part(5), Part(3), Part(1));
    }

    /// <summary>The brightest of red, green and blue, 0 to 1.</summary>
    public double Value => Math.Max((int)R, Math.Max((int)G, B)) / 255.0;

    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>True when a black icon reads better than a white one on this colour.</summary>
    public bool IsLight
    {
        get
        {
            static double Linear(byte c) => Math.Pow(c / 255.0, 2.2);
            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B) > 0.2;
        }
    }
}

/// <summary>The colours and whites offered when nothing else has been chosen, taken from the approved pictures.</summary>
public static class Palette
{
    public static IReadOnlyList<Rgb> Colours { get; } =
        [new(0xFF, 0x44, 0x38), new(0xFF, 0x8A, 0x2A), new(0x3C, 0xCB, 0x5A), new(0x0F, 0xC9, 0xB4), new(0x2B, 0x55, 0xFF)];

    /// <summary>Five whites, from warmest (0) to coolest (100).</summary>
    public static IReadOnlyList<Rgb> Whites { get; } =
        [new(0xFF, 0xB4, 0x6B), new(0xFF, 0xD8, 0xA8), new(0xFF, 0xF4, 0xE4), new(0xF5, 0xF8, 0xFF), new(0xCF, 0xE4, 0xFF)];

    public static int WarmthOf(int whiteIndex) => whiteIndex * 100 / (Whites.Count - 1);

    /// <summary>How a white of this warmth looks on screen.</summary>
    public static Rgb White(int warmth)
    {
        var place = Math.Clamp(warmth, 0, 100) / 100.0 * (Whites.Count - 1);
        var from = Math.Min((int)place, Whites.Count - 2);
        var (a, b, t) = (Whites[from], Whites[from + 1], place - from);
        byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return new Rgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    public static Rgb Of(LightState state) =>
        state.Mode == LightMode.White ? White(state.Warmth) : new Rgb(state.R, state.G, state.B);

    /// <summary>The five saved colours. Any that are missing or damaged fall back to the default in that place.</summary>
    public static IReadOnlyList<Rgb> From(IReadOnlyList<string> saved) =>
        [.. Colours.Select((fallback, i) => i < saved.Count && Rgb.TryParse(saved[i], out var colour) ? colour : fallback)];
}
