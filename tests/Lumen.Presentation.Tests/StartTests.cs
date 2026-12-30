using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class StartTests
{
    private static TestApp Make(bool hasSpeaker = true, bool isOffline = false)
    {
        var t = new TestApp();
        t.Bulbs.Add("b00");
        t.Bulbs.Offline = isOffline;
        t.Settings = new FakeSettings(new Settings { SpeakerId = hasSpeaker ? "kitchen" : null, Lights = [new Light("l00", "Light", ["b00"])] });
        return t;
    }

    private static async Task<List<string>> StartAsync(TestApp t)
    {
        var shown = new List<string>();
        t.Made = app => app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppViewModel.StartText)) shown.Add(t.App.StartText);
            if (e.PropertyName is nameof(AppViewModel.StartProblem)) shown.Add(t.App.StartProblem);
        };
        await t.StartAsync();
        return shown;
    }

    [Fact]
    public async Task ItOpensOnlyOnceTheSpeakerIsFound()
    {
        var t = Make();
        t.Times = new(TimeSpan.FromSeconds(8), TimeSpan.Zero);
        var start = t.StartAsync();
        await t.Ui.UntilAsync(() => t.App.StartText == "Connecting to YouTube Music");
        Assert.Equal(AppState.Starting, t.App.State);
        t.Music.Find("kitchen");
        await start;
        Assert.Equal((AppState.Ready, 100, "", false), (t.App.State, t.App.StartProgress, t.App.StartProblem, t.App.Music.IsFailed));
        await t.DisposeAsync();
    }

    [Fact]
    public async Task WithoutMusicItSaysSoAndTriesAgainAfterThirtyMinutes()
    {
        await using var t = Make();
        var shown = await StartAsync(t);
        Assert.Contains("Failed to connect to YouTube Music.", shown);
        Assert.Contains("Starting in lights only mode...", shown);
        Assert.True(t.App.Music.IsFailed);
        Assert.True(t.App.CanUseRoom);
        Assert.Equal(1, t.MusicStarts);

        t.Time.Now += AppViewModel.RetryEvery - TimeSpan.FromMinutes(1);
        t.App.Tick();
        Assert.Equal(1, t.MusicStarts);
        t.Music.Find("kitchen");
        t.Time.Now += TimeSpan.FromMinutes(1);
        t.App.Tick();
        await t.Ui.UntilAsync(() => !t.App.Music.IsFailed);
        Assert.Equal(["join kitchen"], t.Music.Asked);
    }

    [Fact]
    public async Task WithoutLightsTheyAreSwitchedOffUntilMerossIsBack()
    {
        await using var t = Make(isOffline: true);
        t.Music.Find("kitchen");
        var shown = await StartAsync(t);
        Assert.Contains("Failed to connect to Meross.", shown);
        Assert.Contains("Starting in music only mode...", shown);
        Assert.False(t.App.CanUseRoom);
        t.App.Tap(t.Tiles.First());
        Assert.Empty(t.Bulbs.Sent);
        Assert.True(t.Tiles.First().HasProblem);
        // Music comes first while there are no lights, then goes back.
        Assert.IsType<MusicScreenViewModel>(t.App.Screens[0]);
        Assert.Same(t.App.Screens[0], t.App.Screen);

        t.Bulbs.Offline = false;
        t.Time.Now += AppViewModel.RetryEvery;
        t.App.Tick();
        await t.Ui.UntilAsync(() => t.App.CanUseRoom);
        Assert.False(t.Tiles.First().HasProblem);
        Assert.Same(t.App.Home, t.App.Screens[0]);
        Assert.IsType<MusicScreenViewModel>(t.App.Screen);
        Assert.IsType<SystemScreenViewModel>(t.App.Screens[^1]);
    }

    [Fact]
    public async Task ASpeakerNobodyChoseIsNotAFailure()
    {
        await using var t = Make(hasSpeaker: false);
        Assert.DoesNotContain(await StartAsync(t), text => text.StartsWith("Failed", StringComparison.Ordinal));
        Assert.Equal(0, t.MusicStarts);
    }
}
