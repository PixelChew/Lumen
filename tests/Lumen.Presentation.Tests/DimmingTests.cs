using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;

namespace Lumen.Presentation.Tests;

public class DimmingTests
{
    [Theory]
    [InlineData(null, 0.5)]
    [InlineData(0.0, 0.15)]
    [InlineData(100.0, 0.325)]
    [InlineData(50000.0, 0.5)]
    public void TheRoomDecidesHowDarkButNeverAboveHalf(double? lux, double expected) => Assert.Equal(expected, Dimming.Brightness(lux), 3);

    [Theory]
    [InlineData(0, 1, 1, 255, 0, 0)]
    [InlineData(120, 1, 1, 0, 255, 0)]
    [InlineData(240, 1, 0.5, 0, 0, 128)]
    [InlineData(300, 0, 1, 255, 255, 255)]
    public void TheWheelGivesTheRightColour(double h, double s, double v, byte r, byte g, byte b) => Assert.Equal(new Rgb(r, g, b), Rgb.FromHsv(h, s, v));
}