using System.Collections.Concurrent;
using Lumen.Core;

namespace Lumen.MyBrand;

/// <summary>
/// Everything Lumen asks of a brand, finished. It lists the lights, sends changes, and looks at every light
/// now and then so a change made in another app shows up. You should not need to edit it.
/// </summary>
public sealed class MyBrandBulbs : IBulbService, IBulbAccount
{
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(5);

    /// <summary>One light. The gate stops a look from landing in the middle of a change.</summary>
    private sealed class Known
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public BulbStatus? Last;
    }

    private readonly IMyBrandApi _api;
    private readonly TimeSpan _lookEvery;
    private readonly ConcurrentDictionary<string, Known> _lights = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _lookNow = new(0, 1);
    private readonly Lock _start = new();
    private Task? _looking;

    public MyBrandBulbs(IMyBrandApi api, TimeSpan? lookEvery = null)
    {
        _api = api;
        _lookEvery = lookEvery ?? TimeSpan.FromSeconds(10);
    }

    // ---- The connection ----

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Connecting;
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    /// <summary>Lumen calls this when it wakes up or the Wi-Fi changes.</summary>
    public void CheckConnection()
    {
        try { _lookNow.Release(); }
        catch (SemaphoreFullException) { /* A look is already on its way. */ }
        catch (ObjectDisposedException) { /* Lumen is closing. */ }
    }

    // ---- The lights ----

    public async Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default)
    {
        StartLooking();
        try
        {
            using var limit = Limit(ct);
            var bulbs = await _api.FindAsync(limit.Token).ConfigureAwait(false);
            foreach (var bulb in bulbs) _lights.TryAdd(bulb.Id, new Known());
            Say(ConnectionStatus.Connected);
            return bulbs;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            Say(ConnectionStatus.Offline);
            throw;
        }
    }

    public Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default) =>
        LookAsync(bulbId, ct);

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default) =>
        await Task.WhenAll(bulbIds.Select(id => ApplyOneAsync(id, change, ct))).ConfigureAwait(false);

    private async Task<BulbResult> ApplyOneAsync(string id, LightChange change, CancellationToken ct)
    {
        var light = _lights.GetOrAdd(id, _ => new Known());
        await light.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var limit = Limit(ct);
            await _api.ChangeAsync(id, change, limit.Token).ConfigureAwait(false);
            // Lumen shows the change at once. This tells it what the light really did.
            Tell(light, new BulbStatus(id, true, await _api.ReadAsync(id, limit.Token).ConfigureAwait(false)), always: true);
            return new BulbResult(id, true);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            return new BulbResult(id, false, e.GetType().Name);
        }
        finally { light.Gate.Release(); }
    }

    public Task IdentifyAsync(string bulbId, CancellationToken ct = default) => _api.BlinkAsync(bulbId, ct);

    // ---- Looking for changes made in another app ----

    private void StartLooking()
    {
        lock (_start) _looking ??= Task.Run(LookOftenAsync);
    }

    private async Task LookOftenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _lookNow.WaitAsync(_lookEvery, _stop.Token).ConfigureAwait(false);
                // Keeps trying by itself until the brand answers again.
                if (Status != ConnectionStatus.Connected) await GetBulbsAsync(_stop.Token).ConfigureAwait(false);
                await Task.WhenAll(_lights.Keys.Select(id => LookAsync(id, _stop.Token))).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
            catch (Exception) { /* Still offline. The next look tries again. */ }
        }
    }

    private async Task<BulbStatus> LookAsync(string id, CancellationToken ct)
    {
        var light = _lights.GetOrAdd(id, _ => new Known());
        await light.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            LightState? state = null;
            try
            {
                using var limit = Limit(ct);
                state = await _api.ReadAsync(id, limit.Token).ConfigureAwait(false);
            }
            // One light that does not answer is only that light. The rest carry on.
            catch (Exception) when (!ct.IsCancellationRequested) { }
            var status = new BulbStatus(id, state is not null, state);
            Tell(light, status, always: false);
            return status;
        }
        finally { light.Gate.Release(); }
    }

    // ---- Telling Lumen ----

    private void Tell(Known light, BulbStatus status, bool always)
    {
        if (status.State is null) status = status with { IsReachable = false };
        if (!always && light.Last == status) return;
        light.Last = status;
        BulbChanged?.Invoke(this, status);
    }

    private void Say(ConnectionStatus status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    private static CancellationTokenSource Limit(CancellationToken ct)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TooLong);
        return limit;
    }

    // ---- Signing in. This brand has no account, so there is always someone signed in. ----

    public bool IsSignedIn => true;
    public string? Email => null;
    public Task<SignInResult> SignInAsync(string email, string password, string? code = null, CancellationToken ct = default) =>
        Task.FromResult(SignInResult.Success);
    public Task<bool> RestoreAsync(CancellationToken ct = default) => Task.FromResult(true);
    public Task SignOutAsync(CancellationToken ct = default) => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_looking is { } looking) await looking.ConfigureAwait(false);
        _stop.Dispose();
        _lookNow.Dispose();
    }
}
