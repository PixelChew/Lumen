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

/// <summary>A backup made with lights this account does not have, and restoring during first-time setup.</summary>
public sealed class RestoreElsewhereTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen-restore-setup").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly LightState On = new(true, 50, LightMode.Colour, 1, 2, 3, 0);

    private static Routine Routine(string name, params string[] bulbs) => new(name, name, name, bulbs.ToDictionary(b => b, _ => On));

    private static readonly Settings Saved = new()
    {
        Lights = [new Light("l1", "Desk", ["b1"]), new Light("g", "Ceiling", ["b2", "gone1"]), new Light("l3", "Porch", ["gone2"])],
        PinnedLightIds = ["l3", "l1"],
        BulbNames = new Dictionary<string, string> { ["gone1"] = "Left" },
        Daylight = ["b1", "gone2"],
        Routines = [Routine("Movie", "b1", "gone2"), Routine("Night", "gone2")],
        PlaceName = "Sydney",
    };

    private async Task<string> ExportAsync(Settings settings)
    {
        var path = Path.Combine(_folder, "elsewhere.lumenbackup");
        Assert.True((await new BackupService().ExportAsync(path, settings, "1.1.3")).Succeeded);
        return path;
    }

    private static async Task<TestApp> StartAsync(Settings settings, bool signedIn = true)
    {
        var t = new TestApp { Backup = new BackupService(), Settings = new FakeSettings(settings) };
        t.Bulbs.SignedIn = signedIn;
        t.Bulbs.Add("b1");
        t.Bulbs.Add("b2");
        return await t.StartAsync();
    }

    private static async Task<BackupResult> RestoreAsync(TestApp t, string path)
    {
        var restoring = t.App.RestoreBackupAsync(path);
        await t.Ui.UntilAsync(() => restoring.IsCompleted);
        return await restoring;
    }

    private static async Task<Screens.SetupViewModel> ChooseStepAsync(TestApp t)
    {
        var setup = t.App.Setup!;
        setup.Begin();
        await t.Ui.UntilAsync(() => setup.Step == Screens.SetupStep.Choose);
        return setup;
    }

    [Fact]
    public async Task LightsNotOnTheAccountAreLeftOutAndNamed()
    {
        var path = await ExportAsync(Saved);
        await using var t = await StartAsync(new Settings { Lights = [new Light("l1", "Desk", ["b1"])] });

        var result = await RestoreAsync(t, path);

        Assert.True(result.Succeeded);
        Assert.Equal("Backup restored (2 lights, Sydney). Not on this account, so left out: Left in Ceiling, Porch, the Night routine", result.Message);
        var kept = t.Settings.Saved;
        Assert.Equal(["l1", "g"], kept.Lights.Select(l => l.Id));
        Assert.Equal(["b2"], kept.Lights[1].BulbIds);
        Assert.Equal(["l1"], kept.PinnedLightIds);
        Assert.Equal(["b1"], kept.Daylight);
        Assert.Empty(kept.BulbNames);
        Assert.Equal(["b1"], Assert.Single(kept.Routines).Bulbs.Keys);
        Assert.Equal(2, t.Tiles.Count());
    }

    [Fact]
    public async Task ABackupFromAnotherAccountChangesNothing()
    {
        var path = await ExportAsync(new Settings { Lights = [new Light("x", "Elsewhere", ["gone"])] });
        var before = new Settings { Lights = [new Light("l1", "Desk", ["b1"])] };
        await using var t = await StartAsync(before);

        var result = await RestoreAsync(t, path);

        Assert.Equal((false, "None of the lights in this backup are on this account"), (result.Succeeded, result.Message));
        Assert.Equal("Desk", Assert.Single(t.Settings.Saved.Lights).Name);
    }

    [Fact]
    public async Task NothingIsLeftOutWhenTheAccountCannotBeAsked()
    {
        var path = await ExportAsync(Saved);
        await using var t = await StartAsync(new Settings { Lights = [new Light("l1", "Desk", ["b1"])] });
        t.Bulbs.Offline = true;

        Assert.True((await RestoreAsync(t, path)).Succeeded);
        Assert.Equal(3, t.Settings.Saved.Lights.Count);
    }

    [Fact]
    public async Task FirstTimeSetupRestoresAfterSigningIn()
    {
        var path = await ExportAsync(Saved);
        await using var t = await StartAsync(new Settings(), signedIn: false);
        var setup = t.App.Setup!;
        setup.Begin();
        Assert.False(setup.CanRestore);
        await setup.SignInAsync("name@example.com", "not-a-password", "");
        await t.Ui.UntilAsync(() => setup.Step == Screens.SetupStep.Choose);
        Assert.True(setup.CanRestore);

        var restoring = setup.RestoreBackupAsync(path);
        await t.Ui.UntilAsync(() => restoring.IsCompleted && setup.Step == Screens.SetupStep.Restored);

        Assert.EndsWith("left out: Left in Ceiling, Porch, the Night routine", setup.RestoredText);
        Assert.False(setup.CanGoBack || setup.HasNext || setup.HasDots || setup.CanRestore);
        setup.FinishRestore();
        Assert.Null(t.App.Setup);
        Assert.True(t.App.IsMainShown);
        Assert.Equal("Sydney", t.Settings.Saved.PlaceName);
        Assert.Equal(["Desk", "Ceiling"], t.Tiles.Select(x => x.Name));
    }

    [Fact]
    public async Task SetupStaysPutWhenTheBackupCannotBeUsed()
    {
        var path = Path.Combine(_folder, "bad.lumenbackup");
        await File.WriteAllTextAsync(path, "{not json");
        await using var t = await StartAsync(new Settings());
        var setup = await ChooseStepAsync(t);

        var restoring = setup.RestoreBackupAsync(path);
        await t.Ui.UntilAsync(() => restoring.IsCompleted && setup.Problem.Length > 0);

        Assert.Equal((Screens.SetupStep.Choose, "Invalid or corrupted backup file", true), (setup.Step, setup.Problem, setup.CanGoNext));
        Assert.Equal(0, t.Settings.Saves);
    }

    [Fact]
    public async Task ChangingLightsFromSettingsDoesNotOfferRestore()
    {
        await using var t = await StartAsync(new Settings { Lights = [new Light("l1", "Desk", ["b1"])] });
        t.App.ChangeLights();
        await t.Ui.UntilAsync(() => t.App.Setup!.Bulbs.Count == 2);
        Assert.False(t.App.Setup!.CanRestore);
    }
}
