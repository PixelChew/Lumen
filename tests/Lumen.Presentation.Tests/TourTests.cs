using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class TourTests
{
    [Fact]
    public async Task EightStepsAndAFinishEachOnTheRightScreen()
    {
        await using var t = await TestApp.WithLightsAsync(8);
        t.App.OpenSettings();
        t.App.StartTour();
        Assert.False(t.App.IsSettingsOpen);
        var seen = new List<(int, string, bool)>();
        while (t.App.Tour is { } step)
        {
            seen.Add((step.Number, t.App.Screen.Title, step.HasBack));
            t.App.NextTourStep();
        }
        Assert.Equal(
            [(1, "Home", false), (2, "Home", true), (3, "Home", true), (4, "Home", true), (5, "Weather", true),
             (6, "Media", true), (7, "System", true), (8, "Home", true), (9, "Home", false)], seen);
        Assert.Equal("8 of 8", TourStep.All[7].Detail);
        Assert.True(TourStep.All[8].IsLast);
    }

    [Fact]
    public async Task BackGoesOneStepAndNotBeforeTheFirst()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.StartTour();
        t.App.PreviousTourStep();
        Assert.Equal(1, t.App.Tour!.Number);
        for (var i = 0; i < 5; i++) t.App.NextTourStep();
        t.App.PreviousTourStep();
        Assert.Equal((5, "Weather"), (t.App.Tour!.Number, t.App.Screen.Title));
    }

    [Fact]
    public async Task SkippingReturnsHome()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.StartTour();
        for (var i = 0; i < 6; i++) t.App.NextTourStep();
        t.App.EndTour();
        Assert.Null(t.App.Tour);
        Assert.Equal("Home", t.App.Screen.Title);
    }
}
