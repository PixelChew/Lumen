using Lumen.App.Platform;
using Lumen.Core;
using Lumen.Meross;
using Lumen.Music;
using Lumen.Tapo;
using Lumen.LanLights;
using Lumen.Presentation;
using Lumen.Presentation.Sample;
using Lumen.Presentation.Screens;
using Lumen.Services.Logging;
using Lumen.Services.Movies;
using Lumen.Services.Places;
using Lumen.Services.Storage;
using Lumen.Services.Theming;
using Lumen.Services.Updates;
using Lumen.Services.Weather;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Lumen.App;

public partial class App : Application
{
    private Window? _window;
    private AppViewModel? _model;
    private MerossConnection? _meross;
    private TapoConnection? _tapo;
    private LanConnection[] _lanLights = [];
    private CompositeBulbService? _bulbs;
    private WakeWatcher? _wake;
    private Updater? _updater;
    private DispatcherQueueTimer? _healthy;
    private DispatcherQueueTimer? _clock;
    private DispatcherQueueTimer? _second;
    private ScreenDimmer? _dimmer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hold;

    public App()
    {
        InitializeComponent();
        StartLog(StartupOptions.IsSample(Environment.GetCommandLineArgs()));
    }

    /// <summary>For the screen that shows the activity log.</summary>
    public static ILogReader ActivityLog => _log!;
    /// <summary>Native handle for the main window, used by file pickers.</summary>
    public static nint MainWindowHandle { get; private set; }
    private static LogFile? _log;

    private void StartLog(bool isSample)
    {
        // Sample mode keeps its own, so made up entries never mix with real ones.
        var folder = isSample
            ? Path.Combine(Path.GetTempPath(), "Lumen sample logs")
            : Path.Combine(DataFolder, "logs");
        if (isSample)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception) { /* Nothing there yet. */ }
        }
        _log = new LogFile(folder);
        Log.Sink = _log.Write;
        // Errors are logged and written at once, and otherwise left as they were.
        UnhandledException += (_, e) => Crashed("Unhandled error on screen", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crashed("Unhandled error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("App", "Unnoticed error in the background", e.Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _log.Flush();
        Log.Info("App", $"{AppInfo.VersionText} started{(isSample ? " in sample mode" : "")}");
        if (isSample) SampleLog();
    }

    private static void Crashed(string what, Exception? e)
    {
        Log.Error("App", what, e);
        _log?.Flush();
    }

    private static void SampleLog()
    {
        Log.Info("Lights", "Connected in 1.4 s");
        Log.Warning("Weather", "Could not get the weather. Trying again in 2 minutes");
        Log.Info("Weather", "Weather fetched after 1 failed try");
        Log.Error("Settings", "Could not save settings");
        Log.Info("Media", "Speaker chosen: Living room");
    }

    private static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lumen");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        var ui = new UiThread(queue);
        var options = Environment.GetCommandLineArgs();
        var isSample = StartupOptions.IsSample(options);
        _model = new AppViewModel(isSample ? SampleServices(options) : RealServices(), ui);

        var shell = new Shell(_model);
        _window = new Window { Title = "Lumen", Content = shell };
        MainWindow = _window;
        MainWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        if (StartupOptions.IsWindowed(options)) shell.Loaded += (_, _) => UsePictureSize(shell.XamlRoot.RasterizationScale);
        else _window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        _window.Closed += OnClosed;
        _window.Activate();

        _wake = new WakeWatcher(() => ui.Post(OnWake));
        _clock = queue.CreateTimer();
        _clock.IsRepeating = false;
        _clock.Tick += (_, _) => StartClock();
        StartClock();
        _dimmer = new ScreenDimmer(shell, isSample && StartupOptions.Number(options, "--dim") is { } seconds ? TimeSpan.FromSeconds(seconds) : null);
        _dimmer.DimmedChanged += (_, dimmed) =>
        {
            Log.Info("App", dimmed ? "Screen dimmed" : "Screen woken");
            shell.SetDimmed(dimmed);
        };
        _second = queue.CreateTimer();
        _second.Interval = TimeSpan.FromSeconds(1);
        _second.Tick += (_, _) =>
        {
            if (_model.Music.HasMusic) _model.Music.Tick();
            _dimmer.Check(_model.DimScreen);
        };
        _second.Start();
        _ = _model.StartAsync();
        // Still running after 20 seconds means an update worked. Before that the old version would be put back.
        _healthy = queue.CreateTimer();
        (_healthy.Interval, _healthy.IsRepeating) = (TimeSpan.FromSeconds(20), false);
        _healthy.Tick += (_, _) =>
        {
            DeviceInstaller.ReportHealthy();
            _updater?.Start();
        };
        _healthy.Start();
        if (isSample && StartupOptions.Number(options, "--hold") is { } held)
        {
            var wait = _hold = queue.CreateTimer();
            (wait.Interval, wait.IsRepeating) = (TimeSpan.FromSeconds(StartupOptions.Number(options, "--hold-after") ?? 5), false);
            wait.Tick += (_, _) => shell.Hold(held);
            wait.Start();
        }
    }

    public static Window? MainWindow { get; private set; }

    private void UsePictureSize(double scale)
    {
        if (_window is not { AppWindow: { } window }) return;
        window.ResizeClient(new((int)Math.Round(1280 * scale), (int)Math.Round(805 * scale)));
    }

    private static AppServices SampleServices(string[] options) => SampleHome.Create(
        StartupOptions.Number(options, "--lights"), StartupOptions.Number(options, "--battery"),
        StartupOptions.Word(options, "--music"), StartupOptions.Word(options, "--view"),
        Enum.TryParse<Sky>(StartupOptions.Word(options, "--sky"), ignoreCase: true, out var sky) ? sky : Sky.Clear,
        StartupOptions.Number(options, "--hour"), StartupOptions.Word(options, "--fail"), StartupOptions.Number(options, "--update"),
        StartupOptions.Word(options, "--movies"), StartupOptions.Word(options, "--theme"));

    /// <summary>The only place that makes anything able to reach a bulb or the internet. Never called in sample mode.</summary>
    private AppServices RealServices()
    {
        var folder = DataFolder;
        var web = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var secrets = new SecretStore(Path.Combine(folder, "secrets"));
        _meross = new MerossConnection(secrets);
        _tapo = new TapoConnection(secrets);
        _lanLights = [LanConnection.Surplife(secrets), LanConnection.Xiaomi(secrets)];
        _bulbs = new CompositeBulbService(_meross.Bulbs, [("tapo", _tapo.Bulbs), .. _lanLights.Select(p => (p.Id, p.Bulbs))]);
        // The code is a bigger download than anything else here, so it gets longer.
        var source = new GitHubSource(new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
        var updates = Path.Combine(folder, "updates");
        var installer = new DeviceInstaller(source, updates, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), [.. Environment.GetCommandLineArgs().Skip(1)]);
        _updater = new Updater(source, installer, TimeProvider.System, AppInfo.Commit, updates,
            () => _window?.DispatcherQueue.TryEnqueue(() => _ = CloseForUpdateAsync()), AppInfo.Version);
        var themes = new ThemeStore(Path.Combine(folder, "themes"));
        return new AppServices(_meross.Account, _tapo.Addresses.Length == 0 && _lanLights.All(p => p.Addresses.Length == 0) ? _meross.Bulbs : _bulbs,
            new OpenMeteoWeatherService(web),
            new SettingsStore(folder), new DeviceStatusReader(), TimeProvider.System, _meross.CheckConnection,
            new WindowsPlaces(new OpenMeteoPlaceSearch(web), new PlaceNames(web)), new SystemControls(() => _window?.Close(), () => _ = RestartAsync()), () => new MusicService(), new CoverReader(web), _updater,
            new BackupService(TimeProvider.System, themes),
            new TmdbPicksService(web, secrets),
            themes, _tapo, _lanLights);
    }

    /// <summary>Wakes once a minute, just after the minute changes.</summary>
    private void StartClock()
    {
        if (_model is null || _clock is null) return;
        // .NET remembers the time zone, and would miss a change made in Windows.
        TimeZoneInfo.ClearCachedData();
        _clock.Interval = _model.Tick() + TimeSpan.FromMilliseconds(50);
        _clock.Start();
    }

    private void OnWake()
    {
        _model?.Wake();
        StartClock();
    }

    /// <summary>Saves and disconnects first, then Windows opens Lumen again with the same options.</summary>
    private async Task RestartAsync()
    {
        await PrepareToCloseAsync("Lumen restarting");
        Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Join(" ", Environment.GetCommandLineArgs().Skip(1)));
    }

    /// <summary>The swap waits for Lumen to be gone, and opens the new version.</summary>
    private async Task CloseForUpdateAsync()
    {
        // Long enough to read what is about to happen. The swap waits for up to 30 seconds.
        await Task.Delay(TimeSpan.FromSeconds(3));
        await PrepareToCloseAsync("Lumen closing for an update");
        // Everything is saved and disconnected. Ending here skips the slow parts of closing a window.
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    private async Task PrepareToCloseAsync(string why)
    {
        Log.Info("App", why);
        _log?.Flush();
        Shell.Current?.StopMoving();
        _second?.Stop();
        _clock?.Stop();
        try { await Task.WhenAny(StopAsync(), Task.Delay(TimeSpan.FromSeconds(3))); }
        catch (Exception) { /* It is closing either way. */ }
    }

    private async Task StopAsync()
    {
        _updater?.Dispose();
        if (_model is not null) await _model.DisposeAsync();
        if (_bulbs is not null) await _bulbs.DisposeAsync();
        if (_tapo is not null) await _tapo.DisposeAsync();
        foreach (var provider in _lanLights) await provider.DisposeAsync();
        if (_meross is not null) await _meross.DisposeAsync();
        Log.Sink = null;
        _log?.Dispose();
    }

    private async void OnClosed(object sender, WindowEventArgs args)
    {
        // Written first, because Windows may not wait for the rest.
        Log.Info("App", "Lumen closed");
        _log?.Flush();
        Shell.Current?.StopMoving();
        _clock?.Stop();
        _second?.Stop();
        _wake?.Dispose();
        await StopAsync();
    }
}
