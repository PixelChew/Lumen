using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>Shared polling, identity checks and error isolation for the local discovery-based providers.</summary>
internal sealed class LanBulbService : IBulbService
{
    private sealed class Device(FoundLight light)
    {
        internal FoundLight Light { get; } = light;
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal BulbStatus? Last { get; set; }
    }
    private readonly ILanProtocol _protocol;
    private readonly Dictionary<string, Device> _devices;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _discoveryGate = new(1, 1);
    private IReadOnlyList<FoundLight> _found = [];
    private DateTimeOffset _lastDiscovery = DateTimeOffset.MinValue;
    private readonly Lock _gate = new();
    private readonly Task _poll;
    private bool _disposed;
    private ConnectionStatus _status;

    internal LanBulbService(ILanProtocol protocol, IEnumerable<FoundLight> devices, TimeSpan? interval = null)
    {
        _protocol = protocol;
        _devices = devices.ToDictionary(d => d.Bulb.Id, d => new Device(d), StringComparer.Ordinal);
        _status = _devices.Count == 0 ? ConnectionStatus.SignedOut : ConnectionStatus.Connecting;
        _poll = _devices.Count == 0 ? Task.CompletedTask : Task.Run(() => PollAsync(interval ?? TimeSpan.FromSeconds(15)));
    }

    public ConnectionStatus Status { get { lock (_gate) return _status; } }
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    public Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<Bulb>>([.. _devices.Values.Select(d => d.Light.Bulb)]);
    }

    private async Task PollAsync(TimeSpan interval)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);
            do { await Parallel.ForEachAsync(_devices.Keys, _stop.Token, async (id, token) => { await GetStatusAsync(id, token).ConfigureAwait(false); }).ConfigureAwait(false); }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    // One short discovery window is shared by simultaneous group/status operations; never write to an unverified address.
    private async Task VerifyIdentityAsync(FoundLight expected, CancellationToken ct)
    {
        await _discoveryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (DateTimeOffset.UtcNow - _lastDiscovery > TimeSpan.FromSeconds(5))
            {
                _found = await _protocol.DiscoverAsync(ct).ConfigureAwait(false);
                _lastDiscovery = DateTimeOffset.UtcNow;
            }
            if (_found.Count(d => d.Address.Equals(expected.Address)) != 1 || _found.Count(d => d.Bulb.Id == expected.Bulb.Id) != 1 || !_found.Any(d => d.Address.Equals(expected.Address) && d.Bulb.Id == expected.Bulb.Id))
                throw new InvalidOperationException("Device identity not confirmed; check its address");
        }
        finally { _discoveryGate.Release(); }
    }

    private void Publish(Device device, BulbStatus state)
    {
        bool bulbChanged, statusChanged; ConnectionStatus next;
        lock (_gate)
        {
            if (_disposed) return;
            bulbChanged = device.Last != state; device.Last = state;
            next = _devices.Values.Any(d => d.Last?.IsReachable == true) ? ConnectionStatus.Connected
                : _devices.Values.Any(d => d.Last is null) ? ConnectionStatus.Connecting : ConnectionStatus.Offline;
            statusChanged = _status != next; _status = next;
        }
        if (bulbChanged) Raise(BulbChanged, state);
        if (statusChanged) Raise(StatusChanged, next);
    }
    private void Raise<T>(EventHandler<T>? handlers, T value)
    {
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList().Cast<EventHandler<T>>())
            try { h(this, value); } catch (Exception) { Log.Warning("Lighting", "A local lighting listener failed"); }
    }

    public async Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default)
    {
        if (!_devices.TryGetValue(bulbId, out var device)) return new BulbStatus(bulbId, false, null);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token); timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await VerifyIdentityAsync(device.Light, timeout.Token).ConfigureAwait(false);
            var status = new BulbStatus(bulbId, true, await _protocol.ReadAsync(device.Light, timeout.Token).ConfigureAwait(false)); Publish(device,status); return status;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception) { var status = new BulbStatus(bulbId, false, null); Publish(device,status); return status; }
        finally { device.Gate.Release(); }
    }

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        if (change.Colour is not null && change.Warmth is not null) throw new ArgumentException("A bulb shows a colour or a white, not both.", nameof(change));
        return await Task.WhenAll(bulbIds.Distinct(StringComparer.Ordinal).Select(id => ApplyOneAsync(id, change, ct))).ConfigureAwait(false);
    }

    private async Task<BulbResult> ApplyOneAsync(string id, LightChange change, CancellationToken ct)
    {
        if (!_devices.TryGetValue(id, out var device)) return new BulbResult(id, false, "Light is not configured");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token); timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await VerifyIdentityAsync(device.Light, timeout.Token).ConfigureAwait(false);
            var state = await _protocol.ApplyAsync(device.Light, change, timeout.Token).ConfigureAwait(false);
            Publish(device, new BulbStatus(id, true, state)); return new BulbResult(id, true);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception) { return new BulbResult(id, false, "Light could not apply the change. Check its connection and supported mode."); }
        finally { device.Gate.Release(); }
    }

    public async Task IdentifyAsync(string bulbId, CancellationToken ct = default)
    {
        if (!_devices.TryGetValue(bulbId, out var device)) throw new InvalidOperationException("Light is not configured");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token); timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await VerifyIdentityAsync(device.Light, timeout.Token).ConfigureAwait(false);
            var before = await _protocol.ReadAsync(device.Light, timeout.Token).ConfigureAwait(false);
            try { await _protocol.ApplyAsync(device.Light, new LightChange { IsOn = !before.IsOn }, timeout.Token).ConfigureAwait(false); await Task.Delay(650, timeout.Token).ConfigureAwait(false); }
            finally
            {
                using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await VerifyIdentityAsync(device.Light, restore.Token).ConfigureAwait(false);
                var after = await _protocol.ApplyAsync(device.Light, new LightChange { IsOn = before.IsOn }, restore.Token).ConfigureAwait(false);
                Publish(device,new BulbStatus(bulbId,true,after));
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception) { throw new InvalidOperationException("Local light could not be identified"); }
        finally { device.Gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        await _stop.CancelAsync().ConfigureAwait(false);
        await _poll.ConfigureAwait(false);
        foreach (var device in _devices.Values) { await device.Gate.WaitAsync().ConfigureAwait(false); device.Gate.Release(); }
    }
}
