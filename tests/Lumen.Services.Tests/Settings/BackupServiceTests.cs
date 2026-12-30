using Lumen.Core;
using Lumen.Services.Storage;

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

        var raw = await File.ReadAllTextAsync(path);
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
