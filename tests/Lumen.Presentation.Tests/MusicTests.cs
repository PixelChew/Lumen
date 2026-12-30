using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class MusicTests
{
    private static NowPlaying Song(bool isPlaying = true, int position = 10, int volume = 20, Uri? cover = null) =>
        new("Song", "Artist", null, cover, TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(position), isPlaying, volume);

    private static async Task<TestApp> WithSpeakerAsync(string? speakerId = "kitchen", bool isFound = true)
    {
        var t = new TestApp();
        if (speakerId is not null && isFound) t.Music.Find(speakerId);
        t.Bulbs.Add("b00");
        t.Settings = new FakeSettings(new Settings { SpeakerId = speakerId, Lights = [new Light("l00", "Light", ["b00"])] });
        await t.StartAsync();
        return t;
    }

    [Fact]
    public async Task TheArtistAndAlbumShareALine()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song() with { Album = "Album" });
        t.Ui.Run();
        Assert.Equal("Artist • Album", t.App.Music.Byline);
        t.Music.Play(Song());
        t.Ui.Run();
        Assert.Equal("Artist", t.App.Music.Byline);
    }

    [Fact]
    public async Task NothingLooksForSpeakersUntilAListIsOpened()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        for (var i = 0; i < t.App.ScreenCount; i++) t.App.ScreenIndex = i;
        t.App.Tick();
        t.App.Music.Tick();
        t.App.Music.PlayOrPause();
        t.App.Music.Next();
        t.App.Music.Volume = 40;
        Assert.Equal(0, t.MusicStarts);
        t.App.Music.LookForSpeakers();
        t.App.Music.LookForSpeakers();
        Assert.Equal(1, t.MusicStarts);
    }

    [Fact]
    public async Task OpeningSettingsOpensTheSpeakerList()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.OpenSettings();
        Assert.Equal(1, t.MusicStarts);
    }

    [Fact]
    public async Task ASavedSpeakerIsJoinedOnceAndAgainAfterItComesBack()
    {
        await using var t = await WithSpeakerAsync();
        Assert.Equal(1, t.MusicStarts);
        t.Music.Find("lounge", "kitchen");
        t.Ui.Run();
        Assert.Equal(["join kitchen"], t.Music.Asked);
        Assert.Equal("Speaker kitchen", t.App.Music.SpeakerName);
        t.Music.Find("lounge");
        t.Ui.Run();
        t.Music.Find("lounge", "kitchen");
        t.Ui.Run();
        Assert.Equal(["join kitchen", "join kitchen"], t.Music.Asked);
    }

    [Fact]
    public async Task AnUnchosenSpeakerIsNeverJoined()
    {
        await using var t = await WithSpeakerAsync(speakerId: null);
        t.App.Music.LookForSpeakers();
        t.Music.Find("kitchen");
        t.Ui.Run();
        Assert.Empty(t.Music.Asked);
        Assert.False(Assert.Single(t.App.Music.Speakers).IsChosen);
        Assert.Equal("Choose a speaker", t.App.Music.SpeakerName);
    }

    [Fact]
    public async Task ChoosingASpeakerSavesItAndJoinsIt()
    {
        await using var t = await WithSpeakerAsync(speakerId: null);
        t.App.Music.LookForSpeakers();
        t.Music.Find("kitchen", "lounge");
        t.Ui.Run();
        t.App.Music.Choose("lounge");
        t.App.Music.Choose("lounge");
        t.Ui.Run();
        Assert.Equal("lounge", t.Settings.Saved.SpeakerId);
        Assert.Equal(["join lounge"], t.Music.Asked);
        Assert.Equal(["lounge"], t.App.Music.Speakers.Where(s => s.IsChosen).Select(s => s.Id));
    }

    [Fact]
    public async Task PausedMusicLeavesHomeAfterFiveMinutesAndPlayingBringsItBack()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song(isPlaying: false));
        t.Ui.Run();
        Assert.True(t.App.Music.IsOnHome);
        Assert.True(t.App.Home.IsMusicShown);
        t.Time.Now += MusicViewModel.PausedOnHome - TimeSpan.FromSeconds(1);
        t.App.Music.Tick();
        Assert.True(t.App.Music.IsOnHome);
        t.Time.Now += TimeSpan.FromSeconds(1);
        t.App.Music.Tick();
        Assert.False(t.App.Music.IsOnHome);
        Assert.False(t.App.Home.IsMusicShown);
        Assert.True(t.App.Music.HasMusic);
        Assert.Equal("Song", t.App.Music.Title);
        t.Music.Play(Song());
        t.Ui.Run();
        Assert.True(t.App.Home.IsMusicShown);
    }

    [Fact]
    public async Task TheAppsClockAlsoGivesHomeBackAfterFiveMinutes()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song(isPlaying: false));
        t.Ui.Run();
        t.Time.Now += MusicViewModel.PausedOnHome;
        t.App.Tick();
        Assert.False(t.App.Home.IsMusicShown);
    }

    [Fact]
    public async Task NoMusicTakesItOffBothScreens()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song());
        t.Music.Play(null);
        t.Ui.Run();
        Assert.Equal((false, false, false), (t.App.Music.HasMusic, t.App.Music.IsOnHome, t.App.Home.IsMusicShown));
    }

    [Fact]
    public async Task MusicIsShownAsTheSpeakerReportsIt()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song(position: 65, volume: 35, cover: new Uri("http://example.com/cover.jpg")));
        await t.Ui.UntilAsync(() => t.App.Music.Colours.Main == new Lights.Rgb(10, 20, 30));
        var m = t.App.Music;
        Assert.Equal(("1:05", "3:20", 65d, 200d, 35d), (m.PositionText, m.LengthText, m.Position, m.Length, m.Volume));
    }

    [Fact]
    public async Task AFastVolumeSlideSendsOnlyTheLastValue()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song());
        t.Ui.Run();
        t.App.Music.Volume = 30;
        t.App.Music.Volume = 45;
        t.App.Music.Volume = 60;
        t.Music.Play(Song(volume: 20));
        t.Ui.Run();
        Assert.Equal(60, t.App.Music.Volume);
        await t.Ui.UntilAsync(() => t.Music.Asked.Count > 1);
        await Task.Delay(100);
        Assert.Equal(["join kitchen", "volume 60"], t.Music.Asked);
    }

    [Fact]
    public async Task AFastPositionSlideSendsOnlyTheLastValue()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Play(Song());
        t.Ui.Run();
        t.App.Music.Position = 40;
        t.App.Music.Position = 80;
        t.App.Music.Position = 120;
        t.Music.Play(Song(position: 11));
        t.Ui.Run();
        Assert.Equal((120d, "2:00"), (t.App.Music.Position, t.App.Music.PositionText));
        await t.Ui.UntilAsync(() => t.Music.Asked.Count > 1);
        await Task.Delay(100);
        Assert.Equal(["join kitchen", "seek 120"], t.Music.Asked);
    }

    [Fact]
    public async Task OnlyAButtonPlaysOrPauses()
    {
        await using var t = await WithSpeakerAsync();
        t.Music.Find("kitchen");
        t.Music.Play(Song(isPlaying: false));
        t.Time.Now += TimeSpan.FromMinutes(10);
        t.App.Music.Tick();
        t.App.Wake();
        t.Ui.Run();
        Assert.Equal(["join kitchen"], t.Music.Asked);
        t.App.Music.PlayOrPause();
        t.Music.Play(Song());
        t.Ui.Run();
        t.App.Music.PlayOrPause();
        t.App.Music.Next();
        t.App.Music.Previous();
        Assert.Equal(["join kitchen", "play", "pause", "next", "previous"], t.Music.Asked);
    }
}
