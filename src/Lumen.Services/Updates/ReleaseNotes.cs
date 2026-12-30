using Lumen.Core;

namespace Lumen.Services.Updates;

/// <summary>Reads the notes of a release. Headings start with ### and each change starts with -.</summary>
public static class ReleaseNotes
{
    public static IReadOnlyList<NewsLine> Read(string notes)
    {
        var lines = new List<NewsLine>();
        foreach (var raw in notes.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("### ", StringComparison.Ordinal)) lines.Add(new(line[4..], IsHeading: true));
            else if (line.StartsWith("- ", StringComparison.Ordinal)) lines.Add(new(line[2..], IsHeading: false));
        }
        return lines;
    }
}
