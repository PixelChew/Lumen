using Lumen.Core;
using Lumen.Services.Storage;
using Lumen.Services.Theming;

namespace Lumen.Presentation.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen-backup-vm").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task ExportAndRestoreAppliesRestoredSettingsToAppViewModel()
    {
        var backup = new BackupService();
        var path = Path.Combine(_folder, "setup.lumenbackup");

        var saved = new Settings
        {
            Lights =
            [
                new Light("l1", "Desk lamp", ["b1"]),
                new Light("l2", "Ceiling", ["b2"]),
            ],
            PinnedLightIds = ["l1", "l2"],
            PlaceName = "Sydney",
            Latitude = -33.8688,
            Longitude = 151.2093,
            DimScreen = false,
            PageOrder = ["Weather", "Home", "Music", "System"],
        };
        var export = await backup.ExportAsync(path, saved, "1.1");
        Assert.True(export.Succeeded);

        var test = new TestApp();
        test.Bulbs.Add("b1");
        test.Bulbs.Add("b2");
        test.Settings = new FakeSettings(new Settings
        {
            Lights = [new Light("l1", "Old name", ["b1"])],
            PlaceName = "Sydney",
            DimScreen = true,
        });

        // Wire BackupService via a custom AppServices based on TestApp's fakes.
        var services = new AppServices(
            test.Bulbs, test.Bulbs, test.Weather, test.Settings, test.Device,
            test.Time, () => { }, test.Places, test.System, () => test.Music, new Sample.SampleCovers(),
            Updates: null, Backup: backup);
        await using var app = new Screens.AppViewModel(services, test.Ui, test.Times);
        var start = app.StartAsync();
        await test.Ui.UntilAsync(() => app.State == Screens.AppState.Ready);
        await start;

        Assert.True(app.HasBackup);
        Assert.Equal("Sydney", app.PlaceText);
        Assert.True(app.DimScreen);

        var restoreTask = app.RestoreBackupAsync(path);
        await test.Ui.UntilAsync(() => restoreTask.IsCompleted);
        var result = await restoreTask;
        Assert.True(result.Succeeded);
        Assert.Equal("Sydney", app.PlaceText);
        Assert.False(app.DimScreen);
        Assert.Equal(2, app.Home.Tiles.Count);
        Assert.Equal("Desk lamp", app.Home.Tiles[0].Name);
        Assert.Equal("Sydney", test.Settings.Saved.PlaceName);
    }

    private static readonly IReadOnlyList<Light> Desk = [new Light("l1", "Desk", ["b1"])];
    private static readonly IReadOnlyList<Light> DeskAndShelf = [new Light("l1", "Desk", ["b1"]), new Light("l2", "Shelf", ["b2"])];

    /// <summary>Starts with one setup and restores another over it.</summary>
    private async Task<TestApp> RestoreAsync(Settings before, Settings saved)
    {
        var backup = new BackupService();
        var path = Path.Combine(_folder, "restore.lumenbackup");
        Assert.True((await backup.ExportAsync(path, saved, "1.1")).Succeeded);
        var themes = new ThemeStore(Path.Combine(_folder, "themes"));
        var skin = Path.Combine(_folder, "my-theme.lumenskin");
        await themes.ExportStarterPackageAsync(skin);
        Assert.True((await themes.ImportPackageAsync(skin)).Succeeded);
        var test = new TestApp { Backup = backup, Themes = themes, Settings = new FakeSettings(before) };
        test.Time.Now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        test.Bulbs.Add("b1");
        test.Bulbs.Add("b2");
        await test.StartAsync();
        var restoring = test.App.RestoreBackupAsync(path);
        await test.Ui.UntilAsync(() => restoring.IsCompleted);
        Assert.True((await restoring).Succeeded);
        return test;
    }

    [Fact]
    public async Task RestoringUsesTheThemeServicesAndColoursAtOnce()
    {
        string[] colours = ["#112233", "#223344", "#334455", "#445566", "#556677"];
        await using var t = await RestoreAsync(new Settings { Lights = Desk },
            new Settings { Lights = Desk, StreamingServices = ["Netflix"], ThemeId = "my-theme", Colours = colours });
        Assert.Equal(["Netflix"], t.App.Movies.MyServices);
        await t.Ui.UntilAsync(() => t.App.Themes.ActiveId == "my-theme");
        Assert.Equal("my-theme", t.Settings.Saved.ThemeId);
        var controls = t.Tile("l1").Controls;
        (controls.ModeIndex, t.App.Room.ModeIndex) = (0, 0);
        Assert.Equal(t.App.Room.Swatches.Select(s => s.Colour), controls.Swatches.Select(s => s.Colour));
    }

    [Fact]
    public async Task RestoringReadsLightsThatWereNotHereBefore()
    {
        await using var t = await RestoreAsync(new Settings { Lights = Desk }, new Settings { Lights = DeskAndShelf });
        await t.Ui.UntilAsync(() => t.Tile("l2").Status != "");
    }

    [Fact]
    public async Task RestoredDaylightIsFollowedAndSurvivesTheNextChoice()
    {
        await using var t = await RestoreAsync(new Settings { Lights = DeskAndShelf }, new Settings { Lights = DeskAndShelf, Daylight = ["b1"] });
        t.App.Tick();
        await t.Ui.UntilAsync(() => t.Bulbs.Sent.Any(s => s.Id == "b1" && s.Change.Warmth is not null));
        var controls = t.Tile("l2").Controls;
        controls.ModeIndex = 1;
        controls.Pick(controls.Swatches.Single(s => s.IsDaylight));
        await t.Ui.UntilAsync(() => t.Settings.Saved.Daylight.Count == 2);
        Assert.Equal(["b1", "b2"], t.Settings.Saved.Daylight.Order());
    }
}
