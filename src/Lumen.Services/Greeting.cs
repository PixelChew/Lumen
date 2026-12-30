namespace Lumen.Services;

/// <summary>Produces the Home screen greeting from a local time.</summary>
public static class Greeting
{
    public static string ForTime(TimeOnly localTime) => localTime.Hour switch
    {
        >= 5 and < 12 => "Good morning",
        >= 12 and < 18 => "Good afternoon",
        _ => "Good evening",
    };

    public static string ForTime(DateTime localTime) => ForTime(TimeOnly.FromDateTime(localTime));

    public static string ForTime(DateTimeOffset localTime) => ForTime(TimeOnly.FromDateTime(localTime.DateTime));
}
