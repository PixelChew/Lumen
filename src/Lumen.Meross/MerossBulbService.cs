using Lumen.Core;

namespace Lumen.Meross;

/// <summary>
/// Controls the bulbs through Meross. It connects when the account signs in and stops when it signs out.
/// Events arrive on a background thread, so screens must move to their own thread before drawing.
/// </summary>
internal sealed class MerossBulbService : IBulbService, IHomeOwner
{
    private readonly MerossAccount _account;
    private readonly Func<IMqttLink> _newLink;
    private readonly MerossOptions _options;
    private readonly Lock _gate = new();
    private MerossHome? _home;
    private ConnectionStatus _status = ConnectionStatus.SignedOut;
    private bool _disposed;

    public MerossBulbService(MerossAccount account, Func<IMqttLink> newLink, MerossOptions options)
    {
        _account = account;
        _newLink = newLink;
        _options = options;
        account.SessionChanged += OnSessionChanged;
        if (account.Session is { } session) OnSessionChanged(session);
    }

    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    public ConnectionStatus Status
    {
        get { lock (_gate) return _status; }
    }

    public async Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default) =>
        await Home().GetBulbsAsync(ct).ConfigureAwait(false);

    public async Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default) =>
        await Home().GetStatusAsync(bulbId, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bulbIds);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Colour is not null && change.Warmth is not null)
        {
            throw new ArgumentException("A bulb shows a colour or a white, not both.", nameof(change));
        }

        MerossHome? home;
        lock (_gate) home = _home;
        if (home is not null) return await home.ApplyAsync(bulbIds, change, ct).ConfigureAwait(false);
        var problem = MerossException.Describe(MerossProblem.NotSignedIn);
        return [.. bulbIds.Distinct().Select(id => new BulbResult(id, false, problem))];
    }

    public async Task IdentifyAsync(string bulbId, CancellationToken ct = default) =>
        await Home().IdentifyAsync(bulbId, ct).ConfigureAwait(false);

    /// <summary>Tests the connection now. For when Wi-Fi changes or the Surface wakes.</summary>
    public void CheckConnection()
    {
        MerossHome? home;
        lock (_gate) home = _home;
        home?.Nudge();
    }

    public async ValueTask DisposeAsync()
    {
        MerossHome? home;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            home = _home;
            _home = null;
        }
        _account.SessionChanged -= OnSessionChanged;
        if (home is not null) await home.StopAsync().ConfigureAwait(false);
    }

    private MerossHome Home()
    {
        lock (_gate) return _home ?? throw new MerossException(MerossProblem.NotSignedIn);
    }

    private void OnSessionChanged(MerossSession? session)
    {
        MerossHome? old, next;
        lock (_gate)
        {
            if (_disposed) return;
            old = _home;
            next = session is null ? null : new MerossHome(session, _account.Api, _newLink, _options, this);
            _home = next;
        }
        if (old is not null) _ = old.StopAsync();
        SetStatus(next, next is null ? ConnectionStatus.SignedOut : ConnectionStatus.Connecting);
        next?.Start();
    }

    void IHomeOwner.OnStatus(MerossHome home, ConnectionStatus status) => SetStatus(home, status);

    void IHomeOwner.OnBulb(MerossHome home, BulbStatus status)
    {
        lock (_gate) if (!ReferenceEquals(home, _home)) return;
        Raise(BulbChanged, status);
    }

    void IHomeOwner.OnExpired(MerossSession session) => _account.Expire(session);

    private void SetStatus(MerossHome? home, ConnectionStatus status)
    {
        lock (_gate)
        {
            // Ignore news from a sign in that has already been replaced.
            if (!ReferenceEquals(home, _home) || _status == status) return;
            _status = status;
        }
        var level = status == ConnectionStatus.Offline ? "offline" : status == ConnectionStatus.SignedOut ? "signed out"
            : status == ConnectionStatus.Connecting ? "connecting" : "connected";
        if (status == ConnectionStatus.Offline) Log.Warning("Meross", $"Lights are {level}");
        else Log.Info("Meross", $"Lights are {level}");
        Raise(StatusChanged, status);
    }

    private void Raise<T>(EventHandler<T>? handlers, T value)
    {
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<T>>())
        {
            try { handler(this, value); }
            // One faulty listener must not break the connection.
            catch (Exception e) { Log.Error("Meross", "A listener failed", e); }
        }
    }
}
