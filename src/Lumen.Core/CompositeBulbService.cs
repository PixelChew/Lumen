namespace Lumen.Core;

/// <summary>Routes one home across independent lighting providers. The primary provider retains its
/// original (unqualified) IDs so existing Meross settings, backups, groups and routines still work.</summary>
public sealed class CompositeBulbService : IBulbService
{
    private sealed class Provider(string prefix, IBulbService service)
    {
        public string Prefix { get; } = prefix;
        public IBulbService Service { get; } = service;
        public HashSet<string> Known { get; } = new(StringComparer.Ordinal);
        public EventHandler<ConnectionStatus>? StatusHandler;
        public EventHandler<BulbStatus>? BulbHandler;
        public string Qualify(string id) => Prefix.Length == 0 ? id : $"{Prefix}:{id}";
    }

    private readonly Provider[] _providers;
    private readonly Lock _gate = new();
    private ConnectionStatus _status;
    private bool _disposed;

    public CompositeBulbService(IBulbService primary, params (string Id, IBulbService Service)[] additional)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(additional);
        if (additional.Any(p => string.IsNullOrEmpty(p.Id) || !p.Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))
                || p.Service is null)
            || additional.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != additional.Length)
            throw new ArgumentException("Provider IDs must be unique lowercase ASCII letters or digits.", nameof(additional));

        _providers = [new Provider("", primary), .. additional.Select(p => new Provider(p.Id, p.Service))];
        _status = AggregateStatus();
        foreach (var provider in _providers)
        {
            provider.StatusHandler = (_, status) => OnStatus(provider, status);
            provider.BulbHandler = (_, bulb) => OnBulb(provider, bulb);
            provider.Service.StatusChanged += provider.StatusHandler;
            provider.Service.BulbChanged += provider.BulbHandler;
        }
        lock (_gate) _status = AggregateStatus();
    }

    public ConnectionStatus Status { get { lock (_gate) return _status; } }

    /// <summary>Individual connection health for the settings screen, even when another provider is online.</summary>
    public ConnectionStatus ProviderStatus(string prefix) =>
        _providers.FirstOrDefault(p => p.Prefix == prefix)?.Service.Status ?? ConnectionStatus.SignedOut;
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    private ConnectionStatus AggregateStatus()
    {
        // Only the primary has an account the app asks to sign in again, so another brand must not hide that.
        if (_providers[0].Service.Status == ConnectionStatus.SignedOut) return ConnectionStatus.SignedOut;
        var statuses = _providers.Select(p => p.Service.Status).ToArray();
        if (statuses.Contains(ConnectionStatus.Connected)) return ConnectionStatus.Connected;
        return statuses.Contains(ConnectionStatus.Connecting) ? ConnectionStatus.Connecting : ConnectionStatus.Offline;
    }

    private void OnStatus(Provider provider, ConnectionStatus status)
    {
        string[] unavailable;
        ConnectionStatus aggregate;
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            aggregate = AggregateStatus();
            changed = aggregate != _status;
            _status = aggregate;
            unavailable = status is ConnectionStatus.Offline or ConnectionStatus.SignedOut ? [.. provider.Known] : [];
        }
        foreach (var id in unavailable) BulbChanged?.Invoke(this, new BulbStatus(provider.Qualify(id), false, null));
        if (changed) StatusChanged?.Invoke(this, aggregate);
    }

    private void OnBulb(Provider provider, BulbStatus bulb)
    {
        lock (_gate)
        {
            if (_disposed) return;
            provider.Known.Add(bulb.BulbId);
        }
        BulbChanged?.Invoke(this, bulb with { BulbId = provider.Qualify(bulb.BulbId) });
    }

    private (Provider? Provider, string LocalId) Route(string id)
    {
        var colon = id.IndexOf(':');
        if (colon < 0) return (_providers[0], id);
        var prefix = id[..colon];
        return (_providers.FirstOrDefault(p => p.Prefix == prefix), id[(colon + 1)..]);
    }

    /// <summary>A failed inventory refresh is not an empty inventory. This protects settings and backups
    /// from dropping lights during a provider outage. Disabled secondary providers need no listing.</summary>
    public async Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default)
    {
        var active = _providers.Where(p => p.Prefix.Length == 0 || p.Service.Status != ConnectionStatus.SignedOut);
        var inventories = await Task.WhenAll(active.Select(async p =>
        {
            var bulbs = await p.Service.GetBulbsAsync(ct).ConfigureAwait(false);
            lock (_gate) foreach (var bulb in bulbs) p.Known.Add(bulb.Id);
            return bulbs.Select(b => b with { Id = p.Qualify(b.Id) }).ToArray();
        })).ConfigureAwait(false);
        return [.. inventories.SelectMany(b => b)];
    }

    public async Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default)
    {
        var (provider, id) = Route(bulbId);
        if (provider is null || id.Length == 0) return new BulbStatus(bulbId, false, null);
        try
        {
            var result = await provider.Service.GetStatusAsync(id, ct).ConfigureAwait(false);
            return result with { BulbId = bulbId };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return new BulbStatus(bulbId, false, null); }
    }

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bulbIds);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Colour is not null && change.Warmth is not null)
            throw new ArgumentException("A bulb shows a colour or a white, not both.", nameof(change));

        var requested = bulbIds.Distinct(StringComparer.Ordinal).ToArray();
        var batches = requested.Select(id => (Id: id, Route: Route(id))).GroupBy(item => item.Route.Provider);
        var results = await Task.WhenAll(batches.Select(async batch =>
        {
            var items = batch.ToArray();
            if (batch.Key is not { } provider)
                return items.Select(i => new BulbResult(i.Id, false, "Lighting provider is not configured")).ToArray();
            try
            {
                var valid = items.Where(i => i.Route.LocalId.Length > 0).Select(i => i.Route.LocalId).ToArray();
                IReadOnlyList<BulbResult> response = valid.Length == 0 ? [] : await provider.Service.ApplyAsync(valid, change, ct).ConfigureAwait(false);
                return items.Select(i =>
                {
                    var result = response.FirstOrDefault(r => r.BulbId == i.Route.LocalId);
                    return result is null ? new BulbResult(i.Id, false, "No result from lighting provider") : result with { BulbId = i.Id };
                }).ToArray();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                return items.Select(i => new BulbResult(i.Id, false, "Lighting provider could not be reached")).ToArray();
            }
        })).ConfigureAwait(false);
        var byId = results.SelectMany(r => r).ToDictionary(r => r.BulbId, StringComparer.Ordinal);
        return requested.Select(id => byId[id]).ToArray();
    }

    public Task IdentifyAsync(string bulbId, CancellationToken ct = default)
    {
        var (provider, id) = Route(bulbId);
        if (provider is null || id.Length == 0) throw new InvalidOperationException("Lighting provider is not configured");
        return provider.Service.IdentifyAsync(id, ct);
    }

    /// <summary>The connection owners dispose their own services. The router only removes subscriptions.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            foreach (var provider in _providers)
            {
                provider.Service.StatusChanged -= provider.StatusHandler;
                provider.Service.BulbChanged -= provider.BulbHandler;
            }
        }
        return ValueTask.CompletedTask;
    }
}
