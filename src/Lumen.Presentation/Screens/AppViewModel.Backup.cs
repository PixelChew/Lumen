using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

public sealed partial class AppViewModel
{
    public bool HasBackup => _services.Backup is not null;

    /// <summary>Saves the current setup to a backup file. Secrets are never included.</summary>
    public async Task<BackupResult> ExportBackupAsync(string filePath, string appVersion, CancellationToken ct = default)
    {
        if (_services.Backup is not { } backup)
            return new BackupResult(false, "Backup unavailable");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, ct);
        return await backup.ExportAsync(filePath, _settings, appVersion, linked.Token).ConfigureAwait(false);
    }

    /// <summary>Reads and checks a backup file before restoring it.</summary>
    public async Task<(BackupPreview? Preview, string? Error)> InspectBackupAsync(string filePath, CancellationToken ct = default)
    {
        if (_services.Backup is not { } backup)
            return (null, "Backup unavailable");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, ct);
        return await backup.InspectAsync(filePath, linked.Token).ConfigureAwait(false);
    }

    /// <summary>Restores settings from a backup file, updates the running screens, and saves to disk.</summary>
    public async Task<BackupResult> RestoreBackupAsync(string filePath, CancellationToken ct = default)
    {
        if (_services.Backup is not { } backup)
            return new BackupResult(false, "Backup unavailable");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, ct);
        var (restored, preview, error) = await backup.ImportAsync(filePath, linked.Token).ConfigureAwait(false);
        if (error is not null || restored is null)
            return new BackupResult(false, error ?? "Couldn't restore backup");

        var done = new TaskCompletionSource();
        _ui.Post(() =>
        {
            ApplyRestoredSettings(restored);
            done.TrySetResult();
        });
        await done.Task.ConfigureAwait(false);
        await _saving.ConfigureAwait(false);
        return new BackupResult(true, preview is null ? "Backup restored" : $"Backup restored ({preview.Summary})", preview);
    }

    private void ApplyRestoredSettings(Settings restored)
    {
        var oldPlace = (_settings.Latitude, _settings.Longitude);
        var oldSpeaker = _settings.SpeakerId;

        // A time that has already passed must not run because a backup was put back.
        _settings = restored with { Routines = [.. restored.Routines.Select(r => r with { Schedule = r.Schedule is { } s ? FromNow(s) : null })] };
        _runs.Clear();
        Room.SetColours(Palette.From(restored.Colours));
        Movies.LoadServices(restored.StreamingServices);
        _lights.UseFollowing(restored.Daylight);
        // Made again, because a tile keeps the colours and bulb names it was made with.
        _tiles = [];
        BuildTiles(restored.Lights);
        ArrangeScreens();
        RefreshLights();
        RaiseSettings();
        Save();
        _ = Themes.ApplySavedAsync(restored.ThemeId, _stop.Token);
        // Lights that were not here before have not been read yet.
        if (restored.Lights.Count > 0) _ = LoadLightsAsync();

        if (oldPlace != (restored.Latitude, restored.Longitude))
        {
            _weather = null;
            _nextWeather = DateTimeOffset.MinValue;
            if (restored is { Latitude: { } lat, Longitude: { } lon })
                _ = FetchWeatherAsync(lat, lon);
        }

        if (!string.Equals(oldSpeaker, restored.SpeakerId, StringComparison.Ordinal)
            && restored.SpeakerId is { Length: > 0 } speakerId)
        {
            _ = ConnectMusicAsync(speakerId);
        }
        Tick();
    }
}
