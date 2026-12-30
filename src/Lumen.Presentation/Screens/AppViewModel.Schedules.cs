using Lumen.Core;

namespace Lumen.Presentation.Screens;

public sealed partial class AppViewModel
{
    /// <summary>A scheduled run that some bulbs have not confirmed yet.</summary>
    private sealed class ScheduledRun(Routine routine, DateTimeOffset until, IEnumerable<string> bulbs)
    {
        private readonly HashSet<string> _sending = new(bulbs, StringComparer.Ordinal);
        private readonly HashSet<string> _failed = new(StringComparer.Ordinal);

        public Routine Routine { get; } = routine;
        /// <summary>No more tries after this.</summary>
        public DateTimeOffset Until { get; } = until;
        public IReadOnlyCollection<string> Failed => _failed;
        public bool IsDone => _sending.Count == 0 && _failed.Count == 0;

        public void Heard(string bulb, bool worked)
        {
            if (_sending.Remove(bulb))
            {
                if (!worked) _failed.Add(bulb);
            }
            // Someone has used this light since, so it is left to them.
            else _failed.Remove(bulb);
        }

        public void Forget(IEnumerable<string> bulbs)
        {
            foreach (var bulb in bulbs)
            {
                _sending.Remove(bulb);
                _failed.Remove(bulb);
            }
        }

        public void Retrying(IEnumerable<string> bulbs) => _sending.UnionWith(bulbs);
    }

    private readonly List<ScheduledRun> _runs = [];
    /// <summary>Routines that are due and waiting for the lights to connect.</summary>
    private readonly HashSet<string> _waitingRoutines = new(StringComparer.Ordinal);

    private bool CanRunSchedules => State == AppState.Ready && !_lights.IsDisabled && _lights.Connection == ConnectionStatus.Connected;

    /// <summary>What the clock on the wall says, to the second.</summary>
    private DateTime WallTime()
    {
        var now = _services.Time.GetLocalNow().DateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    private RoutineSchedule FromNow(RoutineSchedule schedule) => schedule with { Last = WallTime() };

    /// <summary>
    /// Runs what is due. Called once a minute, on waking, and when the lights connect. Each time is run or skipped once,
    /// and that is saved, so closing and opening Lumen does not run it again.
    /// </summary>
    private void RunSchedules()
    {
        if (_disposed) return;
        RetryRuns();
        var now = _services.Time.GetLocalNow();
        List<Routine>? kept = null;
        List<(Routine Routine, TimeSpan Late)> due = [];
        for (var i = 0; i < _settings.Routines.Count; i++)
        {
            var routine = _settings.Routines[i];
            if (routine.Schedule is not { IsOn: true } schedule) continue;
            DateTime done;
            // Not seen before, or the clock was far ahead and has been put right.
            if (schedule.Last is not { } last || last > now.DateTime.AddDays(1)) done = WallTime();
            else if (Schedules.Due(schedule, now, _services.Time.LocalTimeZone) is { } next)
            {
                if (next.Late > Schedules.LongestLate)
                {
                    var why = _waitingRoutines.Contains(routine.Id) ? "The lights did not connect in time" : "Lumen was closed or asleep";
                    Log.Info("Lights", $"Skipped {routine.Name}, set for {Schedules.Text(schedule.Time)}. {why}");
                }
                else if (CanRunSchedules) due.Add((routine, next.Late));
                else
                {
                    if (State != AppState.Starting && _waitingRoutines.Add(routine.Id))
                        Log.Info("Lights", $"{routine.Name} is due and waiting for the lights to connect");
                    continue;
                }
                done = next.Time;
            }
            else continue;
            _waitingRoutines.Remove(routine.Id);
            kept ??= [.. _settings.Routines];
            kept[i] = routine with { Schedule = schedule with { Last = done } };
        }
        // Saved first, so nothing can run twice.
        if (kept is not null) KeepRoutines(kept);
        foreach (var (routine, late) in due)
        {
            var bulbs = Send(routine);
            Log.Info("Lights", bulbs.Count == 0 ? $"{routine.Name} was due but has no lights" : $"Ran {routine.Name} on schedule on {Count(bulbs.Count)}");
            if (bulbs.Count > 0) _runs.Add(new ScheduledRun(routine, now - late + Schedules.LongestLate, bulbs));
        }
    }

    /// <summary>Tries the bulbs that did not answer again, for as long as the routine may still run late.</summary>
    private void RetryRuns()
    {
        if (_runs.Count == 0) return;
        var now = _services.Time.GetUtcNow();
        foreach (var run in _runs.ToList())
        {
            var isOver = now > run.Until;
            if (run.Failed.Count > 0 && isOver)
                Log.Warning("Lights", $"{run.Routine.Name} could not change {Count(run.Failed.Count)}");
            if (run.IsDone || isOver) _runs.Remove(run);
            else if (run.Failed.Count > 0 && CanRunSchedules)
            {
                string[] again = [.. run.Failed];
                Log.Info("Lights", $"Trying {run.Routine.Name} again on {Count(again.Length)}");
                run.Retrying(Send(run.Routine, again));
            }
        }
    }

    private void OnDelivered(string bulb, bool worked)
    {
        foreach (var run in _runs) run.Heard(bulb, worked);
        _runs.RemoveAll(r => r.IsDone);
    }
}
