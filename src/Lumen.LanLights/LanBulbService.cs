using System.Net.Sockets;
using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>Shared polling, discovery and error isolation for the local providers. A light is known by its
/// identity only. Its address comes from the latest search, so a new one is picked up by itself.</summary>
internal sealed class LanBulbService : IBulbService
{
    private sealed class Device(Bulb bulb)
    {
        internal Bulb Bulb { get; } = bulb;
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal BulbStatus? Last { get; set; }
    }
    // Simultaneous operations share one search.
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);
    // Three polls, so that one lost answer does not take a light offline.
    private static readonly TimeSpan Trusted = TimeSpan.FromSeconds(45);

    private readonly ILanProtocol _protocol;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Device> _devices;
    private readonly Dictionary<string, (FoundLight Light, DateTimeOffset At)> _seen = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _searchGate = new(1, 1);
    private DateTimeOffset _searched = DateTimeOffset.MinValue;
    private readonly Lock _gate = new();
    private readonly Task _poll;
    private bool _disposed;
    private ConnectionStatus _status;

    internal LanBulbService(ILanProtocol protocol, IEnumerable<Bulb> bulbs, TimeSpan? interval = null, TimeProvider? time = null)
    {
        _protocol = protocol;
        _time = time ?? TimeProvider.System;
        _devices = bulbs.ToDictionary(b => b.Id, b => new Device(b), StringComparer.Ordinal);
        _status = _devices.Count == 0 ? ConnectionStatus.SignedOut : ConnectionStatus.Connecting;
        _poll = _devices.Count == 0 ? Task.CompletedTask : Task.Run(() => PollAsync(interval ?? TimeSpan.FromSeconds(15)));
    }

    public ConnectionStatus Status { get { lock (_gate) return _status; } }
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    public Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<Bulb>>([.. _devices.Values.Select(d => d.Bulb)]);
    }

    private async Task PollAsync(TimeSpan interval)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);
            do
            {
                try { await SearchAsync(_stop.Token).ConfigureAwait(false); }
                catch (Exception) when (!_stop.IsCancellationRequested) { Log.Warning("Lighting", "Could not search the network for lights"); }
                await Parallel.ForEachAsync(_devices.Keys, _stop.Token, async (id, token) => { await GetStatusAsync(id, token).ConfigureAwait(false); }).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    private async Task SearchAsync(CancellationToken ct)
    {
        await _searchGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_time.GetUtcNow() - _searched < Quiet) return;
            var found = await _protocol.DiscoverAsync(ct).ConfigureAwait(false);
            _searched = _time.GetUtcNow();
            lock (_gate)
            {
                // Forget what this search contradicts first, so an address that changed hands is never used.
                foreach (var light in found)
                    foreach (var id in _seen.Where(s => s.Key == light.Bulb.Id || s.Value.Light.Address.Equals(light.Address)).Select(s => s.Key).ToArray())
                        _seen.Remove(id);
                foreach (var light in LanWire.Unambiguous(found)) _seen[light.Bulb.Id] = (light, _searched);
            }
        }
        finally { _searchGate.Release(); }
    }

    private FoundLight? Recent(string id)
    {
        lock (_gate) return _seen.TryGetValue(id, out var seen) && _time.GetUtcNow() - seen.At < Trusted ? seen.Light : null;
    }

    private async Task<FoundLight> LocateAsync(string id, bool again, CancellationToken ct)
    {
        if (!again && Recent(id) is { } known) return known;
        await SearchAsync(ct).ConfigureAwait(false);
        return Recent(id) ?? throw new InvalidOperationException("Light was not found on the network");
    }

    // A failed connection means nothing was sent, so it is safe to look for the light again and retry.
    private async Task<T> AtLightAsync<T>(string id, Func<FoundLight, Task<T>> work, CancellationToken ct)
    {
        var light = await LocateAsync(id, again: false, ct).ConfigureAwait(false);
        try { return await work(light).ConfigureAwait(false); }
        catch (SocketException)
        {
            var moved = await LocateAsync(id, again: true, ct).ConfigureAwait(false);
            if (moved.Address.Equals(light.Address)) throw;
            return await work(moved).ConfigureAwait(false);
        }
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
            var state = await AtLightAsync(bulbId, light => _protocol.ReadAsync(light, timeout.Token), timeout.Token).ConfigureAwait(false);
            var status = new BulbStatus(bulbId, true, state); Publish(device,status); return status;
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
            var state = await AtLightAsync(id, light => _protocol.ApplyAsync(light, change, timeout.Token), timeout.Token).ConfigureAwait(false);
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
            var before = await AtLightAsync(bulbId, light => _protocol.ReadAsync(light, timeout.Token), timeout.Token).ConfigureAwait(false);
            try { await AtLightAsync(bulbId, light => _protocol.ApplyAsync(light, new LightChange { IsOn = !before.IsOn }, timeout.Token), timeout.Token).ConfigureAwait(false); await Task.Delay(650, timeout.Token).ConfigureAwait(false); }
            finally
            {
                using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var after = await AtLightAsync(bulbId, light => _protocol.ApplyAsync(light, new LightChange { IsOn = before.IsOn }, restore.Token), restore.Token).ConfigureAwait(false);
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
