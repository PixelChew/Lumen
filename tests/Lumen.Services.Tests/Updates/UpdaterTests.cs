using System.Net;
using Lumen.Core;
using Lumen.Services.Tests.Weather;
using Lumen.Services.Updates;

namespace Lumen.Services.Tests.Updates;

public sealed class UpdaterTests : IDisposable
{
    private static readonly string Old = new('a', 40);
    private static readonly string New = new('b', 40);
    private static readonly string Newer = new('c', 40);

    private readonly string _folder = Directory.CreateTempSubdirectory("lumen-updates").FullName;
    private readonly Clock _clock = new(new(2026, 12, 28, 14, 0, 0, TimeSpan.Zero));
    private readonly Source _source = new();
    private readonly Installer _installer = new();
    private int _closed;

    private Updater Make(string? installed = null) =>
        new(_source, _installer, _clock, installed ?? Old, _folder, () => _closed++);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_notes_are_new_until_read()
    {
        using var updater = new Updater(_source, _installer, _clock, Old, _folder, () => { }, "1.0.2");
        Assert.True(updater.HasNews);
        Assert.Equal([new NewsLine("Music", true), new NewsLine("A change", false)], await updater.NewsAsync());
        updater.NewsRead();
        Assert.False(updater.HasNews);
        using var next = new Updater(_source, _installer, _clock, New, _folder, () => { }, "1.0.3");
        Assert.True(next.HasNews);
    }

    [Fact]
    public async Task Waits_for_the_night()
    {
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Built);
        Assert.Contains("tonight", updater.Status);

        _clock.Now = new(2026, 12, 29, 1, 59, 0, TimeSpan.Zero);
        Assert.False(await updater.StepAsync());
        _clock.Now = new(2026, 12, 29, 2, 0, 0, TimeSpan.Zero);
        Assert.True(await updater.StepAsync());
        Assert.Equal([New], _installer.Built);
        Assert.Equal([New], _installer.Installed);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public async Task Five_is_too_late()
    {
        _clock.Now = new(2026, 12, 29, 5, 0, 0, TimeSpan.Zero);
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Built);
    }

    [Fact]
    public async Task Immediate_does_not_wait()
    {
        _source.Latest = new(New, true);
        using var updater = Make();
        Assert.True(await updater.StepAsync());
        Assert.Equal(1, _closed);
    }

    [Fact]
    public async Task A_build_that_ends_after_five_is_installed_the_next_night_without_building_again()
    {
        _clock.Now = new(2026, 12, 29, 4, 50, 0, TimeSpan.Zero);
        _installer.OnBuild = () => _clock.Now = _clock.Now.AddMinutes(20);
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Installed);

        _clock.Now = new(2026, 12, 30, 2, 0, 0, TimeSpan.Zero);
        Assert.True(await updater.StepAsync());
        Assert.Single(_installer.Built);
        Assert.Equal([New], _installer.Installed);
    }

    [Fact]
    public async Task A_build_that_fails_is_tried_again_without_a_wait_and_stops_after_three()
    {
        _source.Latest = new(New, true);
        _installer.OnBuild = () => throw new InvalidOperationException("no");
        for (var i = 0; i < 5; i++)
        {
            // Restarting Lumen must not reset the count.
            using var updater = Make();
            Assert.False(await updater.StepAsync());
        }
        Assert.Equal(3, _installer.Built.Count);
        Assert.Equal(0, _closed);

        _installer.OnBuild = null;
        _source.Latest = new(Newer, true);
        using var again = Make();
        Assert.True(await again.StepAsync());
    }

    [Fact]
    public async Task Check_now_tries_again_straight_away()
    {
        _source.Latest = new(New, true);
        _installer.OnBuild = () => throw new InvalidOperationException("no");
        using var updater = Make();
        for (var i = 0; i < 4; i++) await updater.StepAsync();
        Assert.Equal(3, _installer.Built.Count);

        _installer.OnBuild = null;
        updater.CheckNow();
        Assert.True(await updater.StepAsync());
        Assert.Equal(4, _installer.Built.Count);
    }

    [Fact]
    public async Task A_version_that_was_swapped_back_waits_for_check_now()
    {
        _source.Latest = new(New, true);
        _installer.SwappedBack = New;
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        _clock.Now = _clock.Now.AddDays(1);
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Built);
        Assert.Contains("Check now", updater.Status);

        updater.CheckNow();
        Assert.True(await updater.StepAsync());
    }

    [Fact]
    public void Build_errors_are_picked_out_once_and_shortened()
    {
        var errors = new BuildErrors();
        var line = @"C:\x\code\src\Lumen.App\Screens\A.cs(44,18): error CS0102: twice [C:\x\Lumen.App.csproj]";
        errors.Read("Lumen.Core -> a.dll");
        errors.Read(line);
        errors.Read(line);
        Assert.Equal([@"src\Lumen.App\Screens\A.cs(44,18): error CS0102: twice"], errors.Lines);
    }

    [Fact]
    public async Task Does_not_close_when_the_swap_does_not_start()
    {
        _source.Latest = new(New, true);
        _installer.OnInstall = () => throw new InvalidOperationException("no");
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Equal(0, _closed);
    }

    [Fact]
    public async Task Says_how_far_it_is_and_covers_the_screen_only_at_the_end()
    {
        _source.Latest = new(New, true);
        using var updater = Make();
        List<string> seen = [];
        updater.Changed += (_, _) => seen.Add($"{updater.Status}|{updater.Progress?.IsClosing}");
        Assert.True(await updater.StepAsync());
        Assert.Equal(["Building an update, 0%|False", "Building an update, 40%|False", "Installing an update|True"], seen);
    }

    [Fact]
    public async Task Progress_goes_away_when_a_build_fails()
    {
        _source.Latest = new(New, true);
        _installer.OnBuild = () => throw new InvalidOperationException("no");
        using var updater = Make();
        await updater.StepAsync();
        Assert.Null(updater.Progress);
    }

    [Fact]
    public void The_bar_only_moves_forward()
    {
        var progress = new BuildProgress(_clock);
        var last = 0;
        foreach (var line in new[] { "Determining projects to restore...", "Lumen.Core -> a.dll", "Lumen.App -> b.dll", "Generating native code", "Lumen.App -> out" })
        {
            progress.Read(line);
            for (var i = 0; i < 20; i++)
            {
                Assert.InRange(progress.Percent, last, 98);
                last = progress.Percent;
                _clock.Now = _clock.Now.AddSeconds(15);
            }
        }
        Assert.Equal("Making it fast on this device", progress.Step);
        Assert.True(last > 90);
    }

    [Fact]
    public async Task Nothing_published_means_nothing_to_install()
    {
        _source.Latest = null;
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Built);
        Assert.Contains("Up to date", updater.Status);
    }

    [Fact]
    public async Task No_internet_never_throws()
    {
        _source.Error = new HttpRequestException("offline");
        using var updater = Make();
        Assert.False(await updater.StepAsync());
        Assert.Equal("Could not check for updates", updater.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_installs_by_itself_while_automatic_updates_are_off(bool isImmediate)
    {
        _source.Latest = new(New, isImmediate);
        using (var before = Make())
        {
            Assert.True(before.IsAutomatic);
            before.IsAutomatic = false;
        }
        // The choice survives a restart.
        using var updater = Make();
        Assert.False(updater.IsAutomatic);
        foreach (var hour in new[] { 1, 2, 3, 4, 14 })
        {
            _clock.Now = new(2026, 12, 29, hour, 0, 0, TimeSpan.Zero);
            Assert.False(await updater.StepAsync());
        }
        Assert.Empty(_installer.Built);
        Assert.Empty(_installer.Installed);
        Assert.Equal("A new version is out. Check now installs it", updater.Status);
    }

    [Fact]
    public async Task A_version_already_fetched_is_not_installed_once_updates_are_off()
    {
        _clock.Now = new(2026, 12, 29, 4, 59, 0, TimeSpan.Zero);
        using var updater = Make();
        _installer.OnBuild = () => updater.IsAutomatic = false;
        Assert.False(await updater.StepAsync());
        _clock.Now = new(2026, 12, 30, 3, 0, 0, TimeSpan.Zero);
        Assert.False(await updater.StepAsync());
        Assert.Equal([New], _installer.Built);
        Assert.Empty(_installer.Installed);
    }

    [Fact]
    public async Task Check_now_installs_by_hand_while_automatic_updates_are_off()
    {
        using var updater = Make();
        updater.IsAutomatic = false;
        updater.CheckNow();
        Assert.True(await updater.StepAsync());
        Assert.Equal([New], _installer.Installed);
    }

    [Fact]
    public async Task A_check_now_that_fails_does_not_install_later()
    {
        using var updater = Make();
        updater.IsAutomatic = false;
        _source.Error = new HttpRequestException();
        updater.CheckNow();
        Assert.False(await updater.StepAsync());
        _source.Error = null;
        Assert.False(await updater.StepAsync());
        Assert.Empty(_installer.Built);
    }

    [Fact]
    public async Task Turning_updates_back_on_installs_tonight()
    {
        using var updater = Make();
        updater.IsAutomatic = false;
        updater.IsAutomatic = true;
        _clock.Now = new(2026, 12, 29, 3, 0, 0, TimeSpan.Zero);
        Assert.True(await updater.StepAsync());
        using var next = Make();
        Assert.True(next.IsAutomatic);
    }

    [Theory]
    [InlineData("Lumen 2", "- A change", false)]
    [InlineData("Lumen 2 [Immediate]", "- A change", true)]
    [InlineData("Lumen 2", "- A change [immediate]", true)]
    public async Task The_newest_release_is_read_without_a_key(string name, string notes, bool expected)
    {
        var web = new StubHttpMessageHandler((request, _) =>
        {
            Assert.Null(request.Headers.Authorization);
            if (request.Headers.IfNoneMatch.Count > 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            var response = StubHttpMessageHandler.JsonResponse(request.RequestUri!.AbsolutePath.EndsWith("/releases/latest", StringComparison.Ordinal)
                ? $$$"""{"tag_name":"v2","name":"{{{name}}}","body":"{{{notes}}}"}""" : $$$"""{"sha":"{{{New}}}"}""");
            response.Headers.ETag = new("\"1\"");
            return Task.FromResult(response);
        });
        var source = new GitHubSource(new HttpClient(web));
        Assert.Equal(new LatestVersion(New, expected), await source.CheckAsync(Old));
        // The second look is answered with "not modified".
        var asked = web.Requests.Count;
        Assert.Equal(new LatestVersion(New, expected), await source.CheckAsync(Old));
        Assert.Equal(asked + 1, web.Requests.Count);
    }

    [Fact]
    public async Task A_repo_with_no_release_has_no_version()
    {
        var web = new StubHttpMessageHandler((request, _) =>
        {
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var source = new GitHubSource(new HttpClient(web));
        Assert.Null(await source.CheckAsync(Old));
        Assert.Equal("", await source.NotesAsync("1.0"));
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.UtcTicks;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Source : IUpdateSource
    {
        public LatestVersion? Latest = new(New, false);
        public Exception? Error;
        public Task<bool> DownloadAppAsync(string commit, string folder, Action<int> progress, CancellationToken ct = default) => Task.FromResult(false);
        public Task<LatestVersion?> CheckAsync(string? installed, CancellationToken ct = default) =>
            Error is null ? Task.FromResult(Latest) : Task.FromException<LatestVersion?>(Error);
        public Task DownloadAsync(string commit, string folder, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> NotesAsync(string version, CancellationToken ct = default) =>
            Task.FromResult("### Music\n- A change\n");
    }

    private sealed class Installer : IUpdateInstaller
    {
        public readonly List<string> Built = [];
        public readonly List<string> Installed = [];
        public Action? OnBuild, OnInstall;
        public string? SwappedBack;
        private string? _ready;
        public bool IsBuilt(string commit) => _ready == commit;
        public Task BuildAsync(string commit, Action<string, int> report, CancellationToken ct)
        {
            report("Making it", 40);
            Built.Add(commit);
            OnBuild?.Invoke();
            _ready = commit;
            return Task.CompletedTask;
        }
        public Task InstallAsync(string commit, CancellationToken ct)
        {
            OnInstall?.Invoke();
            Installed.Add(commit);
            return Task.CompletedTask;
        }
        public string? TakeSwappedBack() => Interlocked.Exchange(ref SwappedBack, null);
        public IReadOnlyList<string> TakeSwapNotes() => [];
    }
}
