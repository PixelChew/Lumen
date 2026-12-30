namespace Lumen.Presentation.Lights;

/// <summary>
/// How warm Daylight's white is at a given moment: cooler in the day and warmer in the evening. It follows the sun
/// where the weather is for, and the clock when no place is set. It is worked out here, so it needs no internet.
/// </summary>
public static class Daylight
{
    /// <summary>Warmth runs from 0 (warmest) to 100 (coolest).</summary>
    public const int Night = 0, Day = 80;

    /// <summary>Warmth moves in these steps, so a bulb is told about a change only a few times a day.</summary>
    private const int Step = 10;

    public static int Warmth(DateTimeOffset now, double? latitude, double? longitude)
    {
        var (rise, set) = latitude is { } y && longitude is { } x && Sun(now.Date, y, x) is { } sun
            ? sun
            : (new DateTimeOffset(now.Date.AddHours(7), now.Offset), new DateTimeOffset(now.Date.AddHours(19), now.Offset));

        // Up around sunrise, and down slowly around sunset.
        var morning = Part(now, rise.AddMinutes(-30), rise.AddMinutes(60));
        var evening = 1 - Part(now, set.AddMinutes(-90), set.AddMinutes(90));
        var warmth = Night + (Day - Night) * Math.Min(morning, evening);
        return (int)Math.Round(warmth / Step, MidpointRounding.AwayFromZero) * Step;
    }

    private static double Part(DateTimeOffset now, DateTimeOffset from, DateTimeOffset to) =>
        Math.Clamp((now - from) / (to - from), 0, 1);

    /// <summary>
    /// Sunrise and sunset on a date, to within a few minutes, by NOAA's formulas.
    /// Null where the sun does not rise or does not set that day.
    /// </summary>
    public static (DateTimeOffset Rise, DateTimeOffset Set)? Sun(DateTime date, double latitude, double longitude)
    {
        var g = 2 * Math.PI / 365 * (date.DayOfYear - 1);
        var equation = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g)
            - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
        var tilt = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g)
            + 0.000907 * Math.Sin(2 * g) - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
        var lat = latitude * Math.PI / 180;
        var cos = Math.Cos(90.833 * Math.PI / 180) / (Math.Cos(lat) * Math.Cos(tilt)) - Math.Tan(lat) * Math.Tan(tilt);
        if (cos is < -1 or > 1 || double.IsNaN(cos)) return null;
        var half = Math.Acos(cos) * 180 / Math.PI * 4;
        // Minutes after midnight UTC.
        var noon = 720 - 4 * longitude - equation;
        var midnight = new DateTimeOffset(date.Date, TimeSpan.Zero);
        return (midnight.AddMinutes(noon - half), midnight.AddMinutes(noon + half));
    }
}
