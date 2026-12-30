using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

public sealed partial class AppViewModel
{
    public RoutinesViewModel Routines { get; } = new();

    /// <summary>One tap on a routine. It is one undo, and a bulb that is away does not hold up the rest.</summary>
    public void RunRoutine(RoutineViewModel button)
    {
        if (button.Routine is not { } routine || _lights.IsDisabled) return;
        var bulbs = Send(routine);
        if (bulbs.Count > 0) Log.Info("Lights", $"Running a routine on {Count(bulbs.Count)}");
    }

    private static string Count(int bulbs) => $"{bulbs} {(bulbs == 1 ? "bulb" : "bulbs")}";

    /// <summary>Returns the bulbs it was sent to.</summary>
    /// <param name="only">Just these bulbs, for another try. Null for all of them.</param>
    private IReadOnlyCollection<string> Send(Routine routine, IReadOnlyCollection<string>? only = null)
    {
        // Only bulbs that are still set up.
        var here = _tiles.SelectMany(t => t.Light.BulbIds).ToHashSet(StringComparer.Ordinal);
        var looks = routine.Bulbs.Where(b => here.Contains(b.Key) && only?.Contains(b.Key) != false).ToDictionary(StringComparer.Ordinal);
        // The newest routine wins, so an older one stops trying these bulbs.
        foreach (var run in _runs) run.Forget(looks.Keys);
        // Bulbs that want the same thing go together. The shared key makes it all one undo.
        foreach (var same in looks.GroupBy(l => LightChanges.Set(l.Value), l => l.Key))
        {
            _lights.Change("routine:" + routine.Id, [.. same], same.Key);
        }
        return looks.Keys;
    }

    /// <summary>The editor for a routine, or for a new one.</summary>
    public RoutineEditorViewModel EditRoutine(RoutineViewModel button) => new(button.Routine, _tiles, _lights, Palette.From(_settings.Colours));

    public void SaveRoutine(RoutineEditorViewModel editor)
    {
        if (!editor.CanSave) return;
        var routine = editor.Build();
        var routines = _settings.Routines.ToList();
        var at = routines.FindIndex(r => r.Id == routine.Id);
        if (routine.Schedule is { } schedule)
        {
            var before = at < 0 ? null : routines[at].Schedule;
            // A new time starts from now, so saving never runs a time that has passed.
            routine = routine with { Schedule = Schedules.IsSame(before, schedule) ? before : FromNow(schedule) };
            if (routine.Schedule != before) _waitingRoutines.Remove(routine.Id);
        }
        _runs.RemoveAll(r => r.Routine.Id == routine.Id);
        if (at < 0) routines.Add(routine);
        else routines[at] = routine;
        KeepRoutines(routines);
        Log.Info("Settings", at < 0 ? "Routine added" : "Routine changed");
    }

    public void DeleteRoutine(string id)
    {
        _runs.RemoveAll(r => r.Routine.Id == id);
        KeepRoutines([.. _settings.Routines.Where(r => r.Id != id)]);
        Log.Info("Settings", "Routine deleted");
    }

    private void KeepRoutines(IReadOnlyList<Routine> routines)
    {
        _settings = _settings with { Routines = routines };
        RefreshRoutines();
        Save();
    }

    private void RefreshRoutines() => Routines.Show(_settings.Routines, _tiles, _lights);
}
