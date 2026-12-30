using System.Text.Json;
using Lumen.Core;

namespace Lumen.Services.Storage;

/// <summary>Loads and saves <see cref="Settings"/> as one JSON file in a folder passed in.</summary>
public sealed class SettingsStore : ISettingsStore
{
    public const string FileName = "settings.json";

    private readonly string _folder;
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SettingsStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _path = Path.Combine(folder, FileName);
    }

    public async Task<Settings> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await LoadUnlockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(Settings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await SaveUnlockedAsync(SettingsFile.From(settings), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Settings> LoadUnlockedAsync(CancellationToken ct)
    {
        if (!File.Exists(_path))
            return new Settings();

        try
        {
            SettingsFile? loaded;
            // Closed before a damaged file is moved, because Windows will not move an open file.
            await using (var stream = new FileStream(
                _path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                loaded = await JsonSerializer.DeserializeAsync(
                    stream,
                    SettingsJsonContext.Default.SettingsFile,
                    ct).ConfigureAwait(false);
            }

            if (loaded is null)
            {
                KeepDamagedFileAside();
                return new Settings();
            }

            return loaded.ToSettings();
        }
        catch (JsonException)
        {
            KeepDamagedFileAside();
            return new Settings();
        }
    }

    private async Task SaveUnlockedAsync(SettingsFile settings, CancellationToken ct)
    {
        Directory.CreateDirectory(_folder);

        var tempPath = Path.Combine(_folder, $".{FileName}.{Guid.NewGuid():N}.tmp");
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
                    settings,
                    SettingsJsonContext.Default.SettingsFile,
                    ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(_path))
                File.Replace(tempPath, _path, destinationBackupFileName: null);
            else
                File.Move(tempPath, _path);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private void KeepDamagedFileAside()
    {
        if (!File.Exists(_path))
            return;

        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
        var aside = Path.Combine(_folder, $"settings.damaged-{stamp}.json");
        var n = 0;
        while (File.Exists(aside))
        {
            n++;
            aside = Path.Combine(_folder, $"settings.damaged-{stamp}-{n}.json");
        }

        File.Move(_path, aside);
        Log.Warning("Settings", "The settings file was damaged. It was set aside");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
