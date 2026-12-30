using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

/// <summary>Manages the active theme, theme catalogue, importing, exporting and removing custom themes.</summary>
public sealed partial class ThemeViewModel : ObservableObject
{
    private readonly IThemeStore _store;
    private readonly IUiThread _ui;
    private readonly Action<string> _saveThemeId;
    private int _loadTurn;

    public ThemeViewModel(IThemeStore store, IUiThread ui, Action<string> saveThemeId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(saveThemeId);

        _store = store;
        _ui = ui;
        _saveThemeId = saveThemeId;

        foreach (var builtIn in BuiltInThemes.All)
            Available.Add(BuiltInThemes.Summarize(builtIn));
    }

    public ObservableCollection<ThemeSummary> Available { get; } = [];
    public ObservableCollection<ThemeValidationIssue> Issues { get; } = [];

    [ObservableProperty] public partial LoadedTheme Current { get; private set; } = new(BuiltInThemes.Default, null, []);
    [ObservableProperty] public partial string StatusMessage { get; private set; } = "";
    [ObservableProperty] public partial bool HasError { get; private set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    public string ActiveId => Current.Theme.Id;
    public string ActiveName => Current.Theme.Name;
    public bool IsDefault => string.Equals(Current.Theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase);

    partial void OnCurrentChanged(LoadedTheme value)
    {
        OnPropertyChanged(nameof(ActiveId));
        OnPropertyChanged(nameof(ActiveName));
        OnPropertyChanged(nameof(IsDefault));
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IReadOnlyList<ThemeSummary> items;
        try
        {
            items = await _store.ListAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning("Theming", "Could not refresh the theme list", ex);
            _ui.Post(() =>
            {
                StatusMessage = "Could not load the list of themes";
                HasError = true;
            });
            return;
        }

        _ui.Post(() => ReplaceAvailable(items));
    }

    public async Task ApplySavedAsync(string? themeId, CancellationToken ct = default)
    {
        var turn = Interlocked.Increment(ref _loadTurn);
        var loaded = await LoadSafeAsync(themeId, ct).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (turn != Volatile.Read(ref _loadTurn)) return;
            ApplyLoaded(loaded, preserveIssueStatus: true);
        });
    }

    public async Task<bool> SelectAsync(string id, CancellationToken ct = default)
    {
        var turn = Interlocked.Increment(ref _loadTurn);
        var requested = string.IsNullOrWhiteSpace(id) ? BuiltInThemes.DefaultId : id.Trim();
        _ui.Post(() => IsBusy = true);
        try
        {
            var loaded = await LoadSafeAsync(requested, ct).ConfigureAwait(false);
            var matched = string.Equals(requested, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(loaded.Theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase)
                || loaded.Issues.Count == 0;

            _ui.Post(() =>
            {
                if (turn != Volatile.Read(ref _loadTurn)) return;
                ApplyLoaded(loaded, preserveIssueStatus: true);
                if (matched)
                {
                    _saveThemeId(loaded.Theme.Id);
                    if (loaded.Issues.Count == 0)
                    {
                        StatusMessage = $"Using {loaded.Theme.Name}";
                        HasError = false;
                    }
                }
                else
                {
                    _saveThemeId(BuiltInThemes.DefaultId);
                    HasError = true;
                }
            });
            return matched;
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }
    }

    /// <summary>The screen could not draw the active theme. Goes back to Default and says so, once what is running now has finished.</summary>
    public void UseDefaultAfterFailure()
    {
        var failed = ActiveId;
        _ui.Post(() =>
        {
            // Another theme may have been picked since.
            if (IsDefault || !string.Equals(ActiveId, failed, StringComparison.OrdinalIgnoreCase)) return;
            Interlocked.Increment(ref _loadTurn);
            Current = new LoadedTheme(BuiltInThemes.Default, null, []);
            Issues.Clear();
            _saveThemeId(BuiltInThemes.DefaultId);
            StatusMessage = "Could not use that theme. Switched back to Default";
            HasError = true;
        });
    }

    public async Task<ThemeImportResult> ImportAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            const string msg = "Choose a theme file to import";
            var empty = new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
            _ui.Post(() =>
            {
                ReplaceIssues(empty.Issues);
                StatusMessage = msg;
                HasError = true;
            });
            return empty;
        }

        _ui.Post(() => IsBusy = true);
        try
        {
            ThemeImportResult result;
            try
            {
                result = await _store.ImportPackageAsync(path, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or ArgumentException)
            {
                Log.Warning("Theming", "Could not import theme package", ex);
                const string msg = "Could not import that theme file";
                result = new ThemeImportResult(false, null, msg, [new ThemeValidationIssue(ThemeIssueSeverity.Error, "package", msg)]);
            }

            IReadOnlyList<ThemeSummary>? items = null;
            if (result.Succeeded)
            {
                try { items = await _store.ListAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { Log.Warning("Theming", "Could not refresh themes after import", ex); }
            }

            _ui.Post(() =>
            {
                if (items is not null) ReplaceAvailable(items);
                ReplaceIssues(result.Issues);
                StatusMessage = result.Message;
                HasError = !result.Succeeded;
            });
            return result;
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }
    }

    public async Task<bool> ExportStarterAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            _ui.Post(() =>
            {
                StatusMessage = "Choose a place to save the starter theme";
                HasError = true;
            });
            return false;
        }

        _ui.Post(() => IsBusy = true);
        try
        {
            await _store.ExportStarterPackageAsync(path, ct).ConfigureAwait(false);
            _ui.Post(() =>
            {
                StatusMessage = "Starter theme saved";
                HasError = false;
            });
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warning("Theming", "Could not export starter theme", ex);
            _ui.Post(() =>
            {
                StatusMessage = "Could not save the starter theme";
                HasError = true;
            });
            return false;
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            _ui.Post(() =>
            {
                StatusMessage = "Choose a custom theme to remove";
                HasError = true;
            });
            return false;
        }

        var trimmed = id.Trim();
        if (BuiltInThemes.Find(trimmed) is not null)
        {
            _ui.Post(() =>
            {
                StatusMessage = "Built-in themes cannot be removed";
                HasError = false;
            });
            return false;
        }

        _ui.Post(() => IsBusy = true);
        try
        {
            bool removed;
            try
            {
                removed = await _store.DeleteAsync(trimmed, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Warning("Theming", "Could not remove custom theme", ex);
                _ui.Post(() =>
                {
                    StatusMessage = "Could not remove that theme";
                    HasError = true;
                });
                return false;
            }

            if (!removed)
            {
                _ui.Post(() =>
                {
                    StatusMessage = "That theme could not be found";
                    HasError = true;
                });
                return false;
            }

            IReadOnlyList<ThemeSummary>? items = null;
            try { items = await _store.ListAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Warning("Theming", "Could not refresh themes after delete", ex); }

            _ui.Post(() =>
            {
                if (items is not null) ReplaceAvailable(items);
                if (string.Equals(ActiveId, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Increment(ref _loadTurn);
                    Current = new LoadedTheme(BuiltInThemes.Default, null, []);
                    Issues.Clear();
                    _saveThemeId(BuiltInThemes.DefaultId);
                    StatusMessage = "Theme removed. Switched back to Default";
                }
                else
                {
                    StatusMessage = "Theme removed";
                }
                HasError = false;
            });
            return true;
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }
    }

    private async Task<LoadedTheme> LoadSafeAsync(string? themeId, CancellationToken ct)
    {
        try
        {
            var loaded = await _store.LoadAsync(themeId, ct).ConfigureAwait(false);
            return loaded ?? Fallback("Could not load the saved theme. Using Default instead");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning("Theming", "Could not load theme", ex);
            return Fallback("Could not load the saved theme. Using Default instead");
        }
    }

    private static LoadedTheme Fallback(string message) =>
        new(BuiltInThemes.Default, null, [new ThemeValidationIssue(ThemeIssueSeverity.Warning, "theme", message)]);

    private void ApplyLoaded(LoadedTheme loaded, bool preserveIssueStatus)
    {
        Current = loaded;
        ReplaceIssues(loaded.Issues);
        if (!preserveIssueStatus) return;

        if (loaded.Issues.Count > 0)
        {
            var first = loaded.Issues.FirstOrDefault(i => i.Severity == ThemeIssueSeverity.Error) ?? loaded.Issues[0];
            StatusMessage = first.Message;
            HasError = loaded.Issues.Any(i => i.Severity == ThemeIssueSeverity.Error);
        }
        else
        {
            StatusMessage = "";
            HasError = false;
        }
    }

    private void ReplaceAvailable(IReadOnlyList<ThemeSummary> items)
    {
        Available.Clear();
        foreach (var item in items) Available.Add(item);
    }

    private void ReplaceIssues(IReadOnlyList<ThemeValidationIssue> issues)
    {
        Issues.Clear();
        foreach (var issue in issues) Issues.Add(issue);
    }
}

/// <summary>Built-in-only store used when no custom theme folder is configured.</summary>
internal sealed class BuiltInThemeStore : IThemeStore
{
    public Task<IReadOnlyList<ThemeSummary>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ThemeSummary>>([.. BuiltInThemes.All.Select(t => BuiltInThemes.Summarize(t))]);

    public Task<LoadedTheme> LoadAsync(string? id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(id))
            return Task.FromResult(new LoadedTheme(BuiltInThemes.Default, null, []));
        if (BuiltInThemes.Find(id) is { } found)
            return Task.FromResult(new LoadedTheme(found, null, []));
        return Task.FromResult(new LoadedTheme(BuiltInThemes.Default, null,
            [new ThemeValidationIssue(ThemeIssueSeverity.Warning, "theme", "The saved theme could not be found. Using Default instead")]));
    }

    public Task<ThemeImportResult> ImportPackageAsync(string packagePath, CancellationToken ct = default) =>
        Task.FromResult(new ThemeImportResult(false, null, "Custom themes are not available here", []));

    public Task<ThemeImportResult> ImportPackageAsync(Stream packageStream, string? sourceName = null, CancellationToken ct = default) =>
        Task.FromResult(new ThemeImportResult(false, null, "Custom themes are not available here", []));

    public Task ExportPackageAsync(string id, string destinationPath, CancellationToken ct = default) =>
        Task.FromException(new NotSupportedException("Custom themes are not available here."));

    public Task ExportStarterPackageAsync(string destinationPath, CancellationToken ct = default) =>
        Task.FromException(new NotSupportedException("Custom themes are not available here."));

    public Task<bool> DeleteAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(false);
}
