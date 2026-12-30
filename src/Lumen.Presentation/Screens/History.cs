using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Services.Undo;

namespace Lumen.Presentation.Screens;

/// <summary>What Home shows: the pinned lights in order, and whether the weather is there.</summary>
public sealed record HomeLayout(IReadOnlyList<string> Pinned, bool ShowWeather);

/// <summary>
/// One line of undo for both light changes and Home edits, newest first. Light changes live in <see cref="UndoHistory"/>.
/// </summary>
internal sealed class History(TimeProvider time)
{
    /// <summary>Steps of the same slide closer together than this become one undo.</summary>
    private static readonly TimeSpan SameGesture = TimeSpan.FromSeconds(1.5);

    /// <summary>A null layout stands for the newest entry in the light history.</summary>
    private sealed record Step(HomeLayout? Before, HomeLayout? After);

    private readonly UndoHistory _lights = new();
    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private LightsChanged? _open;
    private long _openedAt;

    public bool CanUndo => _undo.Count > 0 || _open is not null;
    public bool CanRedo => _redo.Count > 0 && _open is null;

    public void Add(LightsChanged change)
    {
        var now = time.GetTimestamp();
        if (_open is { } open && open.Key == change.Key && time.GetElapsedTime(_openedAt, now) < SameGesture)
        {
            var before = new Dictionary<string, LightState>(change.Before);
            foreach (var (id, state) in open.Before) before[id] = state;
            var after = new Dictionary<string, LightState>(open.After);
            foreach (var (id, state) in change.After) after[id] = state;
            _open = new LightsChanged(change.Key, before, after);
        }
        else
        {
            Close();
            _open = change;
        }
        _openedAt = now;
    }

    public void Add(HomeLayout before, HomeLayout after)
    {
        Close();
        Push(new Step(before, after));
    }

    public bool Undo(Action<IReadOnlyDictionary<string, LightState>> lights, Action<HomeLayout> layout)
    {
        Close();
        return Move(_undo, _redo, step => step.Before, () => _lights.Undo()?.Before, lights, layout);
    }

    public bool Redo(Action<IReadOnlyDictionary<string, LightState>> lights, Action<HomeLayout> layout)
    {
        Close();
        return Move(_redo, _undo, step => step.After, () => _lights.Redo()?.After, lights, layout);
    }

    private static bool Move(List<Step> from, List<Step> to, Func<Step, HomeLayout?> side,
        Func<IReadOnlyDictionary<string, LightState>?> nextLights,
        Action<IReadOnlyDictionary<string, LightState>> lights, Action<HomeLayout> layout)
    {
        if (from.Count == 0) return false;
        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(step);
        if (side(step) is { } home) layout(home);
        else if (nextLights() is { } states) lights(states);
        return true;
    }

    /// <summary>Ends the current slide, so it becomes one entry.</summary>
    private void Close()
    {
        if (_open is not { } open) return;
        _open = null;
        if (open.Before.All(pair => open.After.TryGetValue(pair.Key, out var after) && after == pair.Value)) return;
        // The light history drops its oldest entry when it is full, so the matching step goes too.
        if (_lights.UndoCount == UndoHistory.Capacity) _undo.RemoveAt(_undo.FindIndex(s => s.Before is null));
        _lights.Record(new UndoEntry(open.Before, open.After));
        Push(new Step(null, null));
    }

    private void Push(Step step)
    {
        _undo.Add(step);
        _redo.Clear();
    }
}
