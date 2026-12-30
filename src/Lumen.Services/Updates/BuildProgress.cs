namespace Lumen.Services.Updates;

/// <summary>
/// Turns what the build prints into a step and a percentage. The build never says how far it is,
/// so each step has its own part of the bar, sized by how long it took on the Surface, and moves through it more and more slowly.
/// </summary>
public sealed class BuildProgress(TimeProvider? time = null)
{
    private sealed record Part(string Step, int From, int To, TimeSpan Usual);

    private static readonly Part[] Parts =
    [
        new("Getting the parts it needs", 3, 10, TimeSpan.FromSeconds(20)),
        new("Putting the new version together", 10, 60, TimeSpan.FromSeconds(80)),
        new("Making it fast on this device", 60, 98, TimeSpan.FromSeconds(60)),
    ];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private int _part;
    private long _since = (time ?? TimeProvider.System).GetTimestamp();

    public string Step
    {
        get { lock (_gate) return Parts[_part].Step; }
    }

    public int Percent
    {
        get
        {
            lock (_gate)
            {
                var part = Parts[_part];
                // Reaches about 86% of its part in the usual time, and never quite the end.
                var done = 1 - Math.Exp(-2 * (_time.GetElapsedTime(_since) / part.Usual));
                return part.From + (int)((part.To - part.From) * done);
            }
        }
    }

    public void Read(string line)
    {
        lock (_gate)
        {
            var next = line.Contains("Generating native code", StringComparison.Ordinal) ? 2
                : line.Contains(" -> ", StringComparison.Ordinal) ? 1
                : 0;
            if (next <= _part) return;
            (_part, _since) = (next, _time.GetTimestamp());
        }
    }
}
