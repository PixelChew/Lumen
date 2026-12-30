using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Look;

/// <summary>The two colours behind the Music screen. A cover with one colour has it twice.</summary>
public readonly record struct CoverColours(Rgb Main, Rgb Second);

/// <summary>Picks the two main colours of a cover by how much of it they fill.</summary>
public static class MainColour
{
    /// <summary>Above this share of the cover, both colours come from its bright parts.</summary>
    public const double BrightShare = 0.4;
    /// <summary>Colours closer than this are treated as one.</summary>
    private const double Apart = 70;

    private readonly record struct Patch(double Count, double R, double G, double B)
    {
        public double From(Patch o) => Math.Sqrt((R - o.R) * (R - o.R) + (G - o.G) * (G - o.G) + (B - o.B) * (B - o.B));
        public Rgb Colour => new((byte)Math.Round(R), (byte)Math.Round(G), (byte)Math.Round(B));
    }

    /// <param name="pixels">Blue, green, red, alpha for each pixel.</param>
    public static CoverColours? Of(ReadOnlySpan<byte> pixels)
    {
        // Eight levels of each of red, green and blue, with bright pixels counted on their own.
        var sums = new (int Count, long R, long G, long B)[1024];
        int all = 0, bright = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128) continue;
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            var isBright = IsBright(r, g, b);
            all++;
            if (isBright) bright++;
            ref var sum = ref sums[(isBright ? 512 : 0) | (r >> 5 << 6) | (g >> 5 << 3) | (b >> 5)];
            sum = (sum.Count + 1, sum.R + r, sum.G + g, sum.B + b);
        }
        if (all == 0) return null;

        var from = bright > all * BrightShare ? 512 : 0;
        List<Patch> patches = [];
        for (var i = from; i < sums.Length; i++)
        {
            var (count, r, g, b) = sums[i];
            if (count > 0) patches.Add(new Patch(count, (double)r / count, (double)g / count, (double)b / count));
        }
        var main = Take(patches);
        return new CoverColours(main.Colour, patches.Count > 0 ? Take(patches).Colour : main.Colour);
    }

    /// <summary>A strong colour that is not dark. White and grey are not bright colours.</summary>
    private static bool IsBright(int r, int g, int b)
    {
        int most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b));
        return most >= 140 && most - least >= most * 0.4;
    }

    /// <summary>Finds the colour that fills the most, and removes everything close to it.</summary>
    private static Patch Take(List<Patch> patches)
    {
        var centre = patches[0];
        double most = -1;
        foreach (var patch in patches)
        {
            var near = patches.Where(p => p.From(patch) < Apart / 2).Sum(p => p.Count);
            if (near > most) (centre, most) = (patch, near);
        }
        var group = patches.Where(p => p.From(centre) < Apart / 2).ToList();
        var count = group.Sum(p => p.Count);
        var taken = new Patch(count, group.Sum(p => p.R * p.Count) / count, group.Sum(p => p.G * p.Count) / count, group.Sum(p => p.B * p.Count) / count);
        patches.RemoveAll(p => p.From(taken) < Apart || p.From(centre) < Apart / 2);
        return taken;
    }

    /// <summary>
    /// The same colour near a set brightness. A dark colour stays dark, and a pale one is held back so white text can be read.
    /// </summary>
    public static Rgb Shade(Rgb colour, double brightness)
    {
        var most = Math.Max(1, Math.Max((int)colour.R, Math.Max((int)colour.G, colour.B)));
        var by = Math.Min(brightness * 255 / most, 2);
        var light = (0.2126 * Math.Pow(colour.R / 255.0, 2.2) + 0.7152 * Math.Pow(colour.G / 255.0, 2.2) + 0.0722 * Math.Pow(colour.B / 255.0, 2.2)) * Math.Pow(by, 2.2);
        if (light > MostLight) by *= Math.Pow(MostLight / light, 1 / 2.2);
        return new Rgb((byte)Math.Min(255, colour.R * by), (byte)Math.Min(255, colour.G * by), (byte)Math.Min(255, colour.B * by));
    }
    private const double MostLight = 0.25;
}
