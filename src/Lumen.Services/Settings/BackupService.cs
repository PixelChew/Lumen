using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Services.Storage;

/// <summary>
/// Exports and restores Lumen settings and imported themes as a portable backup file (.lumenbackup).
/// The file is a zip with the settings as JSON and one .lumenskin per theme. Older files are the JSON alone.
/// Secrets (passwords, tokens, API keys, emails) are never exported or touched.
/// </summary>
public sealed class BackupService(TimeProvider? time = null, IThemeStore? themes = null) : IBackupService
{
    public const string FileExtension = ".lumenbackup";
    public const int CurrentFormatVersion = 2;
    public const long MaxBackupBytes = 500L * 1024 * 1024;
    public const long MaxSettingsBytes = 5 * 1024 * 1024;
    // A theme is at most 25 MB unpacked, so its package is never much more.
    private const long MaxThemePackageBytes = ThemePackage.MaxTotalBytes + 1024 * 1024;
    private const string SettingsEntry = "backup.json";
    private const string ThemeFolder = "themes/";
    private const string AppMarker = "Lumen";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<BackupResult> ExportAsync(string filePath, Settings settings, string appVersion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(filePath))
            return new BackupResult(false, "Select a location to save the backup");

        var createdAt = _time.GetUtcNow();
        var file = new BackupFile
        {
            App = AppMarker,
            FormatVersion = CurrentFormatVersion,
            CreatedAt = createdAt,
            AppVersion = string.IsNullOrWhiteSpace(appVersion) ? "1.1.1" : appVersion,
            Settings = SettingsFile.From(settings),
        };

        try
        {
            var (saved, missed) = await WriteAtomicAsync(filePath, file, ct).ConfigureAwait(false);
            var preview = Summarize(file, settings, saved);
            Log.Info("Backup", $"Backup saved ({preview.Summary})");
            var message = $"Backup saved ({preview.Summary})";
            if (missed.Count > 0) message += $". Not included: {string.Join(", ", missed)}";
            return new BackupResult(true, message, preview);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidDataException)
        {
            Log.Warning("Backup", "Could not save backup", ex);
            return new BackupResult(false, "Could not save backup");
        }
    }

    public async Task<(BackupPreview? Preview, string? Error)> InspectAsync(string filePath, CancellationToken ct = default)
    {
        var (file, settings, themeCount, error) = await ReadAndValidateAsync(filePath, ct).ConfigureAwait(false);
        if (error is not null || file is null || settings is null)
            return (null, error ?? "Could not read backup file");
        return (Summarize(file, settings, themeCount), null);
    }

    public async Task<(Settings? Settings, BackupPreview? Preview, string? Error)> ImportAsync(
        string filePath,
        CancellationToken ct = default)
    {
        var (file, restored, themeCount, error) = await ReadAndValidateAsync(filePath, ct).ConfigureAwait(false);
        if (error is not null || file is null || restored is null)
            return (null, null, error ?? "Could not read backup file");

        var preview = Summarize(file, restored, themeCount);
        Log.Info("Backup", $"Backup read ({preview.Summary})");
        return (restored, preview, null);
    }

    public async Task<int> RestoreThemesAsync(string filePath, CancellationToken ct = default)
    {
        var failed = 0;
        try
        {
            await using var stream = OpenRead(filePath);
            if (!IsZip(stream)) return 0;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in ThemeEntries(archive))
            {
                try
                {
                    using var package = await ReadEntryAsync(entry, MaxThemePackageBytes, ct).ConfigureAwait(false);
                    // The same checks as an imported .lumenskin. A theme with the same id is replaced.
                    if (themes is null || package is null || !(await themes.ImportPackageAsync(package, entry.Name, ct).ConfigureAwait(false)).Succeeded)
                        failed++;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
                {
                    Log.Warning("Backup", "Could not restore a theme", ex);
                    failed++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            Log.Warning("Backup", "Could not restore themes", ex);
            failed++;
        }

        return failed;
    }

    private async Task<(BackupFile? File, Settings? Settings, int Themes, string? Error)> ReadAndValidateAsync(string filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (null, null, 0, "Backup file not found");

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length == 0)
                return (null, null, 0, "Backup file is empty");
            if (info.Length > MaxBackupBytes)
                return (null, null, 0, "Backup file is too large");

            BackupFile? loaded;
            var themeCount = 0;
            await using (var stream = OpenRead(filePath))
            {
                if (IsZip(stream))
                {
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    if (archive.GetEntry(SettingsEntry) is not { } entry)
                        return (null, null, 0, "Invalid backup file");
                    using var json = await ReadEntryAsync(entry, MaxSettingsBytes, ct).ConfigureAwait(false);
                    if (json is null)
                        return (null, null, 0, "Backup file is too large");
                    loaded = await JsonSerializer.DeserializeAsync(json, BackupJsonContext.Default.BackupFile, ct).ConfigureAwait(false);
                    themeCount = ThemeEntries(archive).Count();
                }
                else
                {
                    if (info.Length > MaxSettingsBytes)
                        return (null, null, 0, "Backup file is too large");
                    loaded = await JsonSerializer.DeserializeAsync(stream, BackupJsonContext.Default.BackupFile, ct).ConfigureAwait(false);
                }
            }

            if (loaded is null || !string.Equals(loaded.App, AppMarker, StringComparison.Ordinal))
                return (null, null, 0, "Invalid backup file");

            if (loaded.FormatVersion <= 0 || loaded.FormatVersion > CurrentFormatVersion)
                return (null, null, 0, "Backup requires a newer version of Lumen");

            if (loaded.Settings is null)
                return (null, null, 0, "Invalid backup file");

            return (loaded, loaded.Settings.ToSettings(), themeCount, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            return (null, null, 0, "Invalid or corrupted backup file");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Warning("Backup", "Could not read backup file", ex);
            return (null, null, 0, "Could not read backup file");
        }
    }

    private static FileStream OpenRead(string filePath) =>
        new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, FileOptions.Asynchronous);

    private static bool IsZip(Stream stream)
    {
        var isZip = stream.ReadByte() == 'P' && stream.ReadByte() == 'K';
        stream.Position = 0;
        return isZip;
    }

    // Entries are only ever read into memory and never written out by their names.
    private static IEnumerable<ZipArchiveEntry> ThemeEntries(ZipArchive archive) => archive.Entries.Where(e =>
        e.FullName == ThemeFolder + e.Name && e.Name.EndsWith(ThemePackage.FileExtension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Null when the entry unpacks to more than the limit, whatever its header says.</summary>
    private static async Task<MemoryStream?> ReadEntryAsync(ZipArchiveEntry entry, long limit, CancellationToken ct)
    {
        var copy = new MemoryStream();
        await using var source = entry.Open();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (copy.Length + read > limit) return null;
            copy.Write(buffer, 0, read);
        }

        copy.Position = 0;
        return copy;
    }

    private async Task<(int Themes, List<string> Missed)> WriteAtomicAsync(string filePath, BackupFile file, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(directory ?? ".", $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        var saved = 0;
        var missed = new List<string>();
        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await using (var json = archive.CreateEntry(SettingsEntry).Open())
                    {
                        await JsonSerializer.SerializeAsync(json, file, BackupJsonContext.Default.BackupFile, ct).ConfigureAwait(false);
                    }

                    var listed = themes is null ? [] : await themes.ListAsync(ct).ConfigureAwait(false);
                    foreach (var theme in listed.Where(t => BuiltInThemes.Find(t.Id) is null))
                    {
                        if (await AddThemeAsync(archive, theme.Id, ct).ConfigureAwait(false)) saved++;
                        else missed.Add(theme.Name);
                    }
                }

                await stream.FlushAsync(ct).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
                if (stream.Length > MaxBackupBytes)
                    throw new IOException("The backup is larger than the limit");
            }

            if (File.Exists(filePath))
                File.Replace(tempPath, filePath, destinationBackupFileName: null);
            else
                File.Move(tempPath, filePath);
            return (saved, missed);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private async Task<bool> AddThemeAsync(ZipArchive archive, string id, CancellationToken ct)
    {
        var package = Path.Combine(Path.GetTempPath(), $"lumen-backup-{Guid.NewGuid():N}{ThemePackage.FileExtension}");
        try
        {
            await themes!.ExportPackageAsync(id, package, ct).ConfigureAwait(false);
            // Already compressed.
            var entry = archive.CreateEntry(ThemeFolder + id + ThemePackage.FileExtension, CompressionLevel.NoCompression);
            await using var source = OpenRead(package);
            await using var target = entry.Open();
            await source.CopyToAsync(target, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warning("Backup", $"Could not add theme '{id}'", ex);
            return false;
        }
        finally
        {
            TryDelete(package);
        }
    }

    private static BackupPreview Summarize(BackupFile file, Settings settings, int themeCount)
    {
        var groups = settings.Lights.Count(l => l.IsGroup);
        var singleLights = settings.Lights.Count - groups;
        return new BackupPreview(
            file.FormatVersion,
            file.CreatedAt,
            file.AppVersion ?? "",
            singleLights,
            groups,
            settings.Colours.Count,
            settings.PlaceName) { ThemeCount = themeCount };
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class BackupFile
{
    public string? App { get; set; }
    public int FormatVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? AppVersion { get; set; }
    public SettingsFile? Settings { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(BackupFile))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;
