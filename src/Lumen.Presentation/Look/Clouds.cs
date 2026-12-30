using Lumen.Core;

namespace Lumen.Presentation.Look;

/// <summary>One cloud on a weather card, in the card's own pixels.</summary>
public readonly record struct Cloud(double Left, double Top, double Width, double Height, bool IsFront, bool IsFlipped);

/// <summary>Where the clouds sit on a weather card. The ones further back come first.</summary>
public static class Clouds
{
    private const double Shape = 2.4;

    public static IReadOnlyList<Cloud> Place(Sky sky, double width, double height)
    {
        if (sky == Sky.PartlyCloudy) return Few(width, height);
        if (sky is not (Sky.Cloudy or Sky.Rain or Sky.Storm)) return [];

        // A covered sky. The words stand out from these colours, so the clouds may pass behind them.
        return
        [
            At(0.08, 0.05, 0.32, false, false), At(0.37, 0.02, 0.34, false, true), At(0.67, 0.06, 0.30, false, false), At(0.94, 0.03, 0.36, false, true),
            At(0.21, 0.14, 0.38, true, true), At(0.54, 0.17, 0.32, true, false), At(0.81, 0.13, 0.42, true, false),
        ];

        Cloud At(double x, double top, double tall, bool isFront, bool isFlipped) =>
            new(width * x - height * tall * Shape / 2, height * top, height * tall * Shape, height * tall, isFront, isFlipped);
    }

    /// <summary>A broken sky is blue enough for white words and white clouds, so the clouds keep clear of the words.</summary>
    private static Cloud[] Few(double width, double height)
    {
        // A wide card has its words in the middle, about 96 tall, so the clouds sit above them.
        // A narrow card has words across the left and hours along the bottom, so they sit top right.
        var isWide = width >= height * 3.5;
        var room = isWide ? Math.Max(height * 0.015, height / 2 - 48) : height * 0.4;
        var tall = room - height * 0.015;

        Cloud At(double x, double top, double size, bool isFront, bool isFlipped) =>
            new(width * x - tall * size * Shape / 2, height * 0.015 + tall * top, tall * size * Shape, tall * size, isFront, isFlipped);

        return isWide
            ?
            [
                At(0.13, 0.12, 0.66, false, true), At(0.66, 0.06, 0.6, false, false), At(0.93, 0.2, 0.62, false, true),
                At(0.07, 0.18, 0.82, true, false), At(0.545, 0.08, 0.92, true, true), At(0.84, 0, 1, true, false),
            ]
            : [At(0.93, 0, 0.6, false, true), At(0.83, 0.22, 0.78, true, false)];
    }
}
