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

        var (kept, leftOut) = LeaveOut(restored, await LightsOnAccountAsync(linked.Token).ConfigureAwait(false));
        // Nothing is changed when this is some other account's backup.
        if (restored.Lights.Count > 0 && kept.Lights.Count == 0)
            return new BackupResult(false, "None of the lights in this backup are on this account");

        // First, so the saved theme is there to be used.
        var failed = await backup.RestoreThemesAsync(filePath, linked.Token).ConfigureAwait(false);

        var done = new TaskCompletionSource();
        _ui.Post(() =>
        {
            ApplyRestoredSettings(kept);
            done.TrySetResult();
        });
        await done.Task.ConfigureAwait(false);
        await _saving.ConfigureAwait(false);
        if (preview?.ThemeCount > 0) await Themes.RefreshAsync(linked.Token).ConfigureAwait(false);
        var message = preview is null ? "Backup restored" : $"Backup restored ({(preview with
        {
            LightCount = kept.Lights.Count(l => !l.IsGroup), GroupCount = kept.Lights.Count(l => l.IsGroup),
        }).Summary})";
        if (leftOut.Count > 0) message += $". Not on this account, so left out: {string.Join(", ", leftOut)}";
        if (failed > 0) message += $". {failed} {(failed == 1 ? "theme" : "themes")} could not be restored";
        return new BackupResult(true, message, preview);
    }

    /// <summary>Null when the account cannot be asked, so nothing is left out.</summary>
    private async Task<HashSet<string>?> LightsOnAccountAsync(CancellationToken ct)
    {
        try
        {
            var bulbs = await _services.Bulbs.GetBulbsAsync(ct).ConfigureAwait(false);
            return bulbs.Count == 0 ? null : bulbs.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            Log.Warning("Backup", "Could not check which lights are on this account", e);
            return null;
        }
    }

    /// <summary>The settings without the bulbs the account does not have, and the names of what went.</summary>
    private static (Settings Kept, List<string> LeftOut) LeaveOut(Settings settings, HashSet<string>? onAccount)
    {
        var names = new List<string>();
        if (onAccount is null) return (settings, names);

        var lights = new List<Light>();
        foreach (var light in settings.Lights)
        {
            var here = light.BulbIds.Where(onAccount.Contains).ToList();
            if (here.Count == light.BulbIds.Count) lights.Add(light);
            else if (here.Count == 0) names.Add(light.Name);
            else
            {
                lights.Add(light with { BulbIds = here });
                names.AddRange(light.BulbIds.Where(id => !onAccount.Contains(id))
                    .Select(id => settings.BulbNames.TryGetValue(id, out var name) && name.Length > 0 ? $"{name} in {light.Name}" : $"a light in {light.Name}"));
            }
        }

        var routines = new List<Routine>();
        foreach (var routine in settings.Routines)
        {
            var here = routine.Bulbs.Where(b => onAccount.Contains(b.Key)).ToDictionary(StringComparer.Ordinal);
            if (here.Count == routine.Bulbs.Count) routines.Add(routine);
            else if (here.Count > 0) routines.Add(routine with { Bulbs = here });
            else names.Add($"the {routine.Name} routine");
        }

        var ids = lights.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        return (settings with
        {
            Lights = lights,
            Routines = routines,
            PinnedLightIds = [.. settings.PinnedLightIds.Where(ids.Contains)],
            BulbNames = settings.BulbNames.Where(b => onAccount.Contains(b.Key)).ToDictionary(StringComparer.Ordinal),
            Daylight = [.. settings.Daylight.Where(onAccount.Contains)],
        }, names);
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
