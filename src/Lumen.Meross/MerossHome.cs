using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>What a home reports back to the service.</summary>
internal interface IHomeOwner
{
    void OnStatus(MerossHome home, ConnectionStatus status);
    void OnBulb(MerossHome home, BulbStatus status);
    void OnExpired(MerossSession session);
}

/// <summary>Everything that belongs to one sign in: the bulbs and the connections to them.</summary>
internal sealed class MerossHome(
    MerossSession session, MerossHttpApi api, Func<IMqttLink> newLink, MerossOptions options, IHomeOwner owner) : IBrokerOwner
{
    private const string All = "Appliance.System.All";
    private const string Online = "Appliance.System.Online";
    private const string Light = "Appliance.Control.Light";
    private const string Toggle = "Appliance.Control.ToggleX";

    private readonly ConcurrentDictionary<string, BulbRecord> _bulbs = new();
    private readonly Dictionary<BrokerAddress, (MerossBroker Broker, Task Run)> _brokers = [];
    private readonly Lock _brokerGate = new();
    private readonly SemaphoreSlim _listing = new(1, 1);
    private readonly RetryTimer _retry = new(options);
    // Never disposed: a late task may still hold its token, and it has no timer to clean up.
    private readonly CancellationTokenSource _stop = new();
    private readonly string _appId = MerossSigning.Md5Hex("API" + Guid.NewGuid());
    private IReadOnlyList<Bulb>? _list;
    private long _listedAt;
    private Task _start = Task.CompletedTask;

    public void Start() => _start = Task.Run(StartAsync);

    public async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _start.ConfigureAwait(false);
        Task[] runs;
        lock (_brokerGate) runs = [.. _brokers.Values.Select(b => b.Run)];
        await Task.WhenAll(runs).ConfigureAwait(false);
    }

    /// <summary>The network may have changed, or the Surface may have woken up.</summary>
    public void Nudge()
    {
        _retry.Nudge();
        foreach (var broker in Brokers()) broker.Nudge();
    }

    // ---- The list of bulbs ----

    public async Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct)
    {
        try
        {
            return await LoadListAsync(ct).ConfigureAwait(false);
        }
        catch (MerossException e) when (e.Problem != MerossProblem.SignInExpired && Volatile.Read(ref _list) is not null)
        {
            Log.Warning("Meross", "Could not refresh the bulb list. Using the last one", e);
            return Volatile.Read(ref _list)!;
        }
    }

    private async Task StartAsync()
    {
        try
        {
            while (true)
            {
                try
                {
                    await LoadListAsync(_stop.Token).ConfigureAwait(false);
                    return;
                }
                catch (MerossException e)
                {
                    if (e.Problem == MerossProblem.SignInExpired) return;
                    Log.Warning("Meross", "Could not get the list of bulbs", e);
                }
                owner.OnStatus(this, ConnectionStatus.Offline);
                await _retry.WaitAsync(_stop.Token, wait => Log.Info("Meross", $"Asking for the list again in {(int)Math.Ceiling(wait.TotalSeconds)} s"))
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Fetches the list, unless that was done moments ago, and connects to any new server.</summary>
    private async Task<IReadOnlyList<Bulb>> LoadListAsync(CancellationToken ct)
    {
        await _listing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_list is { } recent && Stopwatch.GetElapsedTime(_listedAt) < options.ListFreshFor) return recent;

            var fallback = MerossAddress.Broker(session.MqttDomain)
                ?? new BrokerAddress(MerossAddress.DefaultBroker, MerossAddress.DefaultPort);
            var found = new List<Bulb>();
            foreach (var device in await api.ListDevicesAsync(session, ct).ConfigureAwait(false))
            {
                if (string.IsNullOrEmpty(device.Uuid)
                    || device.DeviceType?.StartsWith("msl", StringComparison.OrdinalIgnoreCase) != true) continue;
                var bulb = new Bulb(device.Uuid, device.DevName ?? "Bulb", device.DeviceType, device.FmwareVersion ?? "");
                var address = MerossAddress.Broker(device.Domain) ?? MerossAddress.Broker(device.ReservedDomain) ?? fallback;
                found.Add(bulb);
                AddOrUpdate(bulb, address, device.OnlineStatus == 1);
            }

            var ids = found.Select(b => b.Id).ToHashSet();
            foreach (var gone in _bulbs.Keys.Where(id => !ids.Contains(id))) _bulbs.TryRemove(gone, out _);

            Volatile.Write(ref _list, found);
            _listedAt = Stopwatch.GetTimestamp();
            ConnectTo(_bulbs.IsEmpty ? [fallback] : _bulbs.Values.Select(b => b.Address).Distinct());
            return found;
        }
        catch (MerossException e) when (e.Problem == MerossProblem.SignInExpired)
        {
            owner.OnExpired(session);
            throw;
        }
        finally
        {
            _listing.Release();
        }
    }

    private void AddOrUpdate(Bulb bulb, BrokerAddress address, bool online)
    {
        if (_bulbs.TryGetValue(bulb.Id, out var known) && known.Address == address)
        {
            known.Info = bulb;
            // "Online" in the list is not proof, so only the bulb itself can turn this back on.
            if (!online) Update(known, false);
            return;
        }
        if (!online) Log.Warning("Meross", $"Meross lists {Log.Bulb(bulb.Id)} as offline");
        _bulbs[bulb.Id] = new BulbRecord(bulb, address, online);
    }

    // ---- Connections ----

    private void ConnectTo(IEnumerable<BrokerAddress> addresses)
    {
        lock (_brokerGate)
        {
            if (_stop.IsCancellationRequested) return;
            foreach (var address in addresses)
            {
                if (_brokers.ContainsKey(address)) continue;
                var broker = new MerossBroker(address, session, _appId, newLink, options, this);
                _brokers[address] = (broker, Task.Run(() => RunAsync(broker)));
            }
        }
    }

    private async Task RunAsync(MerossBroker broker)
    {
        try { await broker.RunAsync(_stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("Meross", "The server connection stopped", e);
            throw;
        }
    }

    private MerossBroker[] Brokers()
    {
        lock (_brokerGate) return [.. _brokers.Values.Select(b => b.Broker)];
    }

    public void OnBrokerStatus()
    {
        var all = Brokers().Select(b => b.Status).ToArray();
        owner.OnStatus(this, all.Contains(ConnectionStatus.Connected) ? ConnectionStatus.Connected
            : all.Contains(ConnectionStatus.Connecting) ? ConnectionStatus.Connecting
            : ConnectionStatus.Offline);
    }

    public async Task OnConnectedAsync(MerossBroker broker, CancellationToken ct)
    {
        try
        {
            try { await LoadListAsync(ct).ConfigureAwait(false); }
            catch (MerossException e)
            {
                if (e.Problem == MerossProblem.SignInExpired) return;
                // The list can wait. The bulbs themselves can still be read.
                Log.Warning("Meross", "Could not refresh the bulb list", e);
            }
            await Task.WhenAll(_bulbs.Values.Where(b => b.Address == broker.Address).Select(b => RefreshAsync(b, ct)))
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    public async Task<bool> IsStillSignedInAsync(CancellationToken ct)
    {
        try
        {
            await api.ListDevicesAsync(session, ct).ConfigureAwait(false);
        }
        catch (MerossException e) when (e.Problem == MerossProblem.SignInExpired)
        {
            owner.OnExpired(session);
            return false;
        }
        catch (MerossException e) { Log.Warning("Meross", "Could not check the sign in", e); }
        return true;
    }

    // ---- Reading ----

    /// <summary>Reads a bulb once and stores the result. Never throws.</summary>
    private async Task RefreshAsync(BulbRecord bulb, CancellationToken ct)
    {
        var version = bulb.Version;
        try
        {
            var state = LightTranslator.ReadAll(await SendAsync(bulb, "GET", All, LightTranslator.Empty, ct).ConfigureAwait(false));
            if (bulb.IsIdentifying) return;
            // Something newer arrived while reading, so keep that instead.
            if (state is null || bulb.Version != version) Update(bulb, true);
            else Update(bulb, true, _ => state);
        }
        catch (MerossException e)
        {
            if (e.Problem == MerossProblem.NoAnswer) MarkAway(bulb, version);
            else Log.Warning("Meross", $"Could not read {Log.Bulb(bulb.Id)}", e);
        }
        catch (OperationCanceledException) { }
    }

    public void OnPush(string bulbId, string type, JsonElement payload)
    {
        if (!_bulbs.TryGetValue(bulbId, out var bulb)) return;
        switch (type)
        {
            // While identifying, light and switch updates are our own flashes.
            case Light when !bulb.IsIdentifying && LightTranslator.TryGet(payload, "light", out var json):
                if (LightTranslator.First(json, MerossJson.Default.LightWire) is not { } light) break;
                if (bulb.Status.State is { } known && LightTranslator.Merge(known, light) is not null)
                {
                    Update(bulb, true, state => state is null ? null : LightTranslator.Merge(state, light));
                }
                else
                {
                    _ = RefreshAsync(bulb, _stop.Token);
                }
                break;

            case Toggle when !bulb.IsIdentifying && LightTranslator.TryGet(payload, "togglex", out var json):
                if (LightTranslator.First(json, MerossJson.Default.ToggleWire)?.Onoff is not { } onoff) break;
                if (bulb.Status.State is not null) Update(bulb, true, state => WithPower(state, onoff == 1));
                else _ = RefreshAsync(bulb, _stop.Token);
                break;

            case Online when LightTranslator.TryGet(payload, "online", out var json):
                if (LightTranslator.First(json, MerossJson.Default.OnlineWire)?.Status is not { } status) break;
                if (status != 1) Update(bulb, false);
                else if (!bulb.Status.IsReachable || bulb.Status.State is null) _ = RefreshAsync(bulb, _stop.Token);
                break;
        }
    }

    // ---- Changing ----

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct)
    {
        var ids = bulbIds.Distinct().ToArray();
        var trusted = new List<Task<BulbResult>>();
        var sends = new Task<BulbResult>[ids.Length];
        for (var i = 0; i < ids.Length; i++)
        {
            var reachable = _bulbs.TryGetValue(ids[i], out var bulb) && bulb.Status.IsReachable;
            sends[i] = ApplyOneAsync(ids[i], bulb, change, ct);
            if (reachable) trusted.Add(sends[i]);
        }

        // Every send has started. Bulbs already known to be away are still tried, but nobody waits for them.
        if (trusted.Count == 0) await Task.WhenAll(sends).ConfigureAwait(false);
        else await WaitForGroupAsync(trusted, ct).ConfigureAwait(false);

        var results = new BulbResult[ids.Length];
        for (var i = 0; i < ids.Length; i++)
        {
            if (sends[i].IsCompleted)
            {
                results[i] = await sends[i].ConfigureAwait(false);
                continue;
            }
            // Marked away for now. If it does answer later, its own send marks it reachable again.
            if (_bulbs.TryGetValue(ids[i], out var late)) Update(late, false);
            results[i] = Failed(ids[i], MerossProblem.NoAnswer);
        }
        return results;
    }

    private async Task WaitForGroupAsync(List<Task<BulbResult>> sends, CancellationToken ct)
    {
        await foreach (var done in Task.WhenEach(sends).WithCancellation(ct).ConfigureAwait(false))
        {
            if ((await done.ConfigureAwait(false)).Succeeded) break;
        }
        await Task.WhenAny(Task.WhenAll(sends), Task.Delay(options.GroupGrace, ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    private async Task<BulbResult> ApplyOneAsync(string bulbId, BulbRecord? bulb, LightChange change, CancellationToken ct)
    {
        if (bulb is null) return Failed(bulbId, MerossProblem.UnknownBulb);
        var version = bulb.Version;
        try
        {
            if (change.Colour is null && change.Warmth is null && change.Brightness is null)
            {
                if (change.IsOn is { } on) await SetPowerAsync(bulb, on, ct).ConfigureAwait(false);
                return new BulbResult(bulbId, true);
            }

            // A change is partial but a command is the whole look, so the present look must be known first.
            var before = bulb.Status.State ?? await ReadAsync(bulb, ct).ConfigureAwait(false);
            await SendAsync(bulb, "SET", Light, LightTranslator.LightCommand(LightTranslator.Merge(before, change)), ct)
                .ConfigureAwait(false);
            Update(bulb, true, state => LightTranslator.Merge(state ?? before, change));
            version = bulb.Version;

            // Setting a colour can turn a bulb on by itself, so a bulb that should be off is always told so.
            var wantOn = change.IsOn ?? before.IsOn;
            if (!wantOn || !before.IsOn) await SetPowerAsync(bulb, wantOn, ct).ConfigureAwait(false);
            return new BulbResult(bulbId, true);
        }
        catch (MerossException e)
        {
            if (e.Problem == MerossProblem.NoAnswer) MarkAway(bulb, version);
            return Failed(bulbId, e.Problem);
        }
    }

    private async Task SetPowerAsync(BulbRecord bulb, bool on, CancellationToken ct)
    {
        await SendAsync(bulb, "SET", Toggle, LightTranslator.ToggleCommand(on), ct).ConfigureAwait(false);
        Update(bulb, true, state => WithPower(state, on));
        if (bulb.Status.State is null) _ = RefreshAsync(bulb, _stop.Token);
    }

    // ---- Identify ----

    public async Task IdentifyAsync(string bulbId, CancellationToken ct)
    {
        var bulb = Find(bulbId);
        if (!bulb.TryStartIdentify()) return;
        try
        {
            // Read from the bulb itself. If that fails, nothing has been changed.
            var before = await ReadAsync(bulb, ct).ConfigureAwait(false);
            Update(bulb, true, _ => before);
            try
            {
                await FlashAsync(bulb, before, ct).ConfigureAwait(false);
            }
            finally
            {
                // Not cancellable: a cancelled identify must still put the bulb back.
                await PutBackAsync(bulb).ConfigureAwait(false);
            }
        }
        finally
        {
            bulb.EndIdentify();
        }
    }

    private async Task FlashAsync(BulbRecord bulb, LightState before, CancellationToken ct)
    {
        var version = bulb.Version;
        var isOn = before.IsOn;
        foreach (var brightness in (int[])[100, 5, 100, 5])
        {
            // Someone changed this bulb meanwhile. Stop, and leave it how they want it.
            if (bulb.Version != version) return;
            await SendAsync(bulb, "SET", Light, LightTranslator.LightCommand(before with { Brightness = brightness }), ct)
                .ConfigureAwait(false);
            if (!isOn)
            {
                await SendAsync(bulb, "SET", Toggle, LightTranslator.ToggleCommand(true), ct).ConfigureAwait(false);
                isOn = true;
            }
            await Task.Delay(options.IdentifyPause, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Restores the stored look. Flashes are never stored, so that is the look from before,
    /// plus anything the user changed while it flashed.
    /// </summary>
    private async Task PutBackAsync(BulbRecord bulb)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var version = bulb.Version;
            if (bulb.Status.State is not { } target) return;
            try
            {
                await SendAsync(bulb, "SET", Light, LightTranslator.LightCommand(target), _stop.Token).ConfigureAwait(false);
                await SendAsync(bulb, "SET", Toggle, LightTranslator.ToggleCommand(target.IsOn), _stop.Token).ConfigureAwait(false);
                if (bulb.Version == version) return;
            }
            catch (MerossException) when (attempt < 2)
            {
                await Task.Delay(options.IdentifyPause, _stop.Token).ConfigureAwait(false);
            }
        }
    }

    // ---- Shared ----

    private async Task<LightState> ReadAsync(BulbRecord bulb, CancellationToken ct) =>
        LightTranslator.ReadAll(await SendAsync(bulb, "GET", All, LightTranslator.Empty, ct).ConfigureAwait(false))
        ?? throw new MerossException(MerossProblem.Refused);

    private Task<JsonElement> SendAsync(BulbRecord bulb, string method, string type, JsonElement payload, CancellationToken ct)
    {
        MerossBroker? broker;
        lock (_brokerGate) broker = _brokers.TryGetValue(bulb.Address, out var entry) ? entry.Broker : null;
        return broker is null
            ? Task.FromException<JsonElement>(new MerossException(MerossProblem.NoConnection))
            : broker.RequestAsync(bulb.Id, method, type, payload, ct);
    }

    private void Update(BulbRecord bulb, bool reachable, Func<LightState?, LightState?>? change = null)
    {
        var was = bulb.Status.IsReachable;
        if (!bulb.Update(reachable, change)) return;
        if (was && !reachable) Log.Warning("Meross", $"{Log.Bulb(bulb.Id)} stopped answering");
        else if (!was && reachable) Log.Info("Meross", $"{Log.Bulb(bulb.Id)} is answering again");
        owner.OnBulb(this, bulb.Status);
    }

    /// <summary>A command got no answer. Ignored if the bulb has been heard from since it was sent.</summary>
    private void MarkAway(BulbRecord bulb, int sentAtVersion)
    {
        if (bulb.Version == sentAtVersion) Update(bulb, false);
    }

    private BulbRecord Find(string bulbId) =>
        _bulbs.TryGetValue(bulbId, out var bulb) ? bulb : throw new MerossException(MerossProblem.UnknownBulb);

    private static LightState? WithPower(LightState? state, bool on) => state is null ? null : state with { IsOn = on };

    private static BulbResult Failed(string bulbId, MerossProblem problem) =>
        new(bulbId, false, MerossException.Describe(problem));

    /// <summary>The stored state, or a fresh read if this bulb has not been read yet.</summary>
    public async Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct)
    {
        var bulb = Find(bulbId);
        if (bulb.Status is { IsReachable: true, State: null }) await RefreshAsync(bulb, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return bulb.Status;
    }
}
