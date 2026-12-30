using Lumen.Core;

namespace Lumen.Presentation.Look;

public enum DayTime { Dawn, Day, Sunset, Night }

/// <summary>What the wallpaper is coloured for. A clear sunset is the approved picture as it is.</summary>
public readonly record struct Mood(DayTime Time, Sky Sky)
{
    /// <summary>The weather says when it is night or sunset. With no weather, the clock does.</summary>
    public static Mood At(int hour, Sky? sky, bool isNight, bool isSunset)
    {
        var time = sky is null
            ? hour switch { < 6 or >= 20 => DayTime.Night, < 9 => DayTime.Dawn, >= 17 => DayTime.Sunset, _ => DayTime.Day }
            : isNight ? DayTime.Night : isSunset ? DayTime.Sunset : hour < 9 ? DayTime.Dawn : hour >= 18 ? DayTime.Sunset : DayTime.Day;
        return new(time, sky ?? Sky.Clear);
    }
}

/// <summary>
/// The wallpaper, drawn in code. It is a mesh gradient: a soft blend between a grid of colours, with pools of
/// colour where the approved picture has them. Each time of day and sky has its own colours.
/// It is drawn once for each mood, so it costs nothing in between.
/// </summary>
public static class Backdrop
{
    private const int Across = 12;
    private const int Down = 9;

    /// <summary>Fills a picture with blue, green, red and alpha bytes for a mood.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static byte[] Draw(int width, int height, Mood mood) => Draw(width, height, Pools(mood));

    /// <summary>Fills a picture with blue, green, red and alpha bytes using custom colour pools (0xRRGGBB).</summary>
    public static byte[] Draw(int width, int height, ReadOnlySpan<int> pools)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 2);
        ArgumentOutOfRangeException.ThrowIfZero(pools.Length);
        var points = Mesh(pools);
        var pixels = new byte[width * height * 4];
        var columns = new (int At, float A, float B, float C, float D)[width];
        for (var x = 0; x < width; x++) columns[x] = Weights((float)x / (width - 1), Across);

        Parallel.For(0, height, y =>
        {
            var row = Weights((float)y / (height - 1), Down);
            Span<float> line = stackalloc float[Across * 3];
            for (var i = 0; i < line.Length; i++)
            {
                float Point(int down) => points[(row.At + down) * Across * 3 + i];
                line[i] = Point(0) * row.A + Point(1) * row.B + Point(2) * row.C + Point(3) * row.D;
            }
            for (var x = 0; x < width; x++)
            {
                var c = columns[x];
                // A fixed fine pattern, less than one shade deep, hides the steps between shades.
                var grain = ((x * 13 + y * 7) % 16 ^ (x * 5 + y * 11) % 16) / 16f;
                var at = (y * width + x) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var i = c.At * 3 + channel;
                    var value = line[i] * c.A + line[i + 3] * c.B + line[i + 6] * c.C + line[i + 9] * c.D;
                    pixels[at + 2 - channel] = (byte)Math.Clamp(value + grain, 0f, 255f);
                }
                pixels[at + 3] = 255;
            }
        });
        return pixels;
    }

    /// <summary>
    /// Where the seven pools of colour sit, across and then down: top left, top right, upper middle, left,
    /// bottom left, bottom right and middle right.
    /// </summary>
    private static ReadOnlySpan<float> Places =>
        [0.08f, 0.08f, 0.92f, 0.06f, 0.40f, 0.30f, 0.00f, 0.68f, 0.32f, 0.96f, 0.80f, 0.80f, 0.70f, 0.44f];

    /// <summary>Red, green and blue for each point of the grid, taking the most from the nearest pools.</summary>
    private static float[] Mesh(ReadOnlySpan<int> pools)
    {
        var count = Math.Min(pools.Length, Places.Length / 2);
        var points = new float[Across * Down * 3];
        for (var down = 0; down < Down; down++)
        {
            for (var across = 0; across < Across; across++)
            {
                // The outer points lie just off the screen.
                var (x, y) = ((across - 1f) / (Across - 3), (down - 1f) / (Down - 3));
                var (red, green, blue, total) = (0f, 0f, 0f, 0f);
                for (var pool = 0; pool < count; pool++)
                {
                    var (dx, dy) = ((x - Places[pool * 2]) * 1.4f, y - Places[pool * 2 + 1]);
                    var weight = MathF.Exp(-(dx * dx + dy * dy) / 0.11f) + 0.000001f;
                    red += ((pools[pool] >> 16) & 255) * weight;
                    green += ((pools[pool] >> 8) & 255) * weight;
                    blue += (pools[pool] & 255) * weight;
                    total += weight;
                }
                var at = (down * Across + across) * 3;
                (points[at], points[at + 1], points[at + 2]) = (red / total, green / total, blue / total);
            }
        }
        return points;
    }

    /// <summary>The seven colours for a mood, in the order of the places. White words stay readable on all of them.</summary>
    public static int[] Pools(Mood mood)
    {
        int[] clear = mood.Time switch
        {
            DayTime.Dawn => [0x46458A, 0x6E6CB0, 0xB0608E, 0xF28C6A, 0xEDA27C, 0x3F8CA8, 0xD0749A],
            DayTime.Sunset => [0x5E2F6E, 0x54468C, 0xD04C5C, 0xFA7A14, 0xFA9E24, 0xB83A72, 0xEE5C24],
            DayTime.Night => [0x171A40, 0x10204C, 0x2C2260, 0x3C2858, 0x26357E, 0x06425A, 0x182654],
            _ => [0x2444A8, 0x3C8CE0, 0x1C66D2, 0x5C68D8, 0x48A8F4, 0x0098B4, 0x1886DC],
        };
        int[] sky = mood.Sky switch
        {
            Sky.PartlyCloudy => [0x315490, 0x6C9CCC, 0x4474B8, 0x7C78BC, 0x78ACDC, 0x1E8C98, 0x5C94C8],
            Sky.Cloudy => [0x40465C, 0x6C7C94, 0x555E70, 0x7C6E7E, 0x8894A8, 0x3A6C70, 0x5E6C80],
            Sky.Fog => [0x55586A, 0x808A96, 0x6E6C76, 0x8C7C80, 0x959CA0, 0x547C76, 0x7C868A],
            Sky.Rain => [0x1C2638, 0x34547A, 0x26384E, 0x40385C, 0x4C6A8C, 0x08586A, 0x2C4660],
            Sky.Storm => [0x100E24, 0x222858, 0x34184C, 0x4C2052, 0x3A347A, 0x083848, 0x1C1A3C],
            Sky.Snow => [0x46587C, 0x8CACD0, 0x647CA0, 0x9684AC, 0xA0C0DC, 0x468CA0, 0x7490B4],
            _ => clear,
        };
        if (mood.Sky == Sky.Clear) return clear;
        // Some of the dawn or sunset comes through, more of it through a broken sky.
        var through = mood.Time is DayTime.Day or DayTime.Night ? 0f
            : mood.Sky == Sky.PartlyCloudy ? 0.7f : mood.Sky is Sky.Cloudy or Sky.Snow ? 0.35f : 0.18f;
        var night = mood.Time == DayTime.Night;
        var colours = new int[sky.Length];
        for (var i = 0; i < colours.Length; i++)
        {
            int Channel(int shift, float dark)
            {
                var value = (sky[i] >> shift) & 255;
                var mixed = value + (((clear[i] >> shift) & 255) - value) * through;
                return (int)(night ? mixed * dark : mixed) << shift;
            }
            colours[i] = Channel(16, 0.36f) | Channel(8, 0.38f) | Channel(0, 0.48f);
        }
        return colours;
    }

    /// <summary>The four points around a place, and how much each one counts.</summary>
    private static (int At, float A, float B, float C, float D) Weights(float place, int count)
    {
        var s = place * (count - 3);
        var at = Math.Min((int)s, count - 4);
        var f = s - at;
        var g = 1 - f;
        return (at, g * g * g / 6, (3 * f * f * f - 6 * f * f + 4) / 6, (-3 * f * f * f + 3 * f * f + 3 * f + 1) / 6, f * f * f / 6);
    }
}
