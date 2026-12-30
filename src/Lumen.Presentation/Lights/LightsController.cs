using System.Runtime.CompilerServices;
using Lumen.Core;
using Lumen.Meross;

namespace Lumen.Presentation.Lights;

/// <summary>One or more bulbs seen as a single light.</summary>
public sealed record LightLook(bool IsReachable, bool IsKnown, bool IsOn, int Brightness, LightMode Mode, Rgb Colour, int Warmth);

/// <summary>What a change did, for undo. The key joins the many small steps of one slide into one undo.</summary>
public sealed record LightsChanged(string Key, IReadOnlyDictionary<string, LightState> Before, IReadOnlyDictionary<string, LightState> After);

/// <summary>
/// Holds what every bulb looks like on screen. A change shows at once and is corrected when the bulb reports back.
/// Every member is used on the screen's thread. Each bulb has its own sender, so a slow bulb never holds up the others.
/// </summary>
public sealed class LightsController : ILightTarget, IAsyncDisposable
{
    private sealed class Cell(string id)
    {
        public string Id { get; } = id;
        public BulbStatus? Reported;
        public LightState? Shown;
        /// <summary>The last send failed and the bulb has not been heard from since.</summary>
        public bool Failed;
        /// <summary>Sends that are waiting or running. While there are any, the screen keeps the user's choice.</summary>
        public int Sending;
        public int Version;
        public LatestValueSender<bool>? Sender;
        public readonly Lock Gate = new();
        public LightChange? Unsent;
        /// <summary>The problem last logged, so it can be said when it is over.</summary>
        public string? Problem;
        /// <summary>The colour or white the bulb was last known to have, to notice a change made in another app.</summary>
        public LightState? Seen;
        /// <summary>The Daylight warmth that has been sent and not yet seen.</summary>
        public int? Asked;
    }

    private readonly IBulbService _bulbs;
    private readonly IUiThread _ui;
    private readonly Dictionary<string, Cell> _cells = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly ChangeNotes _notes = new();
    private bool _disposed;
    private readonly HashSet<string> _following = new(StringComparer.Ordinal);
    /// <summary>Saved states that were following Daylight, so undo can give it back.</summary>
    private readonly ConditionalWeakTable<LightState, object> _daylit = [];
    private int? _warmth;

    /// <summary>Two warmths this close look the same.</summary>
    private const int SameWarmth = 3;

    public LightsController(IBulbService bulbs, IUiThread ui)
    {
        _bulbs = bulbs;
        _ui = ui;
        Connection = bulbs.Status;
        bulbs.BulbChanged += OnBulbChanged;
        bulbs.StatusChanged += OnStatusChanged;
    }

    public ConnectionStatus Connection { get; private set; }
    /// <summary>Lumen started without Meross. Every light shows that it could not connect.</summary>
    internal bool IsDisabled { get; set; }

    /// <summary>Something on screen may look different.</summary>
    public event Action? Changed;
    public event Action<ConnectionStatus>? ConnectionChanged;
    /// <summary>The user changed some lights. Not raised for undo and redo.</summary>
    public event Action<LightsChanged>? Edited;
    /// <summary>A bulb took what it was sent, or did not.</summary>
    internal event Action<string, bool>? Delivered;
    /// <summary>A light started or stopped following Daylight.</summary>
    public event Action? FollowingChanged;

    /// <summary>The bulbs that follow Daylight.</summary>
    public IReadOnlyList<string> Following => [.. _following.Order(StringComparer.Ordinal)];

    public bool HasDaylight => true;
    public bool Follows(IReadOnlyList<string> bulbIds) => bulbIds.Count > 0 && bulbIds.All(_following.Contains);

    /// <summary>The saved choice, read at start up.</summary>
    public void UseFollowing(IEnumerable<string> bulbIds)
    {
        _following.Clear();
        _following.UnionWith(bulbIds);
        Changed?.Invoke();
    }

    /// <summary>The warmth Daylight wants now. Only lights that are on and not already there are told.</summary>
    public void SetDaylight(int warmth)
    {
        _warmth = warmth;
        var sent = false;
        foreach (var id in _following) sent |= KeepUp(Find(id));
        if (sent) Changed?.Invoke();
    }

    /// <summary>Daylight was picked. The bulbs in <paramref name="now"/> turn on, and the rest follow once on.</summary>
    public void Follow(string key, IReadOnlyList<string> all, IReadOnlyList<string> now)
    {
        var added = false;
        var wereFollowing = all.Where(_following.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var id in all) added |= _following.Add(id);
        if (added)
        {
            Log.Info("Lights", $"Daylight chosen for {all.Count} {(all.Count == 1 ? "bulb" : "bulbs")}");
            FollowingChanged?.Invoke();
        }
        var change = new LightChange { IsOn = true, Warmth = _warmth ?? Daylight.Day };
        Edit(key, now, change, byHand: false, wereFollowing, alsoTrack: all);
    }

    public LightLook Look(IReadOnlyList<string> bulbIds)
    {
        var cells = bulbIds.Select(Find).ToList();
        var here = cells.Where(IsReachable).ToList();
        return LookOf(here.Count > 0, here.Select(c => c.Shown).OfType<LightState>().ToList());
    }

    internal static LightLook LookOf(bool isReachable, IReadOnlyCollection<LightState> states)
    {
        var lit = states.Where(s => s.IsOn).ToList();
        // Unlit bulbs still have a colour, which is what they will show when turned on.
        var main = lit.Count > 0 ? lit[0] : states.FirstOrDefault();
        var brightness = lit.Count > 0 ? (int)Math.Round(lit.Average(s => s.Brightness)) : main?.Brightness ?? 0;
        return new LightLook(isReachable, main is not null, lit.Count > 0, brightness,
            main?.Mode ?? LightMode.Colour, main is null ? default : Palette.Of(main), main?.Warmth ?? 0);
    }

    public bool IsLit(string bulbId) => Find(bulbId) is var cell && IsReachable(cell) && cell.Shown is { IsOn: true };

    public void Change(string key, IReadOnlyList<string> bulbIds, LightChange change) =>
        Edit(key, bulbIds, change, byHand: change.Colour is not null || change.Warmth is not null,
            bulbIds.Where(_following.Contains).ToHashSet(StringComparer.Ordinal));

    /// <param name="byHand">A colour or white was chosen, so Daylight leaves these bulbs alone from now on.</param>
    /// <param name="alsoTrack">Bulbs whose Daylight membership changed without sending a command (such as off bulbs).</param>
    private void Edit(string key, IReadOnlyList<string> bulbIds, LightChange change, bool byHand, HashSet<string> wereFollowing, IReadOnlyList<string>? alsoTrack = null)
    {
        var before = new Dictionary<string, LightState>(StringComparer.Ordinal);
        var after = new Dictionary<string, LightState>(StringComparer.Ordinal);
        var dropped = false;
        var sentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in bulbIds.Distinct(StringComparer.Ordinal))
        {
            sentIds.Add(id);
            var cell = Find(id);
            // A bulb that cannot be reached is still tried, but there is nothing to undo.
            if (IsReachable(cell) && cell.Shown is { } shown)
            {
                before[id] = shown;
                if (wereFollowing.Contains(id)) _daylit.AddOrUpdate(shown, this);
            }
            if (byHand) dropped |= _following.Remove(id);
            var follows = _following.Contains(id);
            var sent = change;
            // A light turned on comes on already at the right warmth.
            if (follows && change.IsOn == true && _warmth is { } warmth && (change.Warmth is not null || !IsAt(cell.Shown, warmth)))
            {
                sent = change with { Warmth = warmth };
            }
            if (follows && sent.Warmth is { } asked) cell.Asked = asked;
            Send(cell, sent);
            if (!before.ContainsKey(id)) continue;
            after[id] = cell.Shown!;
            if (follows) _daylit.AddOrUpdate(cell.Shown!, this);
        }
        if (alsoTrack is not null)
        {
            foreach (var id in alsoTrack.Distinct(StringComparer.Ordinal))
            {
                if (sentIds.Contains(id)) continue;
                var cell = Find(id);
                if (!IsReachable(cell) || cell.Shown is not { } shown) continue;
                before[id] = shown;
                if (wereFollowing.Contains(id)) _daylit.AddOrUpdate(shown, this);
                var copy = shown with { };
                after[id] = copy;
                if (_following.Contains(id)) _daylit.AddOrUpdate(copy, this);
            }
        }
        if (dropped) FollowingChanged?.Invoke();
        _notes.Add(bulbIds, change);
        if (before.Count > 0) Edited?.Invoke(new LightsChanged(key, before, after));
        Changed?.Invoke();
    }

    /// <summary>How one bulb is set now. Null when it cannot be reached or has not been read.</summary>
    public LightState? StateOf(string bulbId) => Find(bulbId) is var cell && IsReachable(cell) ? cell.Shown : null;

    /// <summary>Puts bulbs back to a saved look. Used by undo and redo.</summary>
    public void Restore(IReadOnlyDictionary<string, LightState> states)
    {
        Log.Info("Lights", $"Undo or redo of {states.Count} bulbs");
        var moved = false;
        foreach (var (id, state) in states)
        {
            var cell = Find(id);
            var change = LightChanges.Restore(state);
            if (_daylit.TryGetValue(state, out _))
            {
                moved |= _following.Add(id);
                // Back to Daylight as it is now, not as it was then.
                if (state.IsOn && _warmth is { } warmth)
                {
                    change = change with { Colour = null, Warmth = warmth };
                    cell.Asked = warmth;
                }
            }
            else moved |= _following.Remove(id);
            // An off bulb that stays off only needed its Daylight state restored.
            if (!state.IsOn && cell.Shown is { IsOn: false }) continue;
            Send(cell, change);
        }
        if (moved) FollowingChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Reads every bulb once. Later changes arrive by themselves.</summary>
    public async Task ReadAsync(IEnumerable<string> bulbIds)
    {
        await Task.WhenAll(bulbIds.Distinct(StringComparer.Ordinal).Select(id => ReadOneAsync(Find(id)))).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _notes.Dispose();
        _bulbs.BulbChanged -= OnBulbChanged;
        _bulbs.StatusChanged -= OnStatusChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        foreach (var sender in _cells.Values.Select(c => c.Sender).OfType<LatestValueSender<bool>>().ToList())
        {
            await sender.DisposeAsync().ConfigureAwait(false);
        }
    }

    private Cell Find(string id)
    {
        if (!_cells.TryGetValue(id, out var cell)) _cells[id] = cell = new Cell(id);
        return cell;
    }

    // Until a bulb has been heard from it gets the benefit of the doubt, so nothing flashes a warning at start up.
    private bool IsReachable(Cell cell) =>
        !IsDisabled && Connection != ConnectionStatus.Offline && !cell.Failed && cell.Reported?.IsReachable != false;

    private void Send(Cell cell, LightChange change)
    {
        if (_disposed) return;
        cell.Shown = LightChanges.Apply(cell.Shown, change);
        lock (cell.Gate)
        {
            if (cell.Unsent is null) cell.Sending++;
            cell.Unsent = LightChanges.Join(cell.Unsent, change);
        }
        cell.Sender ??= new LatestValueSender<bool>((_, ct) => SendAsync(cell, ct));
        cell.Sender.Post(true);
    }

    /// <summary>Runs in the background. Takes everything changed since the last send, so nothing is lost or sent twice.</summary>
    private async Task SendAsync(Cell cell, CancellationToken ct)
    {
        LightChange? change;
        lock (cell.Gate) (change, cell.Unsent) = (cell.Unsent, null);
        if (change is null) return;

        var worked = false;
        string? problem = null;
        Exception? error = null;
        try
        {
            var results = await _bulbs.ApplyAsync([cell.Id], change, ct).ConfigureAwait(false);
            worked = results.Count > 0 && results.All(r => r.Succeeded);
            problem = results.FirstOrDefault(r => !r.Succeeded)?.Problem;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        // Shown on the tile as a light that could not connect.
        catch (Exception e) { error = e; }
        _ui.Post(() =>
        {
            Note(cell, worked, problem, error);
            Sent(cell, worked);
        });
    }

    private static void Note(Cell cell, bool worked, string? problem, Exception? error)
    {
        if (worked)
        {
            if (cell.Problem is not null) Log.Info("Lights", $"Changes to {Log.Bulb(cell.Id)} are working again");
            cell.Problem = null;
            return;
        }
        var why = problem ?? error?.GetType().Name ?? "No reason given";
        cell.Problem = why;
        Log.Warning("Lights", $"Could not change {Log.Bulb(cell.Id)}: {why}", error);
    }

    private void Sent(Cell cell, bool worked)
    {
        cell.Failed = !worked;
        if (--cell.Sending == 0)
        {
            cell.Shown = cell.Reported?.State;
            Notice(cell);
            KeepUp(cell);
        }
        Changed?.Invoke();
        Delivered?.Invoke(cell.Id, worked);
    }

    private async Task ReadOneAsync(Cell cell)
    {
        var version = cell.Version;
        BulbStatus status;
        try { status = await _bulbs.GetStatusAsync(cell.Id, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Warning("Lights", $"Could not read {Log.Bulb(cell.Id)}", e);
            status = new BulbStatus(cell.Id, false, null);
        }
        _ui.Post(() =>
        {
            // Something newer arrived while this was being read.
            if (cell.Version == version) Report(cell, status);
        });
    }

    private void OnBulbChanged(object? sender, BulbStatus status) => _ui.Post(() => Report(Find(status.BulbId), status));

    private void Report(Cell cell, BulbStatus status)
    {
        cell.Version++;
        cell.Reported = status;
        if (status.IsReachable) cell.Failed = false;
        if (cell.Sending == 0)
        {
            cell.Shown = status.State;
            Notice(cell);
            KeepUp(cell);
        }
        Changed?.Invoke();
    }

    /// <summary>A colour or white that Lumen did not send was set by someone, so Daylight stops.</summary>
    private void Notice(Cell cell)
    {
        if (cell.Reported is not { IsReachable: true, State: { } state }) return;
        var ours = cell.Asked is { } asked && IsAt(state, asked);
        if (!ours && cell.Seen is { } seen && !SameLook(seen, state) && _following.Remove(cell.Id))
        {
            Log.Info("Lights", $"{Log.Bulb(cell.Id)} was set by hand, so Daylight leaves it alone");
            FollowingChanged?.Invoke();
        }
        cell.Seen = state;
        cell.Asked = null;
    }

    /// <summary>Sends Daylight's warmth to a bulb that wants it. A bulb that is off is never sent anything.</summary>
    private bool KeepUp(Cell cell)
    {
        if (_disposed || _warmth is not { } warmth || !_following.Contains(cell.Id)) return false;
        if (Connection != ConnectionStatus.Connected || cell.Sending > 0 || cell.Reported is null || !IsReachable(cell)) return false;
        if (cell.Shown is not { IsOn: true } shown || IsAt(shown, warmth)) return false;
        cell.Asked = warmth;
        Send(cell, new LightChange { Warmth = warmth });
        return true;
    }

    private static bool IsAt(LightState? state, int warmth) =>
        state is { Mode: LightMode.White } && Math.Abs(state.Warmth - warmth) <= SameWarmth;

    private static bool SameLook(LightState a, LightState b) => a.Mode == b.Mode && (a.Mode == LightMode.White
        ? Math.Abs(a.Warmth - b.Warmth) <= SameWarmth
        : (a.R, a.G, a.B) == (b.R, b.G, b.B));

    private void OnStatusChanged(object? sender, ConnectionStatus status) => _ui.Post(() =>
    {
        Connection = status;
        if (status == ConnectionStatus.Connected)
        {
            foreach (var cell in _cells.Values) cell.Failed = false;
        }
        ConnectionChanged?.Invoke(status);
        Changed?.Invoke();
    });
}
