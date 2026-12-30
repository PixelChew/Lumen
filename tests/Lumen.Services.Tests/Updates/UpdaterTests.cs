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
    private readonly Secrets _secrets = new() { Values = { [Updater.SecretName] = "key" } };
    private int _closed;

    private Updater Make(string? installed = null) =>
        new(_source, _installer, _secrets, _clock, installed ?? Old, _folder, () => _closed++);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_notes_are_new_until_read()
    {
        using var updater = new Updater(_source, _installer, _secrets, _clock, Old, _folder, () => { }, "1.0.2");
        Assert.True(updater.HasNews);
        Assert.Equal([new NewsLine("Music", true), new NewsLine("A change", false)], await updater.NewsAsync());
        updater.NewsRead();
        Assert.False(updater.HasNews);
        using var next = new Updater(_source, _installer, _secrets, _clock, New, _folder, () => { }, "1.0.3");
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
    public async Task Updates_need_no_key()
    {
        _secrets.Values.Clear();
        _source.Latest = new(New, true);
        using var updater = Make();
        Assert.True(await updater.StepAsync());
        Assert.Equal([New], _installer.Installed);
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

    [Fact]
    public async Task Only_a_key_that_works_is_kept()
    {
        _secrets.Values.Clear();
        using var updater = Make();
        _source.Error = new KeyRefusedException();
        Assert.Equal("GitHub did not accept the key", await updater.UseKeyAsync("bad"));
        Assert.False(updater.HasKey);
        Assert.NotNull(await updater.UseKeyAsync("has\nlines"));
        _source.Error = null;
        Assert.Null(await updater.UseKeyAsync(" github_pat_1 "));
        Assert.Equal("github_pat_1", _secrets.Values[Updater.SecretName]);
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
        var web = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var source = new GitHubSource(new HttpClient(web));
        Assert.Null(await source.CheckAsync(Old));
        Assert.Equal("", await source.NotesAsync("1.0"));
        await Assert.ThrowsAsync<KeyRefusedException>(() => source.CheckKeyAsync("key"));
    }

    [Fact]
    public async Task A_suggestion_becomes_an_issue()
    {
        using var updater = Make();
        Assert.Null(await updater.SuggestAsync("  A sleep button  ", "By the door\r\nPlease"));
        Assert.Equal(("A sleep button", "By the door\nPlease\n\nSuggested from Lumen"), _source.Issue);

        Assert.Null(await updater.SuggestAsync("Only a heading", " "));
        Assert.Equal(("Only a heading", "Suggested from Lumen"), _source.Issue);
    }

    [Fact]
    public async Task A_suggestion_says_what_went_wrong()
    {
        using var updater = Make();
        _source.Error = new IssuesRefusedException();
        Assert.Contains("Issues", await updater.SuggestAsync("An idea", ""));
        _secrets.Values.Clear();
        Assert.Contains("key", await updater.SuggestAsync("An idea", ""));
        Assert.Null(_source.Issue);
    }

    [Fact]
    public async Task An_issue_is_posted_to_the_repo()
    {
        var sent = "";
        var web = new StubHttpMessageHandler(async (request, _) =>
        {
            sent = $"{request.Method} {request.RequestUri} {await request.Content!.ReadAsStringAsync()}";
            return new HttpResponseMessage(HttpStatusCode.Created);
        });
        await new GitHubSource(new HttpClient(web)).AddIssueAsync("Title", "Body", "key");
        Assert.Equal("""POST https://api.github.com/repos/PixelChew/Lumen/issues {"title":"Title","body":"Body"}""", sent);

        var refused = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        await Assert.ThrowsAsync<IssuesRefusedException>(() => new GitHubSource(new HttpClient(refused)).AddIssueAsync("Title", "Body", "key"));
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
        public Task CheckKeyAsync(string key, CancellationToken ct = default) =>
            Error is null ? Task.CompletedTask : Task.FromException(Error);
        public (string Title, string Body)? Issue;
        public Task AddIssueAsync(string title, string body, string key, CancellationToken ct = default)
        {
            if (Error is not null) return Task.FromException(Error);
            Issue = (title, body);
            return Task.CompletedTask;
        }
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

    private sealed class Secrets : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Read(string name) => Values.GetValueOrDefault(name);
        public void Write(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }
}
