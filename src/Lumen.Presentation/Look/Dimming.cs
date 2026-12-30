namespace Lumen.Presentation.Look;

/// <summary>How bright the untouched screen stays. Never above half, and darker still in a dark room.</summary>
public static class Dimming
{
    public const double Darkest = 0.15;
    public const double Lightest = 0.5;
    public static readonly TimeSpan After = TimeSpan.FromMinutes(5);
    private const double DarkRoom = 10;
    private const double BrightRoom = 1000;

    /// <param name="lux">From the light sensor. Null when there is none.</param>
    public static double Brightness(double? lux)
    {
        if (lux is not { } light || double.IsNaN(light)) return Lightest;
        var place = Math.Log10(Math.Clamp(light, DarkRoom, BrightRoom) / DarkRoom) / Math.Log10(BrightRoom / DarkRoom);
        return Darkest + (Lightest - Darkest) * place;
    }
}