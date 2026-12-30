namespace Lumen.Core;

/// <summary>Summary of what is inside a Lumen backup file, shown before restoring.</summary>
public sealed record BackupPreview(
    int FormatVersion,
    DateTimeOffset CreatedAt,
    string AppVersion,
    int LightCount,
    int GroupCount,
    int ColourCount,
    string? PlaceName)
{
    public int ThemeCount { get; init; }

    public string Summary
    {
        get
        {
            var parts = new List<string>(4)
            {
                $"{LightCount} {(LightCount == 1 ? "light" : "lights")}",
            };
            if (GroupCount > 0) parts.Add($"{GroupCount} {(GroupCount == 1 ? "group" : "groups")}");
            if (!string.IsNullOrWhiteSpace(PlaceName)) parts.Add(PlaceName);
            if (ThemeCount > 0) parts.Add($"{ThemeCount} {(ThemeCount == 1 ? "theme" : "themes")}");
            return string.Join(", ", parts);
        }
    }
}

/// <summary>Outcome of saving or restoring a backup.</summary>
public sealed record BackupResult(bool Succeeded, string Message, BackupPreview? Preview = null);

/// <summary>Exports and restores Lumen settings as a portable backup file. Never includes passwords, keys or tokens.</summary>
public interface IBackupService
{
    /// <summary>Saves settings and imported themes to <paramref name="filePath"/> as a Lumen backup file.</summary>
    Task<BackupResult> ExportAsync(string filePath, Settings settings, string appVersion, CancellationToken ct = default);

    /// <summary>Reads and validates a backup file without changing current settings.</summary>
    Task<(BackupPreview? Preview, string? Error)> InspectAsync(string filePath, CancellationToken ct = default);

    /// <summary>Validates <paramref name="filePath"/> and returns the restored settings. Changes nothing.</summary>
    Task<(Settings? Settings, BackupPreview? Preview, string? Error)> ImportAsync(
        string filePath,
        CancellationToken ct = default);

    /// <summary>Installs the themes in the file, replacing any with the same id. Returns how many failed.</summary>
    Task<int> RestoreThemesAsync(string filePath, CancellationToken ct = default);
}
