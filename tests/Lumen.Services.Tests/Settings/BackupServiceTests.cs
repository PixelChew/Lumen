using System.IO.Compression;
using System.Text;
using Lumen.Core;
using Lumen.Services.Storage;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Storage;

public sealed class BackupServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen-backup-tests").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static BackupService Make() => new();

    [Fact]
    public async Task ABackupKeepsHowRoutinesLookAndWhenTheyRun()
    {
        var path = Path.Combine(_folder, "routines.lumenbackup");
        var colour = new LightState(true, 40, LightMode.Colour, 1, 2, 3, 0);
        var white = new LightState(true, 90, LightMode.White, 255, 255, 255, 75);
        var routine = new Routine("r", "Movie", "Movie", new Dictionary<string, LightState> { ["a"] = colour, ["b"] = white })
        {
            Schedule = new RoutineSchedule(new TimeOnly(19, 30), [DayOfWeek.Saturday], IsOn: true),
        };
        await Make().ExportAsync(path, new Core.Settings { Routines = [routine] }, "1.1");

        var back = Assert.Single((await Make().ImportAsync(path)).Settings!.Routines);

        Assert.Equal((colour, white), (back.Bulbs["a"], back.Bulbs["b"]));
        Assert.Equal(new TimeOnly(19, 30), back.Schedule!.Time);
        Assert.Equal([DayOfWeek.Saturday], back.Schedule.Days);
    }

    [Fact]
    public async Task ExportAndImportRoundTripAllSettingsWithoutSecrets()
    {
        var service = Make();
        var path = Path.Combine(_folder, "home.lumenbackup");
        var original = new Core.Settings
        {
            Lights =
            [
                new Light("l1", "Floor lamp", ["b1"]),
                new Light("g1", "Lounge", ["b2", "b3"]),
            ],
            PinnedLightIds = ["l1", "g1"],
            Colours = ["#FF4438", "#FF8A2A", "#3CCB5A", "#0FC9B4", "#2B55FF"],
            ShowGreeting = false,
            ShowWeather = true,
            Latitude = -32.9283,
            Longitude = 151.7817,
            PlaceName = "Newcastle",
            SpeakerId = "soundbar-1",
            BulbNames = new Dictionary<string, string> { ["b2"] = "Left", ["b3"] = "Right" },
            DimScreen = false,
            PageOrder = ["Home", "Weather", "Music", "System"],
        };

        var exported = await service.ExportAsync(path, original, "1.1");
        Assert.True(exported.Succeeded);
        Assert.NotNull(exported.Preview);
        Assert.Equal("1 light, 1 group, Newcastle", exported.Preview.Summary);

        string raw;
        using (var zip = ZipFile.OpenRead(path))
        using (var reader = new StreamReader(zip.GetEntry("backup.json")!.Open()))
            raw = await reader.ReadToEndAsync();
        Assert.DoesNotContain("password", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", raw, StringComparison.OrdinalIgnoreCase);

        var (preview, inspectError) = await service.InspectAsync(path);
        Assert.Null(inspectError);
        Assert.NotNull(preview);
        Assert.Equal(1, preview.LightCount);
        Assert.Equal(1, preview.GroupCount);
        Assert.Equal("Newcastle", preview.PlaceName);

        var (restored, importPreview, importError) = await service.ImportAsync(path);
        Assert.Null(importError);
        Assert.NotNull(restored);
        Assert.NotNull(importPreview);
        Assert.Equal(2, restored.Lights.Count);
        Assert.Equal("Floor lamp", restored.Lights[0].Name);
        Assert.Equal(["b2", "b3"], restored.Lights[1].BulbIds);
        Assert.Equal(original.PinnedLightIds, restored.PinnedLightIds);
        Assert.Equal(original.Colours, restored.Colours);
        Assert.Equal(original.PlaceName, restored.PlaceName);
        Assert.Equal(original.SpeakerId, restored.SpeakerId);
        Assert.Equal(original.DimScreen, restored.DimScreen);
        Assert.Equal(original.PageOrder, restored.PageOrder);
    }

    /// <summary>A store that already holds the starter theme, id my-theme.</summary>
    private async Task<ThemeStore> StoreWithThemeAsync(string name)
    {
        var store = new ThemeStore(Path.Combine(_folder, name));
        var skin = Path.Combine(_folder, name + ".lumenskin");
        await store.ExportStarterPackageAsync(skin);
        Assert.True((await store.ImportPackageAsync(skin)).Succeeded);
        return store;
    }

    private static async Task<bool> HasThemeAsync(ThemeStore store, string id) => (await store.ListAsync()).Any(t => t.Id == id);

    [Fact]
    public async Task ImportedThemesAreBackedUpAndPutBack()
    {
        var path = Path.Combine(_folder, "themes.lumenbackup");
        var exported = await new BackupService(themes: await StoreWithThemeAsync("from")).ExportAsync(path, new Core.Settings { ThemeId = "my-theme" }, "1.1.3");
        Assert.True(exported.Succeeded);
        Assert.Equal(1, exported.Preview!.ThemeCount);

        var to = new ThemeStore(Path.Combine(_folder, "to"));
        var service = new BackupService(themes: to);
        Assert.Equal(1, (await service.InspectAsync(path)).Preview!.ThemeCount);
        Assert.Equal("my-theme", (await service.ImportAsync(path)).Settings!.ThemeId);
        // Reading a backup changes nothing.
        Assert.False(await HasThemeAsync(to, "my-theme"));
        Assert.Equal(0, await service.RestoreThemesAsync(path));
        Assert.True(await HasThemeAsync(to, "my-theme"));
    }

    [Fact]
    public async Task AThemeWithTheSameIdIsReplacedByTheOneInTheBackup()
    {
        var path = Path.Combine(_folder, "same.lumenbackup");
        await new BackupService(themes: await StoreWithThemeAsync("from")).ExportAsync(path, new Core.Settings(), "1.1.3");
        var to = await StoreWithThemeAsync("to");
        var extra = Path.Combine(_folder, "to", "my-theme", "extra.png");
        await File.WriteAllBytesAsync(extra, [1]);

        Assert.Equal(0, await new BackupService(themes: to).RestoreThemesAsync(path));

        Assert.False(File.Exists(extra));
        Assert.True(await HasThemeAsync(to, "my-theme"));
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(data);
            }
        }

        return bytes.ToArray();
    }

    [Theory]
    [InlineData("../outside.png")]
    [InlineData("run.exe")]
    public async Task AThemeInABackupIsCheckedLikeAnImportedOne(string bad)
    {
        var manifest = Encoding.UTF8.GetBytes("""{"schemaVersion":1,"id":"bad-theme","name":"Bad"}""");
        var path = Path.Combine(_folder, "bad.lumenbackup");
        await File.WriteAllBytesAsync(path, Zip(
            ("backup.json", Encoding.UTF8.GetBytes("""{"app":"Lumen","formatVersion":2,"settings":{}}""")),
            ("themes/bad-theme.lumenskin", Zip(("theme.json", manifest), (bad, [1])))));
        var store = new ThemeStore(Path.Combine(_folder, "themes"));

        Assert.Equal(1, await new BackupService(themes: store).RestoreThemesAsync(path));

        Assert.False(await HasThemeAsync(store, "bad-theme"));
        Assert.False(File.Exists(Path.Combine(_folder, "themes", "outside.png")));
    }

    [Fact]
    public async Task ABackupFrom112StillRestores()
    {
        var path = Path.Combine(_folder, "old.lumenbackup");
        await File.WriteAllTextAsync(path, """
            {
              "app": "Lumen",
              "formatVersion": 1,
              "createdAt": "2026-12-29T10:00:00+00:00",
              "appVersion": "1.1.2",
              "settings": {
                "lights": [ { "id": "l1", "name": "Floor lamp", "bulbIds": [ "b1" ] } ],
                "pinnedLightIds": [ "l1" ],
                "placeName": "Newcastle",
                "themeId": "my-theme"
              }
            }
            """);
        var service = new BackupService(themes: new ThemeStore(Path.Combine(_folder, "themes")));

        var (restored, preview, error) = await service.ImportAsync(path);

        Assert.Null(error);
        Assert.Equal("Floor lamp", Assert.Single(restored!.Lights).Name);
        Assert.Equal("my-theme", restored.ThemeId);
        Assert.Equal(0, preview!.ThemeCount);
        Assert.Equal(0, await service.RestoreThemesAsync(path));
    }

    [Fact]
    public async Task RejectsDamagedOrForeignFilesWithoutThrowing()
    {
        var service = Make();

        var missing = await service.InspectAsync(Path.Combine(_folder, "missing.lumenbackup"));
        Assert.Null(missing.Preview);
        Assert.NotNull(missing.Error);

        var badJson = Path.Combine(_folder, "bad.lumenbackup");
        await File.WriteAllTextAsync(badJson, "{not json");
        var damaged = await service.InspectAsync(badJson);
        Assert.Null(damaged.Preview);
        Assert.Contains("corrupted", damaged.Error, StringComparison.OrdinalIgnoreCase);

        var foreign = Path.Combine(_folder, "other.lumenbackup");
        await File.WriteAllTextAsync(foreign, """{"app":"OtherApp","formatVersion":1,"settings":{}}""");
        var wrongApp = await service.InspectAsync(foreign);
        Assert.Null(wrongApp.Preview);
        Assert.Contains("Invalid backup file", wrongApp.Error, StringComparison.OrdinalIgnoreCase);

        var newer = Path.Combine(_folder, "future.lumenbackup");
        await File.WriteAllTextAsync(newer, """{"app":"Lumen","formatVersion":99,"settings":{}}""");
        var future = await service.InspectAsync(newer);
        Assert.Null(future.Preview);
        Assert.Contains("newer version", future.Error, StringComparison.OrdinalIgnoreCase);
    }
}
