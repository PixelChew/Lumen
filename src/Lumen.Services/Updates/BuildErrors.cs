namespace Lumen.Services.Updates;

/// <summary>Picks the errors out of what the build prints, for the activity log. Each one is kept once.</summary>
public sealed class BuildErrors
{
    private const int Most = 50;
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get { lock (_gate) return [.. _lines]; }
    }

    public void Read(string line)
    {
        if (!line.Contains(": error ", StringComparison.Ordinal) && !line.Contains(" error : ", StringComparison.Ordinal)) return;
        // The project named at the end and the folders in front only make the line long.
        var text = line.Trim();
        var project = text.LastIndexOf(" [", StringComparison.Ordinal);
        if (project > 0 && text.EndsWith(']')) text = text[..project];
        var source = text.IndexOf("\\src\\", StringComparison.Ordinal);
        if (source >= 0 && source < text.IndexOf("error", StringComparison.Ordinal)) text = text[(source + 1)..];
        lock (_gate)
        {
            if (_lines.Count < Most && !_lines.Contains(text)) _lines.Add(text);
        }
    }
}
