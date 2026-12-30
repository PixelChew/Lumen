namespace Lumen.Core;

/// <param name="Step">What is being done, in plain words.</param>
/// <param name="Percent">0 to 100. An estimate.</param>
/// <param name="IsClosing">The new version is ready, and Lumen is about to close and open again.</param>
public sealed record UpdateProgress(string Step, int Percent, bool IsClosing = false);

/// <summary>One line of the notes for a version.</summary>
public sealed record NewsLine(string Text, bool IsHeading);

/// <summary>Keeps Lumen up to date.</summary>
public interface IUpdates
{
    /// <summary>One line on how updates are going.</summary>
    string Status { get; }

    /// <summary>Null when no update is being made.</summary>
    UpdateProgress? Progress { get; }

    /// <summary>Looks for a new version now, without waiting for the next check.</summary>
    void CheckNow();

    /// <summary>On unless turned off. Off means nothing is downloaded or installed until Check now. Kept between restarts.</summary>
    bool IsAutomatic { get; set; }

    /// <summary>May be raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>This version has notes that have not been read yet.</summary>
    bool HasNews { get; }

    /// <summary>Gets this version's release notes from GitHub. Throws when they cannot be fetched.</summary>
    Task<IReadOnlyList<NewsLine>> NewsAsync(CancellationToken ct = default);

    /// <summary>The notes have been seen.</summary>
    void NewsRead();
}
