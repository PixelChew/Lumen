using Lumen.Core;
using Lumen.Services.Logging;

namespace Lumen.Services.Tests.Logging;

public sealed class LogFileTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 28, 23, 11, 30, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumen-log-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();

    private LogFile Make(long maxBytes = 2 * 1024 * 1024) => new(_folder, _clock, maxBytes, TimeSpan.FromMilliseconds(20));

    private static LogEntry At(int day, string message, LogLevel level = LogLevel.Info, string area = "Lights") =>
        new(new DateTime(2026, 12, day, 23, 11, 30, 123), level, area, message);

    private string PathOf(int day) => Path.Combine(_folder, LogFile.FileName(new DateOnly(2026, 12, day)));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void ALineIsTimeLevelAreaAndMessage()
    {
        using (var log = Make()) log.Write(At(28, "message", LogLevel.Warning));
        Assert.Equal("23:11:30.123  Warning  Lights  message\n", File.ReadAllText(PathOf(28)));
        Assert.Equal("lumen-2026-12-28.log", Path.GetFileName(PathOf(28)));
    }

    [Fact]
    public void AMessageStaysOnOneLine()
    {
        using (var log = Make()) log.Write(At(28, "one\r\ntwo    three"));
        Assert.Equal("23:11:30.123  Info  Lights  one two three\n", File.ReadAllText(PathOf(28)));
    }

    [Fact]
    public void EachDayHasItsOwnFile()
    {
        using (var log = Make())
        {
            log.Write(At(27, "yesterday"));
            log.Write(At(28, "today"));
        }
        Assert.Contains("yesterday", File.ReadAllText(PathOf(27)));
        Assert.DoesNotContain("yesterday", File.ReadAllText(PathOf(28)));
    }

    [Fact]
    public async Task ReadingGivesTheNewestFirstAcrossDaysWhileStillWriting()
    {
        using var log = Make();
        log.Write(At(27, "first"));
        log.Write(At(28, "second", LogLevel.Error));
        log.Write(At(28, "third"));
        var all = await log.ReadAsync(10);
        Assert.Equal(["third", "second", "first"], all.Select(e => e.Message));
        Assert.Equal(At(28, "second", LogLevel.Error), all[1]);
        Assert.Equal(["third", "second"], (await log.ReadAsync(2)).Select(e => e.Message));
        Assert.Equal(["second"], (await log.ReadAsync(10, problemsOnly: true)).Select(e => e.Message));
        log.Write(At(28, "fourth"));
        Assert.Equal("fourth", (await log.ReadAsync(1))[0].Message);
    }

    [Fact]
    public async Task AFullFileDropsItsOldestLines()
    {
        using var log = Make(maxBytes: 1000);
        for (var i = 0; i < 200; i++)
        {
            log.Write(At(28, $"entry {i}"));
            if (i % 7 == 0) log.Flush();
        }
        var read = await log.ReadAsync(500);
        Assert.InRange(new FileInfo(PathOf(28)).Length, 1, 1000);
        Assert.Equal("entry 199", read[0].Message);
        Assert.Equal(Enumerable.Range(0, read.Count).Select(i => $"entry {199 - i}"), read.Select(e => e.Message));
    }

    [Fact]
    public void OnlySevenDaysAreKept()
    {
        Directory.CreateDirectory(_folder);
        foreach (var day in (int[])[1, 21, 22, 27]) File.WriteAllText(PathOf(day), "");
        var other = Path.Combine(_folder, "notes.log");
        File.WriteAllText(other, "");
        using (var log = Make()) log.Write(At(28, "today"));
        Assert.Equal([false, false, true, true], new[] { 1, 21, 22, 27 }.Select(d => File.Exists(PathOf(d))));
        Assert.True(File.Exists(other));
    }

    [Theory]
    [InlineData("Signed in as someone.else+x@example.co.uk today", "someone")]
    [InlineData("token=abc123", "abc123")]
    [InlineData("\"password\": \"hunter two\"", "hunter")]
    [InlineData("key 0123456789abcdef0123456789abcdef bad", "0123456789abcdef")]
    [InlineData("id 6f9619ff-8b86-d011-b42d-00c04fc964ff", "d011")]
    [InlineData("got eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0 back", "eyJ")]
    [InlineData("blob QWxhZGRpbjpvcGVuIHNlc2FtZQ== end", "QWxhZGRp")]
    [InlineData("GET https://api.example.com/v1?latitude=-33.87&longitude=151.21 failed", "33.87")]
    [InlineData("at -33.87, 151.21 now", "151.21")]
    [InlineData("latitude: -33.87", "33.87")]
    [InlineData(@"Cannot open C:\Users\SomePerson\file", "SomePerson")]
    public void PrivateThingsAreTakenOut(string message, string secret)
    {
        using (var log = Make()) log.Write(At(28, message));
        Assert.DoesNotContain(secret, File.ReadAllText(PathOf(28)));
    }

    [Theory]
    [InlineData("Connected in 1.4 s")]
    [InlineData("Asked 3 bulbs: on, brightness 60%")]
    [InlineData("InvalidOperationException: The operation is not valid")]
    [InlineData("Lost speaker Living room speaker. Next try at 23:41")]
    public void OrdinaryWordsAreLeftAlone(string message)
    {
        using (var log = Make()) log.Write(At(28, message));
        Assert.Contains(message, File.ReadAllText(PathOf(28)));
    }

    [Fact]
    public async Task AFolderThatCannotBeWrittenNeverThrows()
    {
        // A file where the folder should be.
        File.WriteAllText(_folder, "");
        try
        {
            using var log = Make();
            log.Write(At(28, "lost", LogLevel.Error));
            log.Flush();
            Assert.Empty(await log.ReadAsync(10));
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Fact]
    public void WritingAfterClosingDoesNothing()
    {
        var log = Make();
        log.Dispose();
        log.Write(At(28, "late", LogLevel.Error));
        log.Dispose();
    }

    [Fact]
    public void TheLogCarriesTheKindAndMessageOfAnErrorAndNeverThrows()
    {
        // Nothing to write to is fine.
        Log.Error("App", "nobody listening");
        var got = new List<LogEntry>();
        try
        {
            Log.Sink = e => { lock (got) got.Add(e); };
            Log.Warning("Test", "It broke", new InvalidOperationException("outer", new IOException("inner")));
            Log.Sink = _ => throw new IOException();
            Log.Info("Test", "still fine");
        }
        finally
        {
            Log.Sink = null;
        }
        Assert.Contains(got, e => e.Message == "It broke (InvalidOperationException: outer > IOException: inner)");
        Assert.Equal("bulb cdef", Log.Bulb("0123456789abcdef"));
    }
}
