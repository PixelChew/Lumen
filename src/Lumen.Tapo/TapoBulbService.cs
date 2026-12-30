using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>Controls configured Tapo bulbs directly on the LAN. A polled read also observes changes
/// made by the Tapo app or voice assistants. No dependency on the TP-Link cloud at runtime.
/// A bulb is known by its identity. Its address comes from searching the network, and it is searched
/// for again whenever it stops answering.</summary>
internal sealed class TapoBulbService : IBulbService
{
    internal sealed class Device(Bulb bulb, string discoveryId, ITapoClient? directClient = null)
    {
        public Bulb Bulb { get; } = bulb;
        public string DiscoveryId { get; } = discoveryId;
        public bool IsDirect { get; } = directClient is not null;
        public TapoFound? At { get; set; }
        public ITapoClient? Client { get; set; } = directClient;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public BulbStatus? Last { get; set; }
    }

    // Bulbs looked for at the same moment share one search.
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, Device> _devices;
    private readonly Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> _search;
    private readonly Func<TapoFound, ITapoClient> _connect;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _searchGate = new(1, 1);
    private IReadOnlyList<TapoFound> _found = [];
    private DateTimeOffset _searched = DateTimeOffset.MinValue;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Task _poll;
    private ConnectionStatus _status;
    private bool _disposed;

    internal TapoBulbService(IEnumerable<Device> devices, Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> search,
        Func<TapoFound, ITapoClient> connect, TimeSpan? pollEvery = null, TimeProvider? time = null)
    {
        _search = search;
        _connect = connect;
        _time = time ?? TimeProvider.System;
        _devices = devices.ToDictionary(d => d.Bulb.Id, StringComparer.Ordinal);
        _status = _devices.Count == 0 ? ConnectionStatus.SignedOut : ConnectionStatus.Connecting;
        _poll = _devices.Count == 0 ? Task.CompletedTask : Task.Run(() => PollAsync(pollEvery ?? TimeSpan.FromSeconds(5)));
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
                await Task.WhenAll(_devices.Keys.Select(id => GetStatusAsync(id, _stop.Token))).ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    private void Publish(Device device, BulbStatus status)
    {
        bool bulbChanged, connectionChanged;
        ConnectionStatus next;
        lock (_gate)
        {
            if (_disposed) return;
            bulbChanged = device.Last != status;
            device.Last = status;
            next = _devices.Values.Any(d => d.Last?.IsReachable == true) ? ConnectionStatus.Connected
                : _devices.Values.Any(d => d.Last is null) ? ConnectionStatus.Connecting : ConnectionStatus.Offline;
            connectionChanged = next != _status;
            _status = next;
        }
        if (bulbChanged) Raise(BulbChanged, status);
        if (connectionChanged) Raise(StatusChanged, next);
    }

    private void Raise<T>(EventHandler<T>? handlers, T value)
    {
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<T>>())
        {
            try { handler(this, value); }
            catch (Exception) { Log.Warning("Tapo", "A lighting listener failed"); }
        }
    }

    // True when the search has the bulb somewhere it was not being spoken to.
    private async Task<bool> MoveAsync(Device device, CancellationToken ct)
    {
        TapoFound? found;
        await _searchGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_time.GetUtcNow() - _searched >= Quiet)
            {
                _found = await _search(ct).ConfigureAwait(false);
                _searched = _time.GetUtcNow();
            }
            found = _found.FirstOrDefault(f => f.Id == device.DiscoveryId && f.IsLight && f.SpeaksKlap);
        }
        finally { _searchGate.Release(); }
        if (found is null || found == device.At) return false;
        if (device.Client is { } old) await old.DisposeAsync().ConfigureAwait(false);
        (device.Client, device.At) = (_connect(found), found);
        return true;
    }

    private static async Task<TapoLight> ReadHereAsync(Device device, CancellationToken ct)
    {
        var read = TapoLight.Read(await device.Client!.CallAsync("get_device_info", null, ct).ConfigureAwait(false));
        // Never send a command to a different light after a DHCP lease changes.
        if (read.Bulb.Id != device.Bulb.Id) throw new InvalidOperationException("Tapo device identity changed");
        return read;
    }

    // Every write follows one of these, so it goes to the address where this bulb has just proved who it is.
    private async Task<TapoLight> ReadAsync(Device device, CancellationToken ct)
    {
        if (device.IsDirect)
            return await ReadHereAsync(device, ct).ConfigureAwait(false);
        if (device.Client is null)
        {
            if (!await MoveAsync(device, ct).ConfigureAwait(false)) throw new InvalidOperationException("Tapo light was not found");
        }
        else
        {
            try { return await ReadHereAsync(device, ct).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                if (!await MoveAsync(device, ct).ConfigureAwait(false)) throw;
            }
        }
        return await ReadHereAsync(device, ct).ConfigureAwait(false);
    }

    public async Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default)
    {
        if (!_devices.TryGetValue(bulbId, out var device)) return new BulbStatus(bulbId, false, null);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var light = await ReadAsync(device, linked.Token).ConfigureAwait(false);
            var status = new BulbStatus(bulbId, true, light.State);
            Publish(device, status);
            return status;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            var status = new BulbStatus(bulbId, false, null);
            Publish(device, status);
            return status;
        }
        finally { device.Gate.Release(); }
    }

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        if (change.Colour is not null && change.Warmth is not null)
            throw new ArgumentException("A bulb shows a colour or a white, not both.", nameof(change));
        return await Task.WhenAll(bulbIds.Distinct(StringComparer.Ordinal).Select(id => ApplyOneAsync(id, change, ct))).ConfigureAwait(false);
    }

    private async Task<BulbResult> ApplyOneAsync(string id, LightChange change, CancellationToken ct)
    {
        if (!_devices.TryGetValue(id, out var device)) return new BulbResult(id, false, "Tapo light is not configured");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var light = await ReadAsync(device, linked.Token).ConfigureAwait(false);
            if (!light.HasChanges(change))
            {
                Publish(device, new BulbStatus(id, true, light.State));
                return new BulbResult(id, true);
            }
            await device.Client!.CallAsync("set_device_info", writer => light.WriteChange(writer, change), linked.Token).ConfigureAwait(false);
            var reported = await ReadAsync(device, linked.Token).ConfigureAwait(false);
            Publish(device, new BulbStatus(id, true, reported.State));
            return new BulbResult(id, true);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            Publish(device, new BulbStatus(id, false, null));
            return new BulbResult(id, false, "Tapo light did not answer or rejected the change");
        }
        finally { device.Gate.Release(); }
    }

    public async Task IdentifyAsync(string bulbId, CancellationToken ct = default)
    {
        if (!_devices.TryGetValue(bulbId, out var device)) throw new InvalidOperationException("Tapo light is not configured");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        await device.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var before = await ReadAsync(device, linked.Token).ConfigureAwait(false);
            try
            {
                await device.Client!.CallAsync("set_device_info", w => w.WriteBoolean("device_on", !before.State.IsOn), linked.Token).ConfigureAwait(false);
                await Task.Delay(650, linked.Token).ConfigureAwait(false);
            }
            finally
            {
                // Restore even if setup was closed during the flash. Read identity again before writing.
                using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                await ReadAsync(device, restore.Token).ConfigureAwait(false);
                await device.Client!.CallAsync("set_device_info", w => w.WriteBoolean("device_on", before.State.IsOn), restore.Token).ConfigureAwait(false);
                var after = await ReadAsync(device, restore.Token).ConfigureAwait(false);
                Publish(device, new BulbStatus(bulbId, true, after.State));
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // The UI logs identify failures. Do not pass a URL or a vendor response through to it.
            throw new InvalidOperationException("Tapo light could not be identified");
        }
        finally { device.Gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        await _poll.ConfigureAwait(false);
        foreach (var device in _devices.Values)
        {
            await device.Gate.WaitAsync().ConfigureAwait(false);
            try { if (device.Client is { } client) await client.DisposeAsync().ConfigureAwait(false); }
            finally { device.Gate.Release(); }
        }
    }
}
