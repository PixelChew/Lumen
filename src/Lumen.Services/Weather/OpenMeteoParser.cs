using System.Globalization;
using Lumen.Core;

namespace Lumen.Services.Weather;

internal static class OpenMeteoParser
{
    private const int HourForecastCount = 7;
    private const int DayForecastCount = 5;

    private static readonly string[] LocalDateTimeFormats =
    [
        "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss",
    ];

    private readonly record struct SunTimes(DateTimeOffset Sunrise, DateTimeOffset Sunset);

    public static Lumen.Core.Weather Parse(OpenMeteoResponse response, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(response);

        var current = response.Current
            ?? throw new InvalidDataException("Open-Meteo response is missing current weather.");

        if (string.IsNullOrWhiteSpace(current.Time))
        {
            throw new InvalidDataException("Open-Meteo response is missing current timestamp.");
        }

        if (current.Temperature2m is not double currentTemp)
        {
            throw new InvalidDataException("Open-Meteo response is missing current temperature.");
        }

        if (current.WeatherCode is not int currentCode)
        {
            throw new InvalidDataException("Open-Meteo response is missing current weather code.");
        }

        if (current.WindSpeed10m is not double currentWind)
        {
            throw new InvalidDataException("Open-Meteo response is missing current wind speed.");
        }

        var timeZone = ResolveTimeZone(response.Timezone);
        var fallbackOffset = TimeSpan.FromSeconds(response.UtcOffsetSeconds ?? 0);
        var currentTime = ParseLocalTimestamp(
            current.Time,
            timeZone,
            fallbackOffset,
            preferFallbackOffsetForAmbiguous: true,
            seenAmbiguous: null);
        var currentDate = DateOnly.FromDateTime(currentTime.DateTime);
        var updated = ConvertInstantToZone(utcNow, timeZone, fallbackOffset);

        var (sunTimes, days, todayHigh, todayLow, todayRainChance) =
            ParseDaily(response.Daily, currentDate, timeZone, fallbackOffset);

        var (hours, currentHourRainChance) =
            ParseHourly(response.Hourly, currentTime, sunTimes, timeZone, fallbackOffset);

        bool? fallbackCurrentIsNight = current.IsDay.HasValue ? current.IsDay.Value == 0 : null;
        var currentIsNight = IsNight(currentTime, sunTimes, fallbackCurrentIsNight);
        var rainChance = Math.Clamp(todayRainChance ?? currentHourRainChance ?? 0, 0, 100);

        return new Lumen.Core.Weather(
            Temperature: currentTemp,
            Sky: WeatherCodeMapper.ToSky(currentCode),
            IsNight: currentIsNight,
            High: todayHigh,
            Low: todayLow,
            RainChance: rainChance,
            Wind: currentWind,
            Hours: hours,
            Days: days,
            Updated: updated);
    }

    private static (
        Dictionary<DateOnly, SunTimes> SunTimes,
        List<DayForecast> Days,
        double TodayHigh,
        double TodayLow,
        int? TodayRainChance) ParseDaily(
        OpenMeteoDaily? daily,
        DateOnly currentDate,
        TimeZoneInfo? timeZone,
        TimeSpan fallbackOffset)
    {
        if (daily?.Time is null
            || daily.WeatherCode is null
            || daily.Temperature2mMax is null
            || daily.Temperature2mMin is null)
        {
            throw new InvalidDataException("Open-Meteo response is missing daily forecast data.");
        }

        var sunTimes = new Dictionary<DateOnly, SunTimes>();
        var days = new List<DayForecast>(DayForecastCount);

        double? todayHigh = null;
        double? todayLow = null;
        int? todayRainChance = null;

        double? firstHigh = null;
        double? firstLow = null;
        int? firstRainChance = null;

        var count = daily.Time.Length;
        for (var i = 0; i < count; i++)
        {
            var rawDate = daily.Time[i];
            if (string.IsNullOrWhiteSpace(rawDate)
                || !DateOnly.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                continue;
            }

            if (TryGetString(daily.Sunrise, i, out var rawSunrise)
                && TryGetString(daily.Sunset, i, out var rawSunset))
            {
                var sunrise = ParseLocalTimestamp(rawSunrise, timeZone, fallbackOffset, false, null);
                var sunset = ParseLocalTimestamp(rawSunset, timeZone, fallbackOffset, false, null);
                sunTimes[date] = new SunTimes(sunrise, sunset);
            }

            if (i >= daily.Temperature2mMax.Length
                || i >= daily.Temperature2mMin.Length
                || i >= daily.WeatherCode.Length)
            {
                continue;
            }

            if (daily.Temperature2mMax[i] is not double high
                || daily.Temperature2mMin[i] is not double low
                || daily.WeatherCode[i] is not int code)
            {
                continue;
            }

            int? rainChance = daily.PrecipitationProbabilityMax is not null && i < daily.PrecipitationProbabilityMax.Length
                ? daily.PrecipitationProbabilityMax[i]
                : null;

            if (firstHigh is null)
            {
                firstHigh = high;
                firstLow = low;
                firstRainChance = rainChance;
            }

            if (date == currentDate)
            {
                todayHigh = high;
                todayLow = low;
                todayRainChance = rainChance;
            }
            else if (date > currentDate && days.Count < DayForecastCount)
            {
                days.Add(new DayForecast(date, high, low, WeatherCodeMapper.ToSky(code)));
            }
        }

        var resolvedHigh = todayHigh ?? firstHigh
            ?? throw new InvalidDataException("Open-Meteo response is missing daily high temperature.");
        var resolvedLow = todayLow ?? firstLow
            ?? throw new InvalidDataException("Open-Meteo response is missing daily low temperature.");
        var resolvedRainChance = todayHigh.HasValue ? todayRainChance : firstRainChance;

        return (sunTimes, days, resolvedHigh, resolvedLow, resolvedRainChance);
    }

    private static (List<HourForecast> Hours, int? CurrentHourRainChance) ParseHourly(
        OpenMeteoHourly? hourly,
        DateTimeOffset currentTime,
        Dictionary<DateOnly, SunTimes> sunTimes,
        TimeZoneInfo? timeZone,
        TimeSpan fallbackOffset)
    {
        var hours = new List<HourForecast>(HourForecastCount);
        int? currentHourRainChance = null;
        DateTimeOffset? currentHourTimestamp = null;

        if (hourly?.Time is null || hourly.Temperature2m is null || hourly.WeatherCode is null)
        {
            return (hours, currentHourRainChance);
        }

        Dictionary<DateTime, int>? seenAmbiguous = null;
        var count = hourly.Time.Length;

        for (var i = 0; i < count; i++)
        {
            var rawTime = hourly.Time[i];
            if (string.IsNullOrWhiteSpace(rawTime))
            {
                continue;
            }

            var local = ParseLocalDateTime(rawTime);
            var hourTime = ResolveLocalDateTimeOffset(
                local,
                timeZone,
                fallbackOffset,
                preferFallbackOffsetForAmbiguous: false,
                ref seenAmbiguous);

            if (hourTime <= currentTime)
            {
                if (hourly.PrecipitationProbability is not null
                    && i < hourly.PrecipitationProbability.Length
                    && hourly.PrecipitationProbability[i] is int precip
                    && (currentHourTimestamp is null || hourTime >= currentHourTimestamp.Value))
                {
                    currentHourTimestamp = hourTime;
                    currentHourRainChance = precip;
                }

                continue;
            }

            if (hours.Count >= HourForecastCount)
            {
                break;
            }

            if (i >= hourly.Temperature2m.Length || i >= hourly.WeatherCode.Length)
            {
                break;
            }

            if (hourly.Temperature2m[i] is not double temp || hourly.WeatherCode[i] is not int code)
            {
                continue;
            }

            var isNight = IsNight(hourTime, sunTimes, fallbackIsNight: null);
            hours.Add(new HourForecast(hourTime, temp, WeatherCodeMapper.ToSky(code), isNight));
        }

        return (hours, currentHourRainChance);
    }

    private static bool IsNight(
        DateTimeOffset instant,
        Dictionary<DateOnly, SunTimes> sunTimes,
        bool? fallbackIsNight)
    {
        var localDate = DateOnly.FromDateTime(instant.DateTime);
        if (sunTimes.TryGetValue(localDate, out var sun))
        {
            if (sun.Sunset > sun.Sunrise)
            {
                return instant < sun.Sunrise || instant >= sun.Sunset;
            }

            if (sun.Sunset < sun.Sunrise)
            {
                return instant >= sun.Sunset && instant < sun.Sunrise;
            }
        }

        return fallbackIsNight ?? false;
    }

    private static TimeZoneInfo? ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return null;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var tz))
        {
            return tz;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out var windowsId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out tz))
        {
            return tz;
        }

        return null;
    }

    private static DateTimeOffset ParseLocalTimestamp(
        string value,
        TimeZoneInfo? timeZone,
        TimeSpan fallbackOffset,
        bool preferFallbackOffsetForAmbiguous,
        Dictionary<DateTime, int>? seenAmbiguous)
    {
        var local = ParseLocalDateTime(value);
        return ResolveLocalDateTimeOffset(local, timeZone, fallbackOffset, preferFallbackOffsetForAmbiguous, ref seenAmbiguous);
    }

    private static DateTime ParseLocalDateTime(string value)
    {
        if (DateTime.TryParseExact(
            value,
            LocalDateTimeFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var local))
        {
            return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        }

        throw new FormatException("Unrecognised Open-Meteo local timestamp format.");
    }

    private static DateTimeOffset ResolveLocalDateTimeOffset(
        DateTime local,
        TimeZoneInfo? timeZone,
        TimeSpan fallbackOffset,
        bool preferFallbackOffsetForAmbiguous,
        ref Dictionary<DateTime, int>? seenAmbiguous)
    {
        if (timeZone is null)
        {
            return new DateTimeOffset(local, fallbackOffset);
        }

        if (timeZone.IsInvalidTime(local))
        {
            // Spring-forward gap: treat the skipped wall-clock time as pre-gap offset and shift into the real instant.
            var preGapOffset = timeZone.GetUtcOffset(local.AddHours(-1));
            var instant = new DateTimeOffset(local, preGapOffset);
            return TimeZoneInfo.ConvertTime(instant, timeZone);
        }

        if (timeZone.IsAmbiguousTime(local))
        {
            var offsets = timeZone.GetAmbiguousTimeOffsets(local);
            if (offsets.Length >= 2)
            {
                if (preferFallbackOffsetForAmbiguous)
                {
                    foreach (var candidate in offsets)
                    {
                        if (candidate == fallbackOffset)
                        {
                            return new DateTimeOffset(local, candidate);
                        }
                    }
                }

                seenAmbiguous ??= new Dictionary<DateTime, int>();
                seenAmbiguous.TryGetValue(local, out var occurrence);
                seenAmbiguous[local] = occurrence + 1;

                var dstOffset = offsets[0];
                var standardOffset = offsets[0];
                for (var i = 1; i < offsets.Length; i++)
                {
                    if (offsets[i] > dstOffset)
                    {
                        dstOffset = offsets[i];
                    }

                    if (offsets[i] < standardOffset)
                    {
                        standardOffset = offsets[i];
                    }
                }

                // First occurrence in chronological order is daylight saving time; subsequent is standard time.
                return new DateTimeOffset(local, occurrence == 0 ? dstOffset : standardOffset);
            }
        }

        return new DateTimeOffset(local, timeZone.GetUtcOffset(local));
    }

    private static DateTimeOffset ConvertInstantToZone(
        DateTimeOffset utcNow,
        TimeZoneInfo? timeZone,
        TimeSpan fallbackOffset)
    {
        return timeZone is not null
            ? TimeZoneInfo.ConvertTime(utcNow, timeZone)
            : utcNow.ToOffset(fallbackOffset);
    }

    private static bool TryGetString(string?[]? values, int index, out string result)
    {
        if (values is not null && index < values.Length && !string.IsNullOrWhiteSpace(values[index]))
        {
            result = values[index]!;
            return true;
        }

        result = string.Empty;
        return false;
    }
}
