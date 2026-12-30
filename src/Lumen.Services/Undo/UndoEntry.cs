using Lumen.Core;

namespace Lumen.Services.Undo;

/// <summary>The state of every affected bulb before and after one light change.</summary>
public sealed record UndoEntry
{
    public UndoEntry(
        IReadOnlyDictionary<string, LightState> before,
        IReadOnlyDictionary<string, LightState> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        Before = Copy(before);
        After = Copy(after);
    }

    public IReadOnlyDictionary<string, LightState> Before { get; }
    public IReadOnlyDictionary<string, LightState> After { get; }

    private static IReadOnlyDictionary<string, LightState> Copy(IReadOnlyDictionary<string, LightState> source)
    {
        var copy = new Dictionary<string, LightState>(source.Count, StringComparer.Ordinal);
        foreach (var pair in source)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(pair.Key);
            ArgumentNullException.ThrowIfNull(pair.Value);
            copy[pair.Key] = pair.Value;
        }

        return copy;
    }
}
