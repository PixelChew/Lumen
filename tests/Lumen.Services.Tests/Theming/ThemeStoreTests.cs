using System.IO.Compression;
using System.Text;
using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Theming;

public sealed class ThemeStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumen-theme-store-tests", Guid.NewGuid().ToString("N"));

    public ThemeStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Constructor_RejectsBlankFolder()
    {
        Assert.Throws<ArgumentException>(() => new ThemeStore("  "));
    }

    [Fact]
    public async Task ListAndLoad_BuiltInsWorkWithoutFolder()
    {
        var missing = Path.Combine(_folder, "not-created");
        var store = new ThemeStore(missing);

        var list = await store.ListAsync();
        Assert.Equal(BuiltInThemes.All.Count, list.Count);
        Assert.Equal(BuiltInThemes.DefaultId, list[0].Id);

        Assert.Equal(BuiltInThemes.DefaultId, (await store.LoadAsync(null)).Theme.Id);
        Assert.Equal(BuiltInThemes.DefaultId, (await store.LoadAsync("")).Theme.Id);
        Assert.Equal(BuiltInThemes.DefaultId, (await store.LoadAsync("default")).Theme.Id);

        // A saved theme that is not here goes back to Default.
        foreach (var gone in new[] { "aurora", "minimal-panel" })
            Assert.Equal(BuiltInThemes.DefaultId, (await store.LoadAsync(gone)).Theme.Id);
    }

    [Fact]
    public async Task Load_MissingOrInvalidCustomId_FallsBackToDefaultWithWarning()
    {
        var store = new ThemeStore(_folder);

        var missing = await store.LoadAsync("no-such-theme");
        Assert.Equal(BuiltInThemes.DefaultId, missing.Theme.Id);
        Assert.Contains(missing.Issues, i => i.Severity == ThemeIssueSeverity.Warning);

        var traversal = await store.LoadAsync("../secret");
        Assert.Equal(BuiltInThemes.DefaultId, traversal.Theme.Id);
        Assert.Contains(traversal.Issues, i => i.Severity == ThemeIssueSeverity.Warning);
    }

    [Fact]
    public async Task ImportListLoadReplaceAndDelete_FullLifecycle()
    {
        var store = new ThemeStore(_folder);
        using var v1 = BuildThemeZip("ocean-night", "Ocean v1", "#11AAFF", withPreview: true);

        var imported = await store.ImportPackageAsync(v1, "ocean.lumenskin");
        Assert.True(imported.Succeeded);
        Assert.NotNull(imported.Theme);
        Assert.Equal("ocean-night", imported.Theme!.Id);
        Assert.NotNull(imported.Theme.PreviewImagePath);
        Assert.True(File.Exists(imported.Theme.PreviewImagePath));

        var list = await store.ListAsync();
        Assert.Equal(BuiltInThemes.All.Count + 1, list.Count);
        Assert.Contains(list, t => t.Id == "ocean-night" && !t.IsBuiltIn);

        var loaded = await store.LoadAsync("ocean-night");
        Assert.Equal("Ocean v1", loaded.Theme.Name);
        Assert.Equal("#FF11AAFF", loaded.Theme.Colours.Accent.ToHex());
        Assert.NotNull(loaded.ResolveAssetPath("preview.png"));

        // Replace with v2
        using var v2 = BuildThemeZip("ocean-night", "Ocean v2", "#22CCEE", withPreview: false);
        var updated = await store.ImportPackageAsync(v2);
        Assert.True(updated.Succeeded);
        Assert.Equal("Ocean v2", (await store.LoadAsync("ocean-night")).Theme.Name);
        Assert.Equal("#FF22CCEE", (await store.LoadAsync("ocean-night")).Theme.Colours.Accent.ToHex());

        // Delete custom succeeds, delete built-in and missing return false
        Assert.False(await store.DeleteAsync("default"));
        Assert.False(await store.DeleteAsync("missing"));
        Assert.True(await store.DeleteAsync("ocean-night"));
        Assert.False(Directory.Exists(Path.Combine(_folder, "ocean-night")));
    }

    [Fact]
    public async Task Import_BuiltInIdCollision_Rejected()
    {
        var store = new ThemeStore(_folder);
        foreach (var builtIn in BuiltInThemes.All)
        {
            using var zip = BuildThemeZip(builtIn.Id, "Override", "#FF0000", withPreview: false);
            var result = await store.ImportPackageAsync(zip);
            Assert.False(result.Succeeded);
            Assert.Equal("That theme ID is already used by a built-in theme. Pick a different id in theme.json", result.Message);
        }
    }

    [Fact]
    public async Task List_SkipsCorruptAndMismatchedFolders()
    {
        var corruptDir = Path.Combine(_folder, "corrupt");
        Directory.CreateDirectory(corruptDir);
        await File.WriteAllTextAsync(Path.Combine(corruptDir, "theme.json"), "{ invalid");

        var mismatchDir = Path.Combine(_folder, "folder-a");
        Directory.CreateDirectory(mismatchDir);
        await File.WriteAllTextAsync(Path.Combine(mismatchDir, "theme.json"), """{"id":"other-id","name":"Mismatch"}""");

        var store = new ThemeStore(_folder);
        var list = await store.ListAsync();
        Assert.Equal(BuiltInThemes.All.Count, list.Count);
    }

    [Fact]
    public async Task ExportAndStarterPackage_CanBeImported()
    {
        var store = new ThemeStore(_folder);

        var starterPath = Path.Combine(_folder, "exports", "starter.lumenskin");
        await store.ExportStarterPackageAsync(starterPath);
        Assert.True(File.Exists(starterPath));

        var starterImport = await store.ImportPackageAsync(starterPath);
        Assert.True(starterImport.Succeeded);
        Assert.Equal("my-theme", starterImport.Theme?.Id);

        var customExport = Path.Combine(_folder, "exports", "my-theme.lumenskin");
        await store.ExportPackageAsync("my-theme", customExport);
        Assert.True(File.Exists(customExport));

        var builtInExport = Path.Combine(_folder, "exports", "default.lumenskin");
        await store.ExportPackageAsync("default", builtInExport);
        var loadedBuiltIn = await ThemePackage.LoadFromPathAsync(builtInExport);
        Assert.NotNull(loadedBuiltIn);
        try
        {
            Assert.Equal("default", loadedBuiltIn!.Theme.Id);
            Assert.Equal(BuiltInThemes.Default.Colours.Accent, loadedBuiltIn.Theme.Colours.Accent);
        }
        finally
        {
            if (loadedBuiltIn.RootFolder is not null && Directory.Exists(loadedBuiltIn.RootFolder))
                Directory.Delete(loadedBuiltIn.RootFolder, recursive: true);
        }
    }

    [Fact]
    public async Task Import_MissingFile_ReturnsFailedResult()
    {
        var store = new ThemeStore(_folder);
        var result = await store.ImportPackageAsync(Path.Combine(_folder, "missing.lumenskin"));
        Assert.False(result.Succeeded);
    }

    private static MemoryStream BuildThemeZip(string id, string name, string accent, bool withPreview)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var previewLine = withPreview ? "\"preview\": \"preview.png\"," : "";
            var manifest = $$"""
                {
                  "schemaVersion": 1,
                  "id": "{{id}}",
                  "name": "{{name}}",
                  {{previewLine}}
                  "colours": { "accent": "{{accent}}" }
                }
                """;
            var entry = archive.CreateEntry("theme.json");
            using (var s = entry.Open())
                s.Write(Encoding.UTF8.GetBytes(manifest));

            if (withPreview)
            {
                var p = archive.CreateEntry("preview.png");
                using var ps = p.Open();
                ps.Write(Encoding.UTF8.GetBytes("png-data"));
            }
        }

        stream.Position = 0;
        return stream;
    }
}
