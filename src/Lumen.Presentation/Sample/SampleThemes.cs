using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Presentation.Sample;

/// <summary>Built-in themes plus an optional sample .lumenskin file or theme folder.</summary>
public sealed class SampleThemes : IThemeStore
{
    private readonly string? _themePathOrId;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, LoadedTheme> _custom = new(StringComparer.OrdinalIgnoreCase);
    private LoadedTheme? _initialCustom;
    private bool _initialChecked;

    public SampleThemes(string? themePathOrId = null)
    {
        _themePathOrId = string.IsNullOrWhiteSpace(themePathOrId) ? null : themePathOrId.Trim();
    }

    public async Task<IReadOnlyList<ThemeSummary>> ListAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureInitialLoadedAsync(ct).ConfigureAwait(false);
            var list = new List<ThemeSummary>(BuiltInThemes.All.Count + _custom.Count + 1);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var builtIn in BuiltInThemes.All)
            {
                list.Add(BuiltInThemes.Summarize(builtIn));
                seen.Add(builtIn.Id);
            }

            if (_initialCustom is not null && seen.Add(_initialCustom.Theme.Id))
                list.Add(BuiltInThemes.Summarize(_initialCustom.Theme, _initialCustom.RootFolder));

            foreach (var item in _custom.Values.OrderBy(t => t.Theme.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (seen.Add(item.Theme.Id))
                    list.Add(BuiltInThemes.Summarize(item.Theme, item.RootFolder));
            }

            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LoadedTheme> LoadAsync(string? id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureInitialLoadedAsync(ct).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(id))
                return new LoadedTheme(BuiltInThemes.Default, null, []);

            var trimmed = id.Trim();
            if (_initialCustom is not null &&
                (string.Equals(trimmed, _initialCustom.Theme.Id, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(trimmed, _themePathOrId, StringComparison.OrdinalIgnoreCase)))
            {
                return _initialCustom;
            }

            if (_custom.TryGetValue(trimmed, out var imported))
                return imported;

            if (BuiltInThemes.Find(trimmed) is { } builtIn)
                return new LoadedTheme(builtIn, null, []);

            // Also support direct path loading in sample mode if a new path is requested.
            if (IsExistingThemePath(trimmed))
            {
                var loaded = await ThemePackage.LoadFromPathAsync(trimmed, ct).ConfigureAwait(false);
                if (loaded is not null)
                {
                    if (BuiltInThemes.Find(loaded.Theme.Id) is null)
                        _custom[loaded.Theme.Id] = loaded;
                    return loaded;
                }
            }

            return new LoadedTheme(BuiltInThemes.Default, null,
                [new ThemeValidationIssue(ThemeIssueSeverity.Warning, "theme", "The saved theme could not be found. Using Default instead")]);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ThemeImportResult> ImportPackageAsync(string packagePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(packagePath) || !IsExistingThemePath(packagePath))
        {
            const string msg = "Could not find that theme file";
            return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var loaded = await ThemePackage.LoadFromPathAsync(packagePath, ct).ConfigureAwait(false);
            if (loaded is null)
            {
                const string msg = "Could not read that theme file";
                return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
            }

            if (BuiltInThemes.Find(loaded.Theme.Id) is not null)
            {
                CleanupTempRoot(loaded.RootFolder);
                const string msg = "That theme ID is already used by a built-in theme. Pick a different id in theme.json";
                return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "id", msg)]);
            }

            if (_custom.TryGetValue(loaded.Theme.Id, out var previous))
                CleanupTempRoot(previous.RootFolder);
            _custom[loaded.Theme.Id] = loaded;
            var summary = BuiltInThemes.Summarize(loaded.Theme, loaded.RootFolder);
            return new ThemeImportResult(true, summary, $"Imported {loaded.Theme.Name}", loaded.Issues);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ThemeImportResult> ImportPackageAsync(Stream packageStream, string? sourceName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var tempDir = Path.Combine(Path.GetTempPath(), $"lumen-sample-theme-{Guid.NewGuid():N}");
        try
        {
            var extraction = await ThemePackage.ExtractToStagingAsync(packageStream, tempDir, ct).ConfigureAwait(false);
            if (!extraction.Succeeded || extraction.Theme is null)
            {
                TryDeleteDirectory(tempDir);
                return new ThemeImportResult(false, null, extraction.Message, extraction.Issues);
            }

            if (BuiltInThemes.Find(extraction.Theme.Id) is not null)
            {
                TryDeleteDirectory(tempDir);
                const string msg = "That theme ID is already used by a built-in theme. Pick a different id in theme.json";
                return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "id", msg)]);
            }

            var loaded = new LoadedTheme(extraction.Theme, tempDir, extraction.Issues);
            if (_custom.TryGetValue(loaded.Theme.Id, out var previous))
                CleanupTempRoot(previous.RootFolder);
            _custom[loaded.Theme.Id] = loaded;
            var summary = BuiltInThemes.Summarize(loaded.Theme, loaded.RootFolder);
            return new ThemeImportResult(true, summary, $"Imported {loaded.Theme.Name}", loaded.Issues);
        }
        catch (OperationCanceledException)
        {
            TryDeleteDirectory(tempDir);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(tempDir);
            Log.Warning("Theming", "Could not import sample theme stream", ex);
            const string msg = "Could not import that theme file";
            return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ExportPackageAsync(string id, string destinationPath, CancellationToken ct = default)
    {
        if (BuiltInThemes.Find(id) is { } builtIn)
        {
            await ThemePackage.PackManifestAsync(ThemeFileDto.FromResolved(builtIn), destinationPath, ct).ConfigureAwait(false);
            return;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        string? folder = null;
        try
        {
            if (_initialCustom is not null && string.Equals(_initialCustom.Theme.Id, id, StringComparison.OrdinalIgnoreCase))
                folder = _initialCustom.RootFolder;
            else if (_custom.TryGetValue(id, out var found))
                folder = found.RootFolder;
        }
        finally
        {
            _gate.Release();
        }

        if (string.IsNullOrWhiteSpace(folder))
            throw new FileNotFoundException($"Theme '{id}' was not found.");

        await ThemePackage.PackFolderAsync(folder, destinationPath, ct).ConfigureAwait(false);
    }

    public Task ExportStarterPackageAsync(string destinationPath, CancellationToken ct = default) =>
        ThemePackage.PackManifestAsync(ThemeFileDto.CreateStarterDto(), destinationPath, ct);

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id) || BuiltInThemes.Find(id) is not null)
            return false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var key = id.Trim();
            var removed = false;
            if (_custom.Remove(key, out var existing))
            {
                CleanupTempRoot(existing.RootFolder);
                removed = true;
            }
            if (_initialCustom is not null && string.Equals(_initialCustom.Theme.Id, key, StringComparison.OrdinalIgnoreCase))
            {
                CleanupTempRoot(_initialCustom.RootFolder);
                _initialCustom = null;
                removed = true;
            }
            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureInitialLoadedAsync(CancellationToken ct)
    {
        if (_initialChecked) return;
        _initialChecked = true;
        if (_themePathOrId is null || !IsExistingThemePath(_themePathOrId)) return;

        var loaded = await ThemePackage.LoadFromPathAsync(_themePathOrId, ct).ConfigureAwait(false);
        if (loaded is not null)
            _initialCustom = loaded;
    }

    private static bool IsExistingThemePath(string candidate) =>
        File.Exists(candidate) || (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, ThemePackage.ManifestFileName)));

    private static void CleanupTempRoot(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        var full = Path.GetFullPath(folder);
        var temp = Path.GetFullPath(Path.GetTempPath());
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
        var isTempTheme = full.StartsWith(temp, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            && (name.StartsWith("lumen-theme-preview-", StringComparison.Ordinal) || name.StartsWith("lumen-sample-theme-", StringComparison.Ordinal));
        if (isTempTheme)
            TryDeleteDirectory(full);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
