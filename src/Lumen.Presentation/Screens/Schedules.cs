using System.Globalization;
using Lumen.Core;

namespace Lumen.Presentation.Screens;

/// <summary>Works out when a routine is due, and how its schedule reads.</summary>
public static class Schedules
{
    /// <summary>A routine missed by more than this is skipped, so lights never change hours later.</summary>
    public static readonly TimeSpan LongestLate = TimeSpan.FromMinutes(5);

    /// <summary>A week, starting on Monday.</summary>
    public static IReadOnlyList<DayOfWeek> Week { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>
    /// The latest scheduled time that has come and has not been dealt with, looking back as far as yesterday.
    /// </summary>
    /// <returns>What the clock on the wall says at that time, and how long ago it was.</returns>
    public static (DateTime Time, TimeSpan Late)? Due(RoutineSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!schedule.IsOn || schedule.Last is not { } last) return null;
        for (var back = 0; back <= 1; back++)
        {
            var time = now.Date.AddDays(-back) + schedule.Time.ToTimeSpan();
            if (time <= last) return null;
            if (!schedule.Days.Contains(time.DayOfWeek)) continue;
            // A time the clock shows twice counts the first time. A time it jumps over counts just after the jump.
            var offset = zone.IsAmbiguousTime(time) ? zone.GetAmbiguousTimeOffsets(time).Max() : zone.GetUtcOffset(time);
            var late = now - new DateTimeOffset(time, offset);
            if (late >= TimeSpan.Zero) return (time, late);
        }
        return null;
    }

    public static bool IsSame(RoutineSchedule? a, RoutineSchedule? b) =>
        a is not null && b is not null && a.IsOn == b.IsOn && a.Time == b.Time && a.Days.ToHashSet().SetEquals(b.Days);

    /// <summary>For example "7:00 am, weekdays".</summary>
    public static string Text(TimeOnly time, IReadOnlyCollection<DayOfWeek> days) => $"{Text(time)}, {Text(days)}";

    public static string Text(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();

    private static string Text(IReadOnlyCollection<DayOfWeek> days)
    {
        var chosen = Week.Where(days.Contains).ToList();
        if (chosen.Count == 7) return "every day";
        if (chosen.SequenceEqual(Week.Take(5))) return "weekdays";
        if (chosen.SequenceEqual(Week.Skip(5))) return "weekends";
        // The short way round, so it fits on the routine's card.
        if (chosen.Count >= 5) return $"every day but {string.Join(", ", Week.Except(chosen).Select(ShortName))}";
        return string.Join(", ", chosen.Select(ShortName));
    }

    public static string ShortName(DayOfWeek day) => day.ToString()[..3];
}
