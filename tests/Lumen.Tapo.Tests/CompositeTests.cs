using Lumen.Core;

namespace Lumen.Tapo.Tests;

public sealed class CompositeTests
{
    [Fact]
    public async Task RoutesMixedGroupsAndPreservesLegacyMerossIds()
    {
        var meross = new FakeBulbs();
        var tapo = new FakeBulbs();
        await using var service = new CompositeBulbService(meross, ("tapo", tapo));
        Assert.Equal(new[] { "same", "tapo:same" }, (await service.GetBulbsAsync()).Select(b => b.Id));
        var changes = await service.ApplyAsync(["same", "tapo:same", "tapo:same", "unknown:same"], new LightChange { IsOn = true });
        Assert.Equal(new[] { "same", "tapo:same", "unknown:same" }, changes.Select(b => b.BulbId));
        Assert.True(changes[0].Succeeded);
        Assert.True(changes[1].Succeeded);
        Assert.False(changes[2].Succeeded);
        Assert.Equal("same", Assert.Single(meross.Commands));
        Assert.Equal("same", Assert.Single(tapo.Commands));
        Assert.Equal("tapo:same", (await service.GetStatusAsync("tapo:same")).BulbId);
        await service.IdentifyAsync("tapo:same");
        Assert.Equal("same", tapo.Identified);
        Assert.Null(meross.Identified);
    }

    [Fact]
    public async Task PartialSendFailureIsIsolatedAndOutageIsNotGlobal()
    {
        var meross = new FakeBulbs();
        var tapo = new FakeBulbs();
        await using var service = new CompositeBulbService(meross, ("tapo", tapo));
        await service.GetBulbsAsync();
        List<BulbStatus> reports = [];
        service.BulbChanged += (_, status) => reports.Add(status);
        tapo.Fail = true;
        tapo.SetStatus(ConnectionStatus.Offline);
        Assert.Equal(ConnectionStatus.Connected, service.Status);
        Assert.Contains(reports, b => b.BulbId == "tapo:same" && !b.IsReachable);
        var results = await service.ApplyAsync(["same", "tapo:same"], new LightChange { Brightness = 50 });
        Assert.True(results[0].Succeeded);
        Assert.False(results[1].Succeeded);
        // An incomplete inventory is an error, not an incomplete list that setup could save over a group.
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetBulbsAsync());
    }

    [Fact]
    public async Task SettingsCanReportEachProviderSeparately()
    {
        var meross = new FakeBulbs();
        var tapo = new FakeBulbs();
        await using var service = new CompositeBulbService(meross, ("tapo", tapo));
        tapo.SetStatus(ConnectionStatus.Offline);
        Assert.Equal(ConnectionStatus.Connected, service.Status);
        Assert.Equal(ConnectionStatus.Connected, service.ProviderStatus(""));
        Assert.Equal(ConnectionStatus.Offline, service.ProviderStatus("tapo"));
        Assert.Equal(ConnectionStatus.SignedOut, service.ProviderStatus("not-registered"));
        meross.SetStatus(ConnectionStatus.Offline);
        tapo.SetStatus(ConnectionStatus.Connected);
        Assert.Equal(ConnectionStatus.Connected, service.Status);
        Assert.Equal(ConnectionStatus.Offline, service.ProviderStatus(""));
        Assert.Equal(ConnectionStatus.Connected, service.ProviderStatus("tapo"));
    }

    [Fact]
    public async Task ForwardsOnlyQualifiedEventsAndUnsubscribesOnDispose()
    {
        var meross = new FakeBulbs();
        var tapo = new FakeBulbs();
        var service = new CompositeBulbService(meross, ("tapo", tapo));
        var reports = new List<string>();
        service.BulbChanged += (_, status) => reports.Add(status.BulbId);
        tapo.Report();
        meross.Report();
        await service.DisposeAsync();
        tapo.Report();
        Assert.Equal(new[] { "tapo:same", "same" }, reports);
    }

    [Fact]
    public async Task AnExpiredMerossSignInIsNotHiddenByAnotherBrand()
    {
        var meross = new FakeBulbs();
        await using var service = new CompositeBulbService(meross, ("tapo", new FakeBulbs()));
        var reports = new List<ConnectionStatus>();
        service.StatusChanged += (_, status) => reports.Add(status);
        meross.SetStatus(ConnectionStatus.SignedOut);
        Assert.Equal(ConnectionStatus.SignedOut, service.Status);
        Assert.Equal(new[] { ConnectionStatus.SignedOut }, reports);
    }

    [Fact]
    public async Task DisabledSecondaryDoesNotBreakLegacyInventory()
    {
        var meross = new FakeBulbs();
        var tapo = new FakeBulbs { Fail = true };
        tapo.SetStatus(ConnectionStatus.SignedOut);
        await using var service = new CompositeBulbService(meross, ("tapo", tapo));
        Assert.Equal("same", Assert.Single(await service.GetBulbsAsync()).Id);
    }

    private sealed class FakeBulbs : IBulbService
    {
        public List<string> Commands { get; } = [];
        public bool Fail { get; set; }
        public string? Identified { get; private set; }
        public ConnectionStatus Status { get; private set; } = ConnectionStatus.Connected;
        public event EventHandler<ConnectionStatus>? StatusChanged;
        public event EventHandler<BulbStatus>? BulbChanged;
        public void SetStatus(ConnectionStatus status) { Status = status; StatusChanged?.Invoke(this, status); }
        public void Report() => BulbChanged?.Invoke(this, new BulbStatus("same", true, null));
        public Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default) =>
            Fail ? Task.FromException<IReadOnlyList<Bulb>>(new HttpRequestException()) : Task.FromResult<IReadOnlyList<Bulb>>([new("same", "Light", "", "")]);
        public Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default) =>
            Task.FromResult(new BulbStatus(bulbId, true, null));
        public Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
        {
            if (Fail) throw new HttpRequestException();
            Commands.AddRange(bulbIds);
            return Task.FromResult<IReadOnlyList<BulbResult>>([.. bulbIds.Select(id => new BulbResult(id, true))]);
        }
        public Task IdentifyAsync(string bulbId, CancellationToken ct = default) { Identified = bulbId; return Task.CompletedTask; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
