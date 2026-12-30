using Lumen.Core;

namespace Lumen.Presentation.Lights;

/// <summary>Writes what was asked of the lights once a finger settles, so a slide is one line in the log.</summary>
internal sealed class ChangeNotes : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1.5);

    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private string[] _bulbs = [];
    private LightChange? _change;
    private bool _disposed;

    public ChangeNotes() => _timer = new Timer(_ => Flush());

    public void Add(IReadOnlyList<string> bulbIds, LightChange change)
    {
        var bulbs = bulbIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        lock (_gate)
        {
            if (_disposed || bulbs.Length == 0) return;
            // Other lights, or off after on, is a new thing asked.
            if (_change is not null && (!_bulbs.SequenceEqual(bulbs) || (change.IsOn is { } on && _change.IsOn is { } was && on != was))) Write();
            _bulbs = bulbs;
            _change = LightChanges.Join(_change, change);
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
    }

    public void Flush()
    {
        lock (_gate) Write();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            Write();
            _disposed = true;
        }
        _timer.Dispose();
    }

    private void Write()
    {
        if (_change is not { } change) return;
        _change = null;
        var what = new List<string>();
        if (change.IsOn is { } on) what.Add(on ? "on" : "off");
        if (change.Colour is not null) what.Add("new colour");
        if (change.Warmth is not null) what.Add("white");
        if (change.Brightness is { } brightness) what.Add($"brightness {brightness}%");
        var who = _bulbs.Length == 1 ? Log.Bulb(_bulbs[0]) : $"{_bulbs.Length} bulbs";
        Log.Info("Lights", $"Asked {who}: {string.Join(", ", what)}");
    }
}
