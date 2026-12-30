using Lumen.Core;
using Lumen.Presentation.Look;

namespace Lumen.Presentation.Tests;

public sealed class CloudTests
{
    [Theory]
    [InlineData(Sky.PartlyCloudy, true)]
    [InlineData(Sky.Cloudy, true)]
    [InlineData(Sky.Rain, true)]
    [InlineData(Sky.Storm, true)]
    [InlineData(Sky.Clear, false)]
    [InlineData(Sky.Fog, false)]
    [InlineData(Sky.Snow, false)]
    public void Only_cloudy_skies_have_clouds(Sky sky, bool hasClouds) =>
        Assert.Equal(hasClouds, Clouds.Place(sky, 919, 230).Count > 0);

    /// <summary>The words on a wide card start 48 above its middle.</summary>
    [Theory]
    [InlineData(919, 230)]
    [InlineData(919, 172)]
    [InlineData(919, 149)]
    [InlineData(918, 147)]
    public void A_few_clouds_stay_above_the_words_on_a_wide_card(double width, double height) =>
        Assert.All(Clouds.Place(Sky.PartlyCloudy, width, height), c => Assert.True(c.Top + c.Height <= height / 2 - 47));

    [Theory]
    [InlineData(451, 172)]
    [InlineData(451, 149)]
    [InlineData(450, 147)]
    public void A_few_clouds_stay_right_of_the_words_on_a_narrow_card(double width, double height) =>
        Assert.All(Clouds.Place(Sky.PartlyCloudy, width, height), c => Assert.True(c.Left >= width * 0.66 && c.Top + c.Height <= height * 0.45));
}
