using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Lumen.Core;

namespace Lumen.Services.Logging;

/// <summary>
/// Keeps the log in one plain text file a day. Writing is done in the background in batches,
/// and a disk that cannot be written to is ignored.
/// </summary>
public sealed class LogFile : ILogReader, IDisposable
{
    public const int DaysKept = 7;
    private const string TimeFormat = "HH:mm:ss.fff";
    private const string DayFormat = "yyyy-MM-dd";
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(2);
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    private readonly Channel<LogEntry> _queue;
    private readonly SemaphoreSlim _hurry = new(0);
    private readonly Lock _files = new();
    private readonly TimeProvider _time;
    private readonly long _maxBytes;
    private readonly TimeSpan _batch;
    private readonly Task _writer;
    private DateOnly _cleaned;
    private int _disposed;

    /// <param name="batch">How long entries wait to be written together. Errors are not made to wait.</param>
    public LogFile(string folder, TimeProvider? time = null, long maxBytes = 2 * 1024 * 1024, TimeSpan? batch = null, int capacity = 2000)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
        _time = time ?? TimeProvider.System;
        _maxBytes = maxBytes;
        _batch = batch ?? TimeSpan.FromSeconds(5);
        _queue = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.DropOldest });
        _writer = Task.Run(RunAsync);
    }

    public string Folder { get; }

    public static string FileName(DateOnly day) => $"lumen-{day.ToString(DayFormat, CultureInfo.InvariantCulture)}.log";

    /// <summary>Returns at once.</summary>
    public void Write(LogEntry entry)
    {
        if (!_queue.Writer.TryWrite(entry)) return;
        if (entry.Level == LogLevel.Error) _hurry.Release();
    }

    /// <summary>Writes what is waiting now, on this thread. For when Lumen is about to stop.</summary>
    public void Flush() => WritePending();

    public Task<IReadOnlyList<LogEntry>> ReadAsync(int count, bool problemsOnly = false, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<LogEntry>>(() => Read(count, problemsOnly, ct), ct);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _queue.Writer.TryComplete();
        _hurry.Release();
        try { _writer.Wait(CloseLimit); }
        catch (AggregateException) { /* Leaving anyway. */ }
    }

    private async Task RunAsync()
    {
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            await _hurry.WaitAsync(_batch).ConfigureAwait(false);
            WritePending();
        }
    }

    private void WritePending()
    {
        lock (_files)
        {
            var text = new StringBuilder();
            DateOnly day = default;
            while (_queue.Reader.TryRead(out var entry))
            {
                try
                {
                    var on = DateOnly.FromDateTime(entry.Time);
                    if (on != day && text.Length > 0)
                    {
                        Append(day, text.ToString());
                        text.Clear();
                    }
                    day = on;
                    text.Append(Line(entry));
                }
                catch (Exception) { /* One entry that cannot be written is left out. */ }
            }
            if (text.Length > 0) Append(day, text.ToString());
        }
    }

    private static string Line(LogEntry e) =>
        $"{e.Time.ToString(TimeFormat, CultureInfo.InvariantCulture)}  {e.Level}  {OneLine(e.Area)}  {OneLine(e.Message)}\n";

    private static string OneLine(string text)
    {
        var clean = Redactor.Clean(text.Length > 8000 ? text[..8000] : text).ReplaceLineEndings(" ");
        while (clean.Contains("  ", StringComparison.Ordinal)) clean = clean.Replace("  ", " ", StringComparison.Ordinal);
        return clean.Trim();
    }

    private void Append(DateOnly day, string text)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var bytes = Utf8.GetBytes(text);
            using var file = new FileStream(Path.Combine(Folder, FileName(day)), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
            if (file.Length + bytes.Length <= _maxBytes)
            {
                file.Seek(0, SeekOrigin.End);
                file.Write(bytes);
            }
            else
            {
                // Full. The oldest quarter or more makes way, on a whole line.
                var all = new byte[file.Length + bytes.Length];
                file.ReadExactly(all, 0, (int)file.Length);
                bytes.CopyTo(all, (int)file.Length);
                var from = (int)Math.Max(0, all.Length - _maxBytes * 3 / 4);
                var line = Array.IndexOf(all, (byte)'\n', Math.Max(0, from - 1));
                from = line < 0 ? all.Length : line + 1;
                file.SetLength(0);
                file.Seek(0, SeekOrigin.Begin);
                file.Write(all, from, all.Length - from);
            }
        }
        catch (Exception) { /* A full or locked disk must not stop Lumen. */ }
        CleanUp();
    }

    private void CleanUp()
    {
        var today = Today();
        if (_cleaned == today) return;
        _cleaned = today;
        foreach (var (day, path) in Days())
        {
            if (day > today.AddDays(-DaysKept)) continue;
            try { File.Delete(path); }
            catch (Exception) { /* Tried again tomorrow. */ }
        }
    }

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    /// <summary>The log files, newest first. Other files in the folder are left alone.</summary>
    private List<(DateOnly Day, string Path)> Days()
    {
        var days = new List<(DateOnly Day, string Path)>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(Folder, "lumen-*.log"))
            {
                var name = Path.GetFileName(path);
                if (name.Length == 20 && DateOnly.TryParseExact(name.AsSpan(6, 10), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                {
                    days.Add((day, path));
                }
            }
        }
        catch (Exception) { /* No folder yet, or it cannot be read. */ }
        days.Sort((a, b) => b.Day.CompareTo(a.Day));
        return days;
    }

    private List<LogEntry> Read(int count, bool problemsOnly, CancellationToken ct)
    {
        WritePending();
        var found = new List<LogEntry>();
        lock (_files)
        {
            var oldest = Today().AddDays(1 - DaysKept);
            foreach (var (day, path) in Days())
            {
                if (day < oldest || found.Count >= count) break;
                ct.ThrowIfCancellationRequested();
                var lines = Lines(path);
                for (var i = lines.Count - 1; i >= 0 && found.Count < count; i--)
                {
                    if (Parse(day, lines[i]) is { } entry && (!problemsOnly || entry.Level != LogLevel.Info)) found.Add(entry);
                }
            }
        }
        return found;
    }

    private static List<string> Lines(string path)
    {
        var lines = new List<string>();
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file, Utf8);
            while (reader.ReadLine() is { } line) lines.Add(line);
        }
        catch (Exception) { /* Shows what could be read. */ }
        return lines;
    }

    private static LogEntry? Parse(DateOnly day, string line)
    {
        var parts = line.Split("  ", 4);
        return parts.Length == 4
            && TimeOnly.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            && Enum.TryParse<LogLevel>(parts[1], out var level)
            ? new LogEntry(day.ToDateTime(time), level, parts[2], parts[3])
            : null;
    }
}
