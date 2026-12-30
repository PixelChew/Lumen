namespace Lumen.Core;

/// <param name="Step">What is being done, in plain words.</param>
/// <param name="Percent">0 to 100. An estimate, because the build does not say how far it is.</param>
/// <param name="IsClosing">The new version is ready, and Lumen is about to close and open again.</param>
public sealed record UpdateProgress(string Step, int Percent, bool IsClosing = false);

/// <summary>One line of the notes for a version.</summary>
public sealed record NewsLine(string Text, bool IsHeading);

/// <summary>Keeps Lumen up to date by building new versions on this device.</summary>
public interface IUpdates
{
    /// <summary>One line on how updates are going.</summary>
    string Status { get; }

    /// <summary>Null when no update is being made.</summary>
    UpdateProgress? Progress { get; }

    /// <summary>Looks for a new version now, without waiting for the next check.</summary>
    void CheckNow();

    /// <summary>A key is only needed to send suggestions.</summary>
    bool HasKey { get; }

    /// <summary>May be raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Tries a GitHub key and keeps it if it works. Returns what went wrong, or null.</summary>
    Task<string?> UseKeyAsync(string key, CancellationToken ct = default);

    /// <summary>This version has notes that have not been read yet.</summary>
    bool HasNews { get; }

    /// <summary>Gets this version's release notes from GitHub. Throws when they cannot be fetched.</summary>
    Task<IReadOnlyList<NewsLine>> NewsAsync(CancellationToken ct = default);

    /// <summary>The notes have been seen.</summary>
    void NewsRead();

    /// <summary>Adds an idea for a new feature to the Lumen repo. Returns what went wrong, or null.</summary>
    Task<string?> SuggestAsync(string heading, string body, CancellationToken ct = default);

    /// <summary>Forgets the key.</summary>
    void RemoveKey();
}
