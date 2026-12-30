using System.Collections.Concurrent;
using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

/// <summary>Other tests log too while these run, so entries are only ever looked for, never counted.</summary>
public sealed class LogTests : IDisposable
{
    private readonly ConcurrentQueue<LogEntry> _log = new();

    public LogTests() => Log.Sink = _log.Enqueue;

    public void Dispose() => Log.Sink = null;

    private bool Has(string area, string start) => _log.Any(e => e.Area == area && e.Message.StartsWith(start, StringComparison.Ordinal));

    [Fact]
    public async Task AFailedStartAndARetryAreLogged()
    {
        await using var t = new TestApp();
        t.Bulbs.Add("b00");
        t.Settings = new FakeSettings(new Settings { SpeakerId = "kitchen", Lights = [new Light("l00", "Light", ["b00"])] });
        await t.StartAsync();
        Assert.True(Has("App", "Starting"));
        Assert.True(Has("Lights", "Connected in"));
        Assert.True(Has("Music", "Failed to connect after"));
        Assert.True(Has("App", "Failed to connect to YouTube Music. Starting in lights only mode"));
        Assert.True(Has("App", "Switched off: Music. Next try at 21:42"));

        t.Music.Find("kitchen");
        t.Time.Now += AppViewModel.RetryEvery;
        t.App.Tick();
        await t.Ui.UntilAsync(() => Has("Music", "Connected in") && !t.App.Music.IsFailed);
        Assert.True(Has("App", "Trying again: Music"));
    }

    [Fact]
    public async Task ASlideIsOneLineAndARefusedSendSaysWhichBulb()
    {
        var t = new TestApp();
        t.Bulbs.Add("slide-9z9z");
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Light", ["slide-9z9z"])] });
        await t.StartAsync();
        t.Bulbs.Refuse = true;
        for (var level = 10; level <= 60; level += 10) t.App.Room.Level = level;
        await t.Ui.UntilAsync(() => Has("Lights", "Could not change bulb 9z9z"));
        await t.DisposeAsync();
        Assert.Single(_log, e => e.Message.StartsWith("Asked bulb 9z9z", StringComparison.Ordinal));
        Assert.Contains(_log, e => e.Message == "Asked bulb 9z9z: on, brightness 60%");
    }
}
