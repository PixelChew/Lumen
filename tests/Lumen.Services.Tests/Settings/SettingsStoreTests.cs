using Lumen.Core;
using Lumen.Services.Storage;

namespace Lumen.Services.Tests.Storage;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumen-settings-tests", Guid.NewGuid().ToString("N"));

    public SettingsStoreTests()
    {
        Directory.CreateDirectory(_folder);
    }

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
    public async Task Load_MissingFile_ReturnsDefaults()
    {
        var store = new SettingsStore(_folder);

        var settings = await store.LoadAsync();

        Assert.Empty(settings.Lights);
        Assert.Empty(settings.PinnedLightIds);
        Assert.Empty(settings.Colours);
        Assert.True(settings.ShowGreeting);
        Assert.True(settings.ShowWeather);
        Assert.Null(settings.Latitude);
        Assert.Null(settings.Longitude);
        Assert.Null(settings.SpeakerId);
        Assert.False(File.Exists(Path.Combine(_folder, SettingsStore.FileName)));
    }

    [Fact]
    public async Task SaveThenLoad_RoundTrips()
    {
        var store = new SettingsStore(_folder);
        var saved = SampleSettings();

        await store.SaveAsync(saved);
        var loaded = await store.LoadAsync();

        Assert.Equal(saved.Lights.Count, loaded.Lights.Count);
        Assert.Equal(saved.Lights[0].Id, loaded.Lights[0].Id);
        Assert.Equal(saved.Lights[0].Name, loaded.Lights[0].Name);
        Assert.Equal(saved.Lights[0].BulbIds, loaded.Lights[0].BulbIds);
        Assert.Equal(saved.PinnedLightIds, loaded.PinnedLightIds);
        Assert.Equal(saved.Colours, loaded.Colours);
        Assert.Equal(saved.ShowGreeting, loaded.ShowGreeting);
        Assert.Equal(saved.ShowWeather, loaded.ShowWeather);
        Assert.Equal(saved.Latitude, loaded.Latitude);
        Assert.Equal(saved.Longitude, loaded.Longitude);
        Assert.Equal(saved.SpeakerId, loaded.SpeakerId);
    }

    [Fact]
    public async Task Save_CreatesFolderWhenMissing()
    {
        var nested = Path.Combine(_folder, "nested");
        var store = new SettingsStore(nested);

        await store.SaveAsync(new Settings { ShowGreeting = false });

        Assert.True(File.Exists(Path.Combine(nested, SettingsStore.FileName)));
        var loaded = await store.LoadAsync();
        Assert.False(loaded.ShowGreeting);
    }

    [Fact]
    public async Task Save_WritesJsonWithoutLeftoverTempFiles()
    {
        var store = new SettingsStore(_folder);
        await store.SaveAsync(SampleSettings());

        var names = Directory.GetFiles(_folder).Select(Path.GetFileName).ToArray();
        Assert.Contains(SettingsStore.FileName, names);
        Assert.DoesNotContain(names, name => name is not null && name.EndsWith(".tmp", StringComparison.Ordinal));

        var json = await File.ReadAllTextAsync(Path.Combine(_folder, SettingsStore.FileName));
        Assert.Contains("\"showGreeting\"", json, StringComparison.Ordinal);
        Assert.Contains("Kitchen", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Load_EmptyObject_KeepsPropertyDefaults()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, SettingsStore.FileName), "{}");
        var store = new SettingsStore(_folder);

        var settings = await store.LoadAsync();

        Assert.True(settings.ShowGreeting);
        Assert.True(settings.ShowWeather);
        Assert.Empty(settings.Lights);
    }

    [Fact]
    public async Task Load_DamagedFile_KeepsItAsideAndReturnsDefaults()
    {
        var path = Path.Combine(_folder, SettingsStore.FileName);
        await File.WriteAllTextAsync(path, "{ this is not json");
        var store = new SettingsStore(_folder);

        var settings = await store.LoadAsync();

        Assert.True(settings.ShowGreeting);
        Assert.Empty(settings.Lights);
        Assert.False(File.Exists(path));
        var kept = Directory.GetFiles(_folder, "settings.damaged-*.json");
        Assert.Single(kept);
        Assert.Equal("{ this is not json", await File.ReadAllTextAsync(kept[0]));
    }

    [Fact]
    public async Task Load_EmptyFile_KeepsItAsideAndReturnsDefaults()
    {
        var path = Path.Combine(_folder, SettingsStore.FileName);
        await File.WriteAllTextAsync(path, "");
        var store = new SettingsStore(_folder);

        var settings = await store.LoadAsync();

        Assert.True(settings.ShowWeather);
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(_folder, "settings.damaged-*.json"));
    }

    [Fact]
    public async Task Load_NullJson_KeepsItAsideAndReturnsDefaults()
    {
        var path = Path.Combine(_folder, SettingsStore.FileName);
        await File.WriteAllTextAsync(path, "null");
        var store = new SettingsStore(_folder);

        var settings = await store.LoadAsync();

        Assert.True(settings.ShowGreeting);
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(_folder, "settings.damaged-*.json"));
    }

    [Fact]
    public async Task Save_OverwritesPreviousFile()
    {
        var store = new SettingsStore(_folder);
        await store.SaveAsync(new Settings { SpeakerId = "one" });
        await store.SaveAsync(new Settings { SpeakerId = "two" });

        var loaded = await store.LoadAsync();
        Assert.Equal("two", loaded.SpeakerId);
    }

    [Fact]
    public async Task ConcurrentSaves_LeaveAValidFile()
    {
        var store = new SettingsStore(_folder);
        var tasks = Enumerable.Range(0, 20)
            .Select(i => store.SaveAsync(new Settings { SpeakerId = $"speaker-{i}" }))
            .ToArray();

        await Task.WhenAll(tasks);

        var loaded = await store.LoadAsync();
        Assert.StartsWith("speaker-", loaded.SpeakerId);
        Assert.True(File.Exists(Path.Combine(_folder, SettingsStore.FileName)));
        Assert.DoesNotContain(
            Directory.GetFiles(_folder).Select(Path.GetFileName),
            name => name is not null && name.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Save_HonoursCancellationBeforeWrite()
    {
        var store = new SettingsStore(_folder);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SaveAsync(SampleSettings(), cts.Token));
        Assert.False(File.Exists(Path.Combine(_folder, SettingsStore.FileName)));
    }

    [Fact]
    public async Task SaveThenLoad_KeepsPlaceNameBulbNamesAndDimScreen()
    {
        var store = new SettingsStore(_folder);
        await store.SaveAsync(new Settings
        {
            PlaceName = "Newcastle",
            BulbNames = new Dictionary<string, string> { ["bulb-a"] = "Left" },
            DimScreen = false,
            PageOrder = ["Weather", "Home"],
        });

        var loaded = await store.LoadAsync();

        Assert.Equal("Newcastle", loaded.PlaceName);
        Assert.Equal("Left", loaded.BulbNames["bulb-a"]);
        Assert.False(loaded.DimScreen);
        Assert.Equal(["Weather", "Home"], loaded.PageOrder);
    }

    [Fact]
    public async Task SaveThenLoad_KeepsRoutines()
    {
        var store = new SettingsStore(_folder);
        var colour = new LightState(true, 40, LightMode.Colour, 1, 2, 3, 0);
        var white = new LightState(false, 90, LightMode.White, 255, 255, 255, 75);
        await store.SaveAsync(new Settings
        {
            Routines = [new Routine("r", "Movie", "Movie", new Dictionary<string, LightState> { ["a"] = colour, ["b"] = white })],
        });

        var routine = Assert.Single((await store.LoadAsync()).Routines);

        Assert.Equal(("r", "Movie", "Movie"), (routine.Id, routine.Name, routine.Icon));
        Assert.Equal((colour, white), (routine.Bulbs["a"], routine.Bulbs["b"]));
    }

    [Fact]
    public async Task SaveThenLoad_KeepsSchedules()
    {
        var store = new SettingsStore(_folder);
        var schedule = new RoutineSchedule(new TimeOnly(7, 5), [DayOfWeek.Monday, DayOfWeek.Friday], IsOn: true) { Last = new DateTime(2026, 12, 28, 7, 5, 0) };
        await store.SaveAsync(new Settings
        {
            Routines = [new Routine("r", "Movie", "Movie", new Dictionary<string, LightState>()) { Schedule = schedule }],
        });

        var loaded = Assert.Single((await store.LoadAsync()).Routines).Schedule!;

        Assert.Equal((schedule.Time, schedule.IsOn, schedule.Last), (loaded.Time, loaded.IsOn, loaded.Last));
        Assert.Equal(schedule.Days, loaded.Days);
    }

    [Theory]
    [InlineData("")]
    [InlineData(""","schedule":null""")]
    [InlineData(""","schedule":{"time":"nonsense","days":null,"isOn":true}""")]
    public async Task Load_RoutineWithoutAGoodSchedule_KeepsTheRoutine(string schedule)
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, SettingsStore.FileName),
            """{"routines":[{"id":"r","name":"Movie","icon":"Movie","bulbs":[{"bulbId":"a","isOn":true,"brightness":40}]""" + schedule + "}]}");

        var routine = Assert.Single((await new SettingsStore(_folder).LoadAsync()).Routines);

        Assert.Null(routine.Schedule);
        Assert.Equal(40, routine.Bulbs["a"].Brightness);
    }

    [Fact]
    public async Task Load_OlderFile_DefaultsTheNewerSettings()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder, SettingsStore.FileName), """{"showGreeting":false,"speakerId":"speaker-1"}""");

        var settings = await new SettingsStore(_folder).LoadAsync();

        Assert.Equal("speaker-1", settings.SpeakerId);
        Assert.True(settings.DimScreen);
        Assert.Empty(settings.Routines);
        Assert.Null(settings.PlaceName);
        Assert.Empty(settings.BulbNames);
        Assert.Null(settings.ThemeId);
    }

    [Fact]
    public async Task SaveThenLoad_KeepsThemeId()
    {
        var store = new SettingsStore(_folder);
        await store.SaveAsync(new Settings { ThemeId = "my-theme" });

        var loaded = await store.LoadAsync();

        Assert.Equal("my-theme", loaded.ThemeId);
    }

    [Fact]
    public void Constructor_RejectsBlankFolder()
    {
        Assert.Throws<ArgumentException>(() => new SettingsStore(" "));
    }

    private static Settings SampleSettings() => new()
    {
        Lights =
        [
            new Light("light-1", "Kitchen", ["bulb-a", "bulb-b"]),
        ],
        PinnedLightIds = ["light-1"],
        Colours = ["#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#FFFFFF"],
        ShowGreeting = false,
        ShowWeather = true,
        Latitude = -33.86,
        Longitude = 151.21,
        SpeakerId = "speaker-1",
    };
}
