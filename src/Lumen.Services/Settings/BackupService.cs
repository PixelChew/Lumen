using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core;

namespace Lumen.Services.Storage;

/// <summary>
/// Exports and restores Lumen settings as a portable JSON backup file (.lumenbackup).
/// Secrets (passwords, tokens, API keys, emails) are never exported or touched.
/// </summary>
public sealed class BackupService(TimeProvider? time = null) : IBackupService
{
    public const string FileExtension = ".lumenbackup";
    public const int CurrentFormatVersion = 1;
    public const long MaxBackupBytes = 5 * 1024 * 1024;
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
            await WriteAtomicAsync(filePath, file, ct).ConfigureAwait(false);
            var preview = Summarize(file, settings);
            Log.Info("Backup", $"Backup saved ({preview.Summary})");
            return new BackupResult(true, $"Backup saved ({preview.Summary})", preview);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Warning("Backup", "Could not save backup", ex);
            return new BackupResult(false, "Could not save backup");
        }
    }

    public async Task<(BackupPreview? Preview, string? Error)> InspectAsync(string filePath, CancellationToken ct = default)
    {
        var (file, settings, error) = await ReadAndValidateAsync(filePath, ct).ConfigureAwait(false);
        if (error is not null || file is null || settings is null)
            return (null, error ?? "Could not read backup file");
        return (Summarize(file, settings), null);
    }

    public async Task<(Settings? Settings, BackupPreview? Preview, string? Error)> ImportAsync(
        string filePath,
        CancellationToken ct = default)
    {
        var (file, restored, error) = await ReadAndValidateAsync(filePath, ct).ConfigureAwait(false);
        if (error is not null || file is null || restored is null)
            return (null, null, error ?? "Could not read backup file");

        var preview = Summarize(file, restored);
        Log.Info("Backup", $"Backup restored ({preview.Summary})");
        return (restored, preview, null);
    }

    private async Task<(BackupFile? File, Settings? Settings, string? Error)> ReadAndValidateAsync(string filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (null, null, "Backup file not found");

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length == 0)
                return (null, null, "Backup file is empty");
            if (info.Length > MaxBackupBytes)
                return (null, null, "Backup file is too large");

            BackupFile? loaded;
            await using (var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                loaded = await JsonSerializer.DeserializeAsync(
                    stream,
                    BackupJsonContext.Default.BackupFile,
                    ct).ConfigureAwait(false);
            }

            if (loaded is null || !string.Equals(loaded.App, AppMarker, StringComparison.Ordinal))
                return (null, null, "Invalid backup file");

            if (loaded.FormatVersion <= 0 || loaded.FormatVersion > CurrentFormatVersion)
                return (null, null, "Backup requires a newer version of Lumen");

            if (loaded.Settings is null)
                return (null, null, "Invalid backup file");

            return (loaded, loaded.Settings.ToSettings(), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (JsonException)
        {
            return (null, null, "Invalid or corrupted backup file");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Log.Warning("Backup", "Could not read backup file", ex);
            return (null, null, "Could not read backup file");
        }
    }

    private static async Task WriteAtomicAsync(string filePath, BackupFile file, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(directory ?? ".", $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    file,
                    BackupJsonContext.Default.BackupFile,
                    ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(filePath))
                File.Replace(tempPath, filePath, destinationBackupFileName: null);
            else
                File.Move(tempPath, filePath);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static BackupPreview Summarize(BackupFile file, Settings settings)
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
            settings.PlaceName);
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
