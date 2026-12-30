using System.Text.Json;
using Lumen.Core;
using Lumen.Core.Theming;

namespace Lumen.Services.Theming;

/// <summary>Stores built-in and imported custom themes inside a single folder.</summary>
public sealed class ThemeStore : IThemeStore
{
    private const string BuiltInCollisionMessage =
        "That theme ID is already used by a built-in theme. Pick a different id in theme.json";

    private readonly string _folder;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ThemeStore(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = Path.GetFullPath(folder);
    }

    public async Task<IReadOnlyList<ThemeSummary>> ListAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var results = new List<ThemeSummary>(BuiltInThemes.All.Count);
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var builtIn in BuiltInThemes.All)
            {
                results.Add(BuiltInThemes.Summarize(builtIn));
                seenIds.Add(builtIn.Id);
            }

            if (!Directory.Exists(_folder))
                return results;

            string[] dirs;
            try
            {
                dirs = [.. Directory.EnumerateDirectories(_folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning("Theming", "Could not list custom theme folders", ex);
                return results;
            }

            foreach (var dir in dirs)
            {
                ct.ThrowIfCancellationRequested();

                var dirName = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(dirName) || dirName.StartsWith('.'))
                    continue;

                var manifestPath = Path.Combine(dir, ThemePackage.ManifestFileName);
                if (!File.Exists(manifestPath))
                    continue;

                try
                {
                    var check = await ThemePackage.ValidateFolderAsync(dir, ct).ConfigureAwait(false);
                    if (!check.Succeeded || check.Theme is null)
                    {
                        Log.Warning("Theming", $"Skipped custom theme '{dirName}': {check.Message}");
                        continue;
                    }

                    if (!string.Equals(dirName, check.Theme.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warning("Theming", $"Skipped custom theme '{dirName}' because its id '{check.Theme.Id}' does not match its folder name");
                        continue;
                    }

                    if (!seenIds.Add(check.Theme.Id))
                    {
                        Log.Warning("Theming", $"Skipped custom theme '{dirName}' because its id is already in use");
                        continue;
                    }

                    results.Add(BuiltInThemes.Summarize(check.Theme, dir));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Log.Warning("Theming", $"Skipped unreadable custom theme '{dirName}'", ex);
                }
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LoadedTheme> LoadAsync(string? id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(id))
            return new LoadedTheme(BuiltInThemes.Default, null, []);

        var trimmed = id.Trim();
        if (BuiltInThemes.Find(trimmed) is { } builtIn)
            return new LoadedTheme(builtIn, null, []);

        if (!ThemeResolver.IsValidId(trimmed))
        {
            Log.Warning("Theming", $"Invalid theme id '{trimmed}'. Falling back to default");
            return Fallback("The saved theme name was not valid. Using the default theme instead");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var themeFolder = Path.Combine(_folder, trimmed);
            var manifestPath = Path.Combine(themeFolder, ThemePackage.ManifestFileName);
            if (!Directory.Exists(themeFolder) || !File.Exists(manifestPath))
            {
                Log.Warning("Theming", $"Custom theme '{trimmed}' was not found. Falling back to default");
                return Fallback("The saved theme could not be found. Using the default theme instead");
            }

            if ((File.GetAttributes(themeFolder) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0)
            {
                Log.Warning("Theming", $"Custom theme '{trimmed}' uses a shortcut or link. Falling back to default");
                return Fallback("The saved theme cannot use shortcuts or links. Using the default theme instead");
            }

            var check = await ThemePackage.ValidateFolderAsync(themeFolder, ct).ConfigureAwait(false);
            if (!check.Succeeded || check.Theme is null)
            {
                Log.Warning("Theming", $"Custom theme '{trimmed}' could not be loaded: {check.Message}");
                return Fallback("The saved theme could not be loaded. Using the default theme instead", check.Issues);
            }

            if (!string.Equals(check.Theme.Id, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning("Theming", $"Custom theme folder '{trimmed}' did not match id '{check.Theme.Id}'. Falling back to default");
                return Fallback("The saved theme folder name did not match its id. Using the default theme instead");
            }

            return new LoadedTheme(check.Theme, themeFolder, check.Issues);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning("Theming", $"Could not load custom theme '{trimmed}'", ex);
            return Fallback("The saved theme could not be read. Using the default theme instead");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ThemeImportResult> ImportPackageAsync(string packagePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(packagePath) || !File.Exists(packagePath))
        {
            const string msg = "Could not find that theme file";
            return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
        }

        try
        {
            await using var stream = new FileStream(
                packagePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            return await ImportPackageAsync(stream, Path.GetFileName(packagePath), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Theming", "Could not open theme package", ex);
            const string msg = "Could not open that theme file";
            return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
        }
    }

    public async Task<ThemeImportResult> ImportPackageAsync(
        Stream packageStream,
        string? sourceName = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        string? stagingDir = null;
        string? backupDir = null;
        string? targetDir = null;
        try
        {
            Directory.CreateDirectory(_folder);
            stagingDir = Path.Combine(_folder, $".staging-{Guid.NewGuid():N}");

            var extraction = await ThemePackage.ExtractToStagingAsync(packageStream, stagingDir, ct).ConfigureAwait(false);
            if (!extraction.Succeeded || extraction.Theme is null || string.IsNullOrEmpty(extraction.ThemeId))
            {
                return new ThemeImportResult(false, null, extraction.Message, extraction.Issues);
            }

            if (BuiltInThemes.Find(extraction.ThemeId) is not null)
            {
                var issues = new List<ThemeValidationIssue>(extraction.Issues)
                {
                    new(ThemeIssueSeverity.Error, "id", BuiltInCollisionMessage),
                };
                return new ThemeImportResult(false, null, BuiltInCollisionMessage, issues);
            }

            targetDir = Path.Combine(_folder, extraction.ThemeId);
            if (Directory.Exists(targetDir))
            {
                backupDir = Path.Combine(_folder, $".backup-{Guid.NewGuid():N}");
                Directory.Move(targetDir, backupDir);
            }

            try
            {
                Directory.Move(stagingDir, targetDir);
                stagingDir = null;
            }
            catch
            {
                if (backupDir is not null && Directory.Exists(backupDir) && !Directory.Exists(targetDir))
                {
                    try
                    {
                        Directory.Move(backupDir, targetDir);
                        backupDir = null;
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }

                throw;
            }

            if (backupDir is not null)
            {
                ThemePackage.CleanupDirectory(backupDir);
                backupDir = null;
            }

            var summary = BuiltInThemes.Summarize(extraction.Theme, targetDir);
            Log.Info("Theming", $"Imported theme '{extraction.ThemeId}'");
            return new ThemeImportResult(true, summary, $"Imported {extraction.Theme.Name}", extraction.Issues);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var label = string.IsNullOrWhiteSpace(sourceName) ? "theme package" : sourceName;
            Log.Warning("Theming", $"Could not install {label}", ex);
            const string msg = "Could not save this theme to disk";
            return new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
        }
        finally
        {
            if (stagingDir is not null)
                ThemePackage.CleanupDirectory(stagingDir);
            if (backupDir is not null && (targetDir is null || Directory.Exists(targetDir)))
                ThemePackage.CleanupDirectory(backupDir);
            _gate.Release();
        }
    }

    public async Task ExportPackageAsync(string id, string destinationPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var trimmed = id.Trim();
        if (BuiltInThemes.Find(trimmed) is { } builtIn)
        {
            await ThemePackage.PackManifestAsync(ThemeFileDto.FromResolved(builtIn), destinationPath, ct).ConfigureAwait(false);
            return;
        }

        if (!ThemeResolver.IsValidId(trimmed))
            throw new ArgumentException($"Theme id '{trimmed}' is not valid.", nameof(id));

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var themeFolder = Path.Combine(_folder, trimmed);
            if (!Directory.Exists(themeFolder))
                throw new FileNotFoundException($"Theme '{trimmed}' was not found.", Path.Combine(themeFolder, ThemePackage.ManifestFileName));

            await ThemePackage.PackFolderAsync(themeFolder, destinationPath, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task ExportStarterPackageAsync(string destinationPath, CancellationToken ct = default) =>
        ThemePackage.PackManifestAsync(ThemeFileDto.CreateStarterDto(), destinationPath, ct);

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var trimmed = id.Trim();
        if (BuiltInThemes.Find(trimmed) is not null || !ThemeResolver.IsValidId(trimmed))
            return false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var themeFolder = Path.Combine(_folder, trimmed);
            if (!Directory.Exists(themeFolder))
                return false;

            Directory.Delete(themeFolder, recursive: true);
            Log.Info("Theming", $"Deleted custom theme '{trimmed}'");
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static LoadedTheme Fallback(string message, IReadOnlyList<ThemeValidationIssue>? existing = null)
    {
        var issues = new List<ThemeValidationIssue> { new(ThemeIssueSeverity.Warning, "theme", message) };
        if (existing is not null)
        {
            foreach (var issue in existing)
            {
                if (issue.Severity == ThemeIssueSeverity.Warning)
                    issues.Add(issue);
            }
        }

        return new LoadedTheme(BuiltInThemes.Default, null, issues);
    }
}
