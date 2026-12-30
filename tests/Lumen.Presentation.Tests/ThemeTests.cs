using System.IO.Compression;
using System.Text;
using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Presentation.Look;
using Lumen.Presentation.Sample;
using Lumen.Presentation.Screens;
using Lumen.Services.Theming;

namespace Lumen.Presentation.Tests;

public class ThemeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"lumen-presentation-theme-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string CreatePackage(string id, string name, string accent = "#FF44CC88")
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, $"{id}.lumenskin");
        var json = $$"""
            {
              "schemaVersion": 1,
              "id": "{{id}}",
              "name": "{{name}}",
              "author": "Tester",
              "version": "1.0.0",
              "colours": {
                "accent": "{{accent}}"
              }
            }
            """;
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("theme.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(json);
        return path;
    }

    private string CreateThemeFolder(string id, string name)
    {
        var folder = Path.Combine(_tempDir, $"folder-{id}");
        Directory.CreateDirectory(folder);
        var json = $$"""
            {
              "schemaVersion": 1,
              "id": "{{id}}",
              "name": "{{name}}",
              "colours": {
                "accent": "#FFFF8844"
              }
            }
            """;
        File.WriteAllText(Path.Combine(folder, "theme.json"), json, new UTF8Encoding(false));
        return folder;
    }

    private static async Task<AppViewModel> StartWithStoreAsync(IThemeStore store, FakeSettings settings, FakeUi ui)
    {
        var bulbs = new FakeBulbs();
        bulbs.Add("b00");
        var services = new AppServices(
            bulbs, bulbs, new FakeWeather(), settings, new FakeDevice(), new FakeTime(),
            static () => { }, new FakePlaces(), new FakeSystem(), () => new FakeMusic(), new FakeCovers(),
            Updates: null, Themes: store);
        var app = new AppViewModel(services, ui, new StartTimes(TimeSpan.FromMilliseconds(200), TimeSpan.Zero));
        var start = app.StartAsync();
        await ui.UntilAsync(() => app.State != AppState.Starting);
        await start;
        ui.Run();
        return app;
    }

    [Fact]
    public async Task StartupLoadsDefaultWhenThemeIdIsNullOrDefault()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-a"));
        foreach (var saved in new[] { (string?)null, BuiltInThemes.DefaultId })
        {
            var ui = new FakeUi();
            var settings = new FakeSettings(new Settings
            {
                Lights = [new Light("l00", "Lamp", ["b00"])],
                ThemeId = saved,
            });
            await using var app = await StartWithStoreAsync(store, settings, ui);
            Assert.Equal(BuiltInThemes.DefaultId, app.Themes.ActiveId);
            Assert.Equal(BuiltInThemes.Default.Name, app.ThemeText);
            Assert.True(app.Themes.IsDefault);
        }
    }

    [Fact]
    public async Task StartupLoadsSavedThemeBeforeReady()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-b"));
        await store.ImportPackageAsync(CreatePackage("test-skin", "Test Skin"));
        var ui = new FakeUi();
        var bulbs = new FakeBulbs();
        bulbs.Add("b00");
        var settings = new FakeSettings(new Settings
        {
            Lights = [new Light("l00", "Lamp", ["b00"])],
            ThemeId = "test-skin",
        });
        var services = new AppServices(
            bulbs, bulbs, new FakeWeather(), settings, new FakeDevice(), new FakeTime(),
            static () => { }, new FakePlaces(), new FakeSystem(), () => new FakeMusic(), new FakeCovers(),
            Updates: null, Themes: store);
        await using var app = new AppViewModel(services, ui, new StartTimes(TimeSpan.FromMilliseconds(200), TimeSpan.Zero));

        string? themeIdWhenReady = null;
        app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppViewModel.State) && app.State == AppState.Ready)
                themeIdWhenReady = app.Themes.ActiveId;
        };

        var start = app.StartAsync();
        await ui.UntilAsync(() => app.State == AppState.Ready);
        await start;
        ui.Run();

        Assert.Equal("test-skin", themeIdWhenReady);
        Assert.Equal("Test Skin", app.ThemeText);
        Assert.False(app.Themes.IsDefault);
    }

    [Fact]
    public async Task AThemeThatCannotBeDrawnGoesBackToDefault()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-failed"));
        await store.ImportPackageAsync(CreatePackage("test-skin", "Test Skin"));
        var ui = new FakeUi();
        var settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Lamp", ["b00"])] });
        await using var app = await StartWithStoreAsync(store, settings, ui);
        app.Themes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ThemeViewModel.Current) && !app.Themes.IsDefault) app.Themes.UseDefaultAfterFailure();
        };

        var select = app.Themes.SelectAsync("test-skin");
        await ui.UntilAsync(() => app.Themes.HasError);
        await select;
        ui.Run();

        Assert.True(app.Themes.IsDefault);
        // Default is saved as no theme at all.
        Assert.Null(settings.Saved.ThemeId);
        Assert.Contains("Switched back to Default", app.Themes.StatusMessage);
    }

    [Fact]
    public async Task SwitchingThemePersistsThemeIdAndUpdatesThemeText()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-c"));
        await store.ImportPackageAsync(CreatePackage("test-skin", "Test Skin"));
        var ui = new FakeUi();
        var settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Lamp", ["b00"])] });
        await using var app = await StartWithStoreAsync(store, settings, ui);

        var raised = new List<string?>();
        app.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        var select = app.Themes.SelectAsync("test-skin");
        await ui.UntilAsync(() => app.Themes.ActiveId == "test-skin");
        Assert.True(await select);

        Assert.Equal("Test Skin", app.ThemeText);
        Assert.Contains(nameof(AppViewModel.ThemeText), raised);
        Assert.Equal("test-skin", settings.Saved.ThemeId);

        // Switching back to Default clears saved ThemeId to null.
        var reset = app.Themes.SelectAsync(BuiltInThemes.DefaultId);
        await ui.UntilAsync(() => app.Themes.IsDefault);
        Assert.True(await reset);
        Assert.Null(settings.Saved.ThemeId);
        Assert.Equal(BuiltInThemes.Default.Name, app.ThemeText);
    }

    [Fact]
    public async Task MissingOrCorruptSavedThemeFallsBackToDefaultWithoutThrowing()
    {
        var themesRoot = Path.Combine(_tempDir, "themes-d");
        var corruptDir = Path.Combine(themesRoot, "broken-theme");
        Directory.CreateDirectory(corruptDir);
        File.WriteAllText(Path.Combine(corruptDir, "theme.json"), "{not valid json");

        var store = new ThemeStore(themesRoot);
        foreach (var badId in new[] { "does-not-exist", "broken-theme", "../escape" })
        {
            var ui = new FakeUi();
            var settings = new FakeSettings(new Settings
            {
                Lights = [new Light("l00", "Lamp", ["b00"])],
                ThemeId = badId,
            });
            await using var app = await StartWithStoreAsync(store, settings, ui);
            Assert.Equal(BuiltInThemes.DefaultId, app.Themes.ActiveId);
            Assert.True(app.Themes.IsDefault);
            Assert.NotEmpty(app.Themes.Issues);
        }
    }

    [Fact]
    public async Task ImportSelectAndDeleteActiveCustomThemeReturnsToDefault()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-e"));
        var packagePath = CreatePackage("sunset-mint", "Sunset Mint");
        var ui = new FakeUi();
        var settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Lamp", ["b00"])] });
        await using var app = await StartWithStoreAsync(store, settings, ui);

        var importTask = app.Themes.ImportAsync(packagePath);
        await ui.UntilAsync(() => app.Themes.Available.Any(t => t.Id == "sunset-mint"));
        var imported = await importTask;
        Assert.True(imported.Succeeded);
        Assert.False(app.Themes.HasError);

        var selectTask = app.Themes.SelectAsync("sunset-mint");
        await ui.UntilAsync(() => app.Themes.ActiveId == "sunset-mint");
        Assert.True(await selectTask);
        Assert.Equal("Sunset Mint", app.ThemeText);
        Assert.Equal("sunset-mint", settings.Saved.ThemeId);

        // Built-in theme cannot be removed.
        var builtInDelete = app.Themes.DeleteAsync(BuiltInThemes.DefaultId);
        Assert.False(await builtInDelete);
        ui.Run();
        Assert.Equal("sunset-mint", app.Themes.ActiveId);

        // Deleting active custom theme returns cleanly to Default.
        var deleteTask = app.Themes.DeleteAsync("sunset-mint");
        await ui.UntilAsync(() => app.Themes.IsDefault);
        Assert.True(await deleteTask);
        Assert.Equal(BuiltInThemes.Default.Name, app.ThemeText);
        Assert.Null(settings.Saved.ThemeId);
        Assert.DoesNotContain(app.Themes.Available, t => t.Id == "sunset-mint");
    }

    [Fact]
    public async Task ExportStarterWritesValidPackage()
    {
        var store = new ThemeStore(Path.Combine(_tempDir, "themes-f"));
        var ui = new FakeUi();
        string? saved = null;
        var vm = new ThemeViewModel(store, ui, id => saved = id);
        var outPath = Path.Combine(_tempDir, "starter.lumenskin");

        var ok = await vm.ExportStarterAsync(outPath);
        ui.Run();

        Assert.True(ok);
        Assert.True(File.Exists(outPath));
        Assert.False(vm.HasError);
        Assert.Null(saved);
        Assert.DoesNotContain(";", vm.StatusMessage);
        Assert.DoesNotContain("—", vm.StatusMessage);
    }

    [Fact]
    public void BackdropCustomPoolsAreDeterministicAndMatchMoodOverloadByteForByte()
    {
        var mood = new Mood(DayTime.Sunset, Sky.PartlyCloudy);
        var expected = Backdrop.Draw(64, 40, mood);
        var fromPools = Backdrop.Draw(64, 40, Backdrop.Pools(mood));
        Assert.Equal(expected, fromPools);

        int[] custom = [0x112233, 0x224466, 0x336699, 0x445577, 0x103050, 0x052535, 0x284868];
        var first = Backdrop.Draw(32, 24, custom);
        var second = Backdrop.Draw(32, 24, custom);
        Assert.Equal(32 * 24 * 4, first.Length);
        Assert.Equal(first, second);
        for (var i = 3; i < first.Length; i += 4)
            Assert.Equal(255, first[i]);

        // Also handles fewer than 7 pools without throwing.
        var shortPools = Backdrop.Draw(8, 8, [0x203040, 0x506070]);
        Assert.Equal(8 * 8 * 4, shortPools.Length);
    }

    [Fact]
    public async Task SampleHomeSupportsAThemeFileOrFolder()
    {
        // .lumenskin file path
        var pkg = CreatePackage("sample-skin", "Sample Skin");
        var pkgServices = SampleHome.Create(lights: 4, theme: pkg);
        var uiB = new FakeUi();
        await using var appB = new AppViewModel(pkgServices, uiB, new StartTimes(TimeSpan.FromMilliseconds(200), TimeSpan.Zero));
        var startB = appB.StartAsync();
        await uiB.UntilAsync(() => appB.State == AppState.Ready);
        await startB;
        uiB.Run();
        Assert.Equal("sample-skin", appB.Themes.ActiveId);
        Assert.Equal("Sample Skin", appB.ThemeText);

        // Theme folder path
        var folder = CreateThemeFolder("sample-folder", "Sample Folder");
        var folderServices = SampleHome.Create(lights: 4, theme: folder);
        var uiC = new FakeUi();
        await using var appC = new AppViewModel(folderServices, uiC, new StartTimes(TimeSpan.FromMilliseconds(200), TimeSpan.Zero));
        var startC = appC.StartAsync();
        await uiC.UntilAsync(() => appC.State == AppState.Ready);
        await startC;
        uiC.Run();
        Assert.Equal("sample-folder", appC.Themes.ActiveId);
        Assert.Equal("Sample Folder", appC.ThemeText);
    }
}
