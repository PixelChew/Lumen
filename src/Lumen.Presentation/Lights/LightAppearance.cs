namespace Lumen.Presentation.Lights;

public enum LightIconState { Off, Unreachable, On }

/// <summary>
/// How a light's icon looks. Every place that shows one light takes its look from here.
/// The colour is the light's own colour or white, and the strength is how solid the disc is, which follows brightness.
/// </summary>
public sealed record LightAppearance(LightIconState State, Rgb Colour, double Strength)
{
    /// <summary>The disc at the faintest, so a light that is barely on still shows its colour.</summary>
    public const double Faintest = 0.22;
    /// <summary>A darker colour than this is lifted, because brightness is already shown by the strength.</summary>
    private const double DarkestColour = 0.6;
    /// <summary>Roughly what a tile shows behind a disc.</summary>
    private const int Behind = 0x50;

    public static LightAppearance Off { get; } = new(LightIconState.Off, default, 0);
    public static LightAppearance Unreachable { get; } = new(LightIconState.Unreachable, default, 0);

    public bool IsOn => State == LightIconState.On;

    /// <summary>True when a black bulb reads better than a white one on the disc as it appears.</summary>
    public bool HasDarkGlyph
    {
        get
        {
            byte Seen(byte c) => (byte)Math.Round(Behind + (c - Behind) * Strength);
            return IsOn && new Rgb(Seen(Colour.R), Seen(Colour.G), Seen(Colour.B)).IsLight;
        }
    }

    /// <param name="brightness">1 to 100.</param>
    public static LightAppearance From(bool isReachable, bool isOn, int brightness, Rgb colour)
    {
        if (!isReachable) return Unreachable;
        if (!isOn) return Off;
        var strength = Faintest + (1 - Faintest) * Math.Clamp(brightness, 1, 100) / 100.0;
        return new LightAppearance(LightIconState.On, Lifted(colour), strength);
    }

    public static LightAppearance From(LightLook look) => From(look.IsReachable, look.IsOn, look.Brightness, look.Colour);

    private static Rgb Lifted(Rgb c)
    {
        if (c.Value >= DarkestColour) return c;
        if (c.Value == 0) return new Rgb(255, 255, 255);
        var by = DarkestColour / c.Value;
        byte Up(byte x) => (byte)Math.Round(x * by);
        return new Rgb(Up(c.R), Up(c.G), Up(c.B));
    }
}
