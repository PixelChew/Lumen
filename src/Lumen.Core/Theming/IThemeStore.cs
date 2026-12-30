namespace Lumen.Core.Theming;

/// <summary>Loads, lists, imports, exports and removes Lumen themes.</summary>
public interface IThemeStore
{
    Task<IReadOnlyList<ThemeSummary>> ListAsync(CancellationToken ct = default);
    Task<LoadedTheme> LoadAsync(string? id, CancellationToken ct = default);
    Task<ThemeImportResult> ImportPackageAsync(string packagePath, CancellationToken ct = default);
    Task<ThemeImportResult> ImportPackageAsync(Stream packageStream, string? sourceName = null, CancellationToken ct = default);
    Task ExportPackageAsync(string id, string destinationPath, CancellationToken ct = default);
    Task ExportStarterPackageAsync(string destinationPath, CancellationToken ct = default);
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
}
