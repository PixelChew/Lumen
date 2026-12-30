using Lumen.Presentation.Lights;
using Microsoft.UI.Xaml;

namespace Lumen.App;

/// <summary>Sizes measured from the approved pictures, one set for each tile layout.</summary>
public static class TileMetrics
{
    private sealed record Set(double Circle, double Inset, double Glyph, double Name, double Status, double Left, double Bottom);

    private static Set For(TileSize size) => size switch
    {
        TileSize.HomeSmall => new(56, 14, 24, 24, 18, 14, 8),
        TileSize.HomeTall => new(72, 20, 30, 26, 18, 20, 19),
        TileSize.Grid => new(64, 20, 27, 22, 16, 20, 18),
        TileSize.Quad => new(72, 22, 30, 26, 18, 22, 21),
        TileSize.Half => new(96, 30, 40, 36, 22, 30, 27),
        TileSize.Tall => new(84, 27, 38, 30, 18, 26, 25),
        _ => new(64, 14, 27, 24, 18, 14, 8),
    };

    public static double Circle(TileSize size) => For(size).Circle;
    public static Thickness CircleMargin(TileSize size) => new(For(size).Inset, For(size).Inset, 0, 0);
    public static Thickness DiscsMargin(TileSize size) => new(For(size).Inset, For(size).Inset, For(size).Inset, 0);
    public static Thickness CountMargin(TileSize size) => new(0, 0, For(size).Left, For(size).Bottom);
    public static double Glyph(TileSize size) => For(size).Glyph;
    public static double Name(TileSize size) => For(size).Name;
    public static double Status(TileSize size) => For(size).Status;
    public static Thickness TextMargin(TileSize size) => new(For(size).Left, 0, 12, For(size).Bottom);
    public static bool HasSlider(TileSize size) => size is TileSize.Half or TileSize.Tall;
    public static Thickness SliderMargin(TileSize size) => size == TileSize.Tall ? new(0, 159, 0, 141) : new(0, 175, 0, 157);
}
