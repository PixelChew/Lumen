namespace Lumen.Core;

public enum LogLevel { Info, Warning, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Area, string Message);

/// <summary>Reads back what has been logged.</summary>
public interface ILogReader
{
    /// <summary>Where the log files are.</summary>
    string Folder { get; }

    /// <summary>The newest entries first. Never throws.</summary>
    Task<IReadOnlyList<LogEntry>> ReadAsync(int count, bool problemsOnly = false, CancellationToken ct = default);
}

/// <summary>
/// The activity log. Does nothing until a sink is set. Safe from any thread, and never throws.
/// Never pass a password, token, key, email, location, network name, address or message contents.
/// </summary>
public static class Log
{
    private static volatile Action<LogEntry>? _sink;

    /// <summary>Takes each entry. It must not block.</summary>
    public static Action<LogEntry>? Sink
    {
        get => _sink;
        set => _sink = value;
    }

    public static void Info(string area, string message, Exception? e = null) => Write(LogLevel.Info, area, message, e);
    public static void Warning(string area, string message, Exception? e = null) => Write(LogLevel.Warning, area, message, e);
    public static void Error(string area, string message, Exception? e = null) => Write(LogLevel.Error, area, message, e);

    /// <summary>How a bulb is named in the log: the last four characters of its id.</summary>
    public static string Bulb(string? id) => "bulb " + (id is { Length: > 4 } ? id[^4..] : id);

    private static void Write(LogLevel level, string area, string message, Exception? e)
    {
        if (_sink is not { } sink) return;
        try
        {
            if (e is not null) message = $"{message} ({Describe(e)})";
            // Where an error happened, which the message alone does not say.
            if (level == LogLevel.Error && e?.StackTrace is { } trace) message = $"{message} {trace.Trim()}";
            sink(new LogEntry(DateTime.Now, level, area, message));
        }
        catch (Exception) { /* Logging must never break anything. */ }
    }

    /// <summary>The type and message of an exception and of what caused it.</summary>
    private static string Describe(Exception e)
    {
        var parts = new List<string>();
        for (var next = e; next is not null && parts.Count < 4; next = next.InnerException)
        {
            parts.Add($"{next.GetType().Name}: {next.Message}");
        }
        return string.Join(" > ", parts);
    }
}
