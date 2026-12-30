using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Presentation.Lights;
using Lumen.Services;

namespace Lumen.Presentation.Screens;

public enum AppState { Starting, SignedOut, Ready }

/// <param name="Longest">A service that has not connected by now has failed.</param>
/// <param name="ShowProblem">How long the starting screen explains a failure before opening.</param>
public sealed record StartTimes(TimeSpan Longest, TimeSpan ShowProblem);

/// <summary>The whole app: which screens there are, which one is showing, and the room controls beside them.</summary>
public sealed partial class AppViewModel : ObservableObject, IAsyncDisposable
{
    private static readonly TimeSpan WeatherEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WeatherRetry = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(30);

    private readonly StartTimes _times;
    private readonly List<StartService> _waiting = [.. Enum.GetValues<StartService>()];
    private List<StartService> _failed = [];
    private DateTimeOffset _retryAt;
    private bool _isRetrying;
    private readonly AppServices _services;
    private readonly IUiThread _ui;
    private readonly LightsController _lights;
    private readonly History _history;
    private readonly CancellationTokenSource _stop = new();
    private readonly WeatherScreenViewModel _weatherScreen;
    private readonly MusicScreenViewModel _musicScreen;
    private readonly MoviesScreenViewModel _moviesScreen;
    private readonly SystemScreenViewModel _systemScreen;
    private Settings _settings = new();
    private List<TileViewModel> _tiles = [];
    private IReadOnlyList<string> _lastLit = [];
    private Weather? _weather;
    private DateTimeOffset _nextWeather = DateTimeOffset.MinValue;
    private bool _loadingWeather;
    private int _weatherFailures;
    private bool _started;
    private bool _disposed;
    private Task _saving = Task.CompletedTask;

    public AppViewModel(AppServices services, IUiThread ui, StartTimes? times = null)
    {
        _times = times ?? new StartTimes(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(4));
        _services = services;
        _ui = ui;
        _history = new History(services.Time);
        _lights = new LightsController(services.Bulbs, ui);
        _lights.Changed += RefreshLights;
        _lights.ConnectionChanged += OnConnection;
        _lights.Edited += OnLightsEdited;
        _lights.Delivered += OnDelivered;
        _lights.FollowingChanged += KeepFollowing;
        services.Device.Changed += OnDeviceChanged;
        if (services.Updates is { } updates) updates.Changed += OnUpdatesChanged;
        Music = new MusicViewModel(services.Music, services.Covers, ui, services.Time, KeepSpeaker);
        Music.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MusicViewModel.IsOnHome)) ResizeHome();
            // A speaker was chosen or came back before the next try.
            if (e.PropertyName is nameof(MusicViewModel.IsFailed) && !Music.IsFailed) Recovered(StartService.Music);
        };
        Movies = new MoviesViewModel(services.Picks, ui, services.Time, _stop.Token, KeepStreamingServices);
        Home = new HomeViewModel(Weather, Status, Music);
        _weatherScreen = new WeatherScreenViewModel(Weather);
        _musicScreen = new MusicScreenViewModel(Music);
        _moviesScreen = new MoviesScreenViewModel(Movies);
        _systemScreen = new SystemScreenViewModel(this);
        Room = new LightControls("room", _lights, PanelBulbs, PanelBulbsToChange, marksColour: false, Palette.Colours);
        Themes = new ThemeViewModel(services.Themes ?? new BuiltInThemeStore(), ui, KeepTheme);
        Themes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ThemeViewModel.ActiveName)) OnPropertyChanged(nameof(ThemeText));
        };
        Screens = [Home, Routines, _musicScreen, _weatherScreen, _moviesScreen, _systemScreen];
        Status.Update(services.Device.Read());
        RefreshLights();
        Tick();
    }

    public ObservableCollection<ScreenViewModel> Screens { get; }
    public HomeViewModel Home { get; }
    public WeatherViewModel Weather { get; } = new();
    public MusicViewModel Music { get; }
    public MoviesViewModel Movies { get; }
    public ISystemControls System => _services.System;
    public StatusViewModel Status { get; } = new();
    public ThemeViewModel Themes { get; }
    /// <summary>The controls on the left. In Select mode they act on the ticked lights.</summary>
    public LightControls Room { get; }

    [ObservableProperty] public partial AppState State { get; private set; } = AppState.Starting;
    /// <summary>What the starting screen says it is doing, and how far along it is out of 100.</summary>
    [ObservableProperty] public partial string StartText { get; private set; } = "Loading settings";
    /// <summary>What could not connect. Empty when all is well.</summary>
    [ObservableProperty] public partial string StartProblem { get; private set; } = "";
    [ObservableProperty] public partial bool IsWeatherFailed { get; private set; }
    /// <summary>The first forecast for this place has not arrived yet.</summary>
    [ObservableProperty] public partial bool IsWeatherLoading { get; private set; }
    [ObservableProperty] public partial double StartProgress { get; private set; } = 10;
    [ObservableProperty] public partial string RoomText { get; private set; } = "";
    [ObservableProperty] public partial bool CanUseRoom { get; private set; }
    [ObservableProperty] public partial bool IsSelecting { get; private set; }
    [ObservableProperty] public partial bool IsEditing { get; private set; }
    [ObservableProperty] public partial bool CanUndo { get; private set; }
    [ObservableProperty] public partial bool CanRedo { get; private set; }
    /// <summary>The light whose panel is open after a press and hold.</summary>
    [ObservableProperty] public partial TileViewModel? OpenLight { get; private set; }

    /// <summary>The setup pages, while they are open.</summary>
    [ObservableProperty] public partial SetupViewModel? Setup { get; private set; }
    [ObservableProperty] public partial bool IsSettingsOpen { get; private set; }
    [ObservableProperty] public partial EditColoursViewModel? EditColours { get; private set; }
    [ObservableProperty] public partial TourStep? Tour { get; private set; }
    /// <summary>The sideways screens, when nothing else covers them.</summary>
    public bool IsMainShown => State == AppState.Ready && Setup is null && !IsSettingsOpen;

    public int ScreenCount => Screens.Count;

    /// <summary>The screen showing. A control may briefly ask for -1 while its list changes, which is ignored.</summary>
    public int ScreenIndex
    {
        get => _screenIndex;
        set
        {
            if (value < 0 || value >= Screens.Count) return;
            if (!SetProperty(ref _screenIndex, value)) return;
            OnScreenChanged();
        }
    }
    private int _screenIndex;

    public ScreenViewModel Screen => Screens[Math.Clamp(_screenIndex, 0, Screens.Count - 1)];
    public bool IsRoomShown => Screen is not SystemScreenViewModel;
    /// <summary>Select and edit are offered beside the page dots.</summary>
    public bool AreLightToolsShown => Screen is TilesScreenViewModel && !IsEditing;
    public bool IsPagerShown => !IsEditing;

    // ---- Starting and stopping ----

    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        Log.Info("App", "Starting");
        var ct = _stop.Token;
        Settings settings;
        try { settings = await _services.Settings.LoadAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Error("Settings", "Could not load settings. Using the defaults", e);
            settings = new Settings();
        }
        try { await Themes.ApplySavedAsync(settings.ThemeId, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        _ui.Post(() =>
        {
            _settings = settings;
            Movies.LoadServices(settings.StreamingServices);
            Room.SetColours(Palette.From(settings.Colours));
            _lights.UseFollowing(settings.Daylight);
            BuildTiles(settings.Lights);
            ArrangeScreens();
            RefreshRoutines();
            ScreenIndex = 0;
            RaiseSettings();
            StartProgress = 19;
            ShowWaiting();
            Tick();
        });

        // Nothing to connect to until setup has been done.
        if (settings.Lights.Count == 0)
        {
            try { await _services.Account.RestoreAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            // Setup asks for the sign in.
            catch (Exception e) { Log.Warning("Setup", "Could not check the saved sign in", e); }
            _ui.Post(() =>
            {
                State = _services.Account.IsSignedIn ? AppState.Ready : AppState.SignedOut;
                OpenSetup(SetupReason.First);
                Tick();
            });
            return;
        }

        var clock = Stopwatch.StartNew();
        var lights = Track(StartService.Lights, ConnectLightsAsync(), clock);
        var weather = Track(StartService.Weather, settings is { Latitude: { } y, Longitude: { } x } ? FetchWeatherAsync(y, x) : null, clock);
        var music = Track(StartService.Music, settings.SpeakerId is null ? null : ConnectMusicAsync(settings.SpeakerId), clock);
        bool[] worked;
        try { worked = await Task.WhenAll(lights, weather, music).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        var needsSignIn = !worked[0] && !_services.Account.IsSignedIn;
        List<StartService> failed = [.. Enum.GetValues<StartService>().Where(s => !worked[(int)s] && !(needsSignIn && s == StartService.Lights))];
        if (needsSignIn) Log.Warning("Setup", "Meross sign in is needed");
        if (failed.Count > 0)
        {
            var (problem, plan) = Describe(failed, hasMusic: settings.SpeakerId is not null);
            Log.Warning("App", $"{problem} {plan.TrimEnd('.')}");
            _ui.Post(() => (StartProblem, StartText) = (problem, plan));
            try { await Task.Delay(_times.ShowProblem, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
        _ui.Post(() =>
        {
            SetFailed(failed);
            State = needsSignIn ? AppState.SignedOut : AppState.Ready;
            if (needsSignIn) OpenSetup(SetupReason.SignInAgain);
            Movies.Tick();
            RunSchedules();
        });
    }

    private enum StartService { Lights, Weather, Music }

    /// <summary>Two lines for the starting screen: what failed, and what Lumen will do.</summary>
    private static (string Problem, string Plan) Describe(IReadOnlyList<StartService> failed, bool hasMusic)
    {
        string[] names = [.. failed.Select(s => s switch { StartService.Lights => "Meross", StartService.Weather => "the weather", _ => "YouTube Music" })];
        var list = names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];
        var (lights, music) = (!failed.Contains(StartService.Lights), hasMusic && !failed.Contains(StartService.Music));
        var plan = failed is [StartService.Weather] ? "Starting without weather..."
            : lights ? "Starting in lights only mode..."
            : music ? "Starting in music only mode..."
            : "Starting in limited mode...";
        return ($"Failed to connect to {list}.", plan);
    }

    /// <summary>Moves the bar when a service has connected or failed, and names one still being waited for.</summary>
    /// <param name="work">Null when the service has not been set up, so there is nothing to connect to.</param>
    private async Task<bool> Track(StartService service, Task<bool>? work, Stopwatch clock)
    {
        var worked = work is null || await AttemptAsync(service, work, clock).ConfigureAwait(false);
        _ui.Post(() =>
        {
            _waiting.Remove(service);
            StartProgress = 100 - 27 * _waiting.Count;
            ShowWaiting();
        });
        return worked;
    }

    /// <summary>Waits for one service to connect and logs how it went and how long it took.</summary>
    private async Task<bool> AttemptAsync(StartService service, Task<bool> work, Stopwatch clock)
    {
        bool worked;
        Exception? error = null;
        try { worked = await work.WaitAsync(_times.Longest, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { throw; }
        catch (Exception e) { (worked, error) = (false, e); }
        var took = clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        if (worked) Log.Info(AreaOf(service), $"Connected in {took}");
        else Log.Warning(AreaOf(service), $"Failed to connect after {took}", error);
        return worked;
    }

    private static string AreaOf(StartService service) =>
        service switch { StartService.Lights => "Lights", StartService.Weather => "Weather", _ => "Music" };

    private void ShowWaiting() => StartText = _waiting.Count == 0 ? "Ready" : _waiting[0] switch
    {
        StartService.Lights => "Connecting to your lights",
        StartService.Weather => "Getting the weather",
        _ => "Connecting to YouTube Music",
    };

    private async Task<bool> ConnectLightsAsync()
    {
        if (!await _services.Account.RestoreAsync(_stop.Token).ConfigureAwait(false))
        {
            Log.Warning("Lights", "There is no saved Meross sign in");
            return false;
        }
        return await LoadLightsAsync().ConfigureAwait(false);
    }

    private Task<bool> ConnectMusicAsync(string speakerId)
    {
        var done = new TaskCompletionSource<bool>();
        _ui.Post(async () => done.TrySetResult(await Music.ConnectAsync(speakerId, _times.Longest)));
        return done.Task;
    }

    /// <summary>A failed service is switched off and tried again every 30 minutes.</summary>
    private void SetFailed(IReadOnlyList<StartService> failed)
    {
        _failed = [.. failed];
        _retryAt = _services.Time.GetUtcNow() + RetryEvery;
        if (failed.Count > 0)
        {
            var due = TimeZoneInfo.ConvertTime(_retryAt, _services.Time.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture);
            Log.Info("App", $"Switched off: {string.Join(", ", failed.Select(AreaOf))}. Next try at {due}");
        }
        _lights.IsDisabled = failed.Contains(StartService.Lights);
        Music.SetFailed(failed.Contains(StartService.Music));
        IsWeatherFailed = failed.Contains(StartService.Weather);
        // Before Lumen opens the most useful screen is the one that shows. Later on the screen in use stays.
        ArrangeScreens();
        if (State == AppState.Starting) ScreenIndex = 0;
        RefreshLights();
    }

    private void RetryFailed()
    {
        if (_failed.Count == 0 || _isRetrying || State != AppState.Ready || _services.Time.GetUtcNow() < _retryAt) return;
        _isRetrying = true;
        _ = RetryAsync([.. _failed]);
    }

    private async Task RetryAsync(IReadOnlyList<StartService> services)
    {
        async Task<bool> Try(StartService service)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                return await AttemptAsync(service, service switch
                {
                    StartService.Lights => ConnectLightsAsync(),
                    StartService.Weather => _settings is { Latitude: { } y, Longitude: { } x } ? FetchWeatherAsync(y, x) : Task.FromResult(true),
                    _ => _settings.SpeakerId is { } id ? ConnectMusicAsync(id) : Task.FromResult(true),
                }, clock).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e)
            {
                Log.Warning(AreaOf(service), "The retry failed", e);
                return false;
            }
        }

        Log.Info("App", $"Trying again: {string.Join(", ", services.Select(AreaOf))}");
        var worked = await Task.WhenAll(services.Select(Try)).ConfigureAwait(false);
        if (_stop.IsCancellationRequested) return;
        _ui.Post(() =>
        {
            _isRetrying = false;
            SetFailed([.. services.Where((s, i) => !worked[i] && _failed.Contains(s))]);
            RunSchedules();
        });
    }

    private void Recovered(StartService service)
    {
        if (!_failed.Contains(service)) return;
        Log.Info(AreaOf(service), "Working again");
        SetFailed([.. _failed.Where(s => s != service)]);
    }

    /// <summary>The device woke up. Finds a dead connection sooner and catches the clock up.</summary>
    public void Wake()
    {
        Log.Info("App", "Woke up");
        _services.CheckConnection();
        Tick();
    }

    /// <summary>Brings the clock, greeting and weather up to date. Returns how long until it is needed again.</summary>
    public TimeSpan Tick()
    {
        var now = _services.Time.GetLocalNow();
        Home.TimeAndDate = Clock.Line(now);
        Home.Greeting = _settings.ShowGreeting ? Greeting.ForTime(now) : "";
        Status.Update(_services.Device.Read());
        _lights.SetDaylight(Daylight.Warmth(now, _settings.Latitude, _settings.Longitude));
        UpdateWeather(now);
        Music.Tick();
        // Never waited for, so a slow answer cannot hold up the start.
        if (State != AppState.Starting) Movies.Tick();
        RetryFailed();
        RunSchedules();
        ResizeHome();
        return TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _services.Device.Changed -= OnDeviceChanged;
        if (_services.Updates is { } updates) updates.Changed -= OnUpdatesChanged;
        await _stop.CancelAsync().ConfigureAwait(false);
        Setup?.Close();
        await Music.DisposeAsync().ConfigureAwait(false);
        await _lights.DisposeAsync().ConfigureAwait(false);
        await _saving.ConfigureAwait(false);
    }

    // ---- Moving between screens ----

    public void ShowSystem()
    {
        // Setup has to be finished first.
        if (Setup is { Reason: SetupReason.First or SetupReason.SignInAgain }) return;
        CloseColours();
        if (Setup is not null) CloseSetup();
        IsSettingsOpen = false;
        ScreenIndex = Screens.IndexOf(_systemScreen);
    }

    /// <summary>From the weather or the music on Home.</summary>
    public void OpenPage(AppPage page)
    {
        if (!IsEditing) ScreenIndex = Screens.IndexOf(ScreenOf(page));
    }

    public IReadOnlyList<PageChoice> Pages => [.. PageOrder.From(_settings.PageOrder).Select(PageOrder.Describe)];
    public string PagesText => string.Join(", ", Pages.Select(p => p.Title));

    public void KeepPageOrder(IEnumerable<AppPage> pages)
    {
        _settings = _settings with { PageOrder = [.. pages.Select(p => p.ToString())] };
        ArrangeScreens();
        RaiseSettings();
        Save();
        Log.Info("Settings", $"Page order changed: {PagesText}");
    }

    partial void OnStateChanged(AppState value) => OnPropertyChanged(nameof(IsMainShown));
    partial void OnSetupChanged(SetupViewModel? value) => OnPropertyChanged(nameof(IsMainShown));
    partial void OnIsSettingsOpenChanged(bool value) => OnPropertyChanged(nameof(IsMainShown));

    // ---- Setup, settings and the tour ----

    public void OpenSettings()
    {
        Log.Info("App", "Opened settings");
        CloseLight();
        Music.LookForSpeakers();
        RaiseSettings();
        IsSettingsOpen = true;
    }

    public void CloseSettings()
    {
        Log.Info("App", "Closed settings");
        IsSettingsOpen = false;
    }
    public void ChangeLights() => OpenSetup(SetupReason.Lights);
    public void ChangePlace() => OpenSetup(SetupReason.Place);

    public async Task SignOutAsync()
    {
        try
        {
            await _services.Account.SignOutAsync(_stop.Token).ConfigureAwait(false);
            Log.Info("Setup", "Signed out of Meross");
        }
        // The saved login is gone either way.
        catch (Exception e) { Log.Warning("Setup", "Sign out did not finish", e); }
        _ui.Post(() =>
        {
            State = AppState.SignedOut;
            if (Setup is null) OpenSetup(SetupReason.SignInAgain);
        });
    }

    public string LightsText
    {
        get
        {
            var lights = _settings.Lights.Sum(l => l.BulbIds.Count);
            var groups = _settings.Lights.Count(l => l.IsGroup);
            return $"{lights} {(lights == 1 ? "light" : "lights")} · {groups} {(groups == 1 ? "group" : "groups")}";
        }
    }

    /// <summary>Null when this copy cannot update itself.</summary>
    public IUpdates? Updates => _services.Updates;
    public string UpdatesText => _services.Updates?.Status ?? "Off";
    private void OnUpdatesChanged(object? sender, EventArgs e) => _ui.Post(() => 
    {
        OnPropertyChanged(nameof(UpdatesText));
        OnPropertyChanged(nameof(IsClosingForUpdate));
    });
    /// <summary>The new version is ready, and Lumen is about to close and open again.</summary>
    public bool IsClosingForUpdate => _services.Updates?.Progress is { IsClosing: true };

    public string PlaceText => _settings.PlaceName ?? "Not set";
    public bool HasPlace => _settings is { Latitude: not null, Longitude: not null };
    public string ThemeText => Themes.ActiveName;
    public ILocalBulbSetup? TapoSetup => _services.TapoSetup;
    public ILanBulbSetup? LanSetup(string id) => _services.LanSetups?.FirstOrDefault(p => p.Id == id);
    public bool IsMerossSignedIn => _services.Account.IsSignedIn;
    public string AccountText => _services.Account.Email ?? (IsMerossSignedIn ? "Signed in" : "Signed out");
    public void ReconnectMeross() => OpenSetup(SetupReason.SignInAgain);

    // Snapshot individual backends rather than the aggregate room status. No network request or secret read.
    public IReadOnlyList<LightingProviderSummary> LightingProviders
    {
        get
        {
            var composite = _services.Bulbs as CompositeBulbService;
            var providers = new List<LightingProviderSummary>
            {
                new("meross", "Meross", "Cloud account", IsMerossSignedIn
                    ? composite?.ProviderStatus("") ?? _services.Bulbs.Status : ConnectionStatus.SignedOut,
                    IsMerossSignedIn, IsMerossSignedIn ? AccountText : "Sign in to Meross", IsMerossSignedIn ? "Manage" : "Sign in")
            };
            if (TapoSetup is { } tapo)
            {
                var count = tapo.Addresses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
                providers.Add(new("tapo", "Tapo", "Local network · experimental", composite?.ProviderStatus("tapo") ?? ConnectionStatus.SignedOut,
                    count > 0, count == 0 ? "Add compatible bulbs" : $"{count} configured {(count == 1 ? "bulb" : "bulbs")}", count > 0 ? "Manage" : "Connect"));
            }
            foreach (var lan in _services.LanSetups ?? [])
            {
                var count = lan.Addresses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
                providers.Add(new(lan.Id, lan.Name, "Local network · experimental", composite?.ProviderStatus(lan.Id) ?? ConnectionStatus.SignedOut,
                    count > 0, count == 0 ? "Add compatible bulbs" : $"{count} configured {(count == 1 ? "bulb" : "bulbs")}", count > 0 ? "Manage" : "Connect"));
            }
            return providers;
        }
    }

    public bool DimScreen
    {
        get => _settings.DimScreen;
        set
        {
            if (value == _settings.DimScreen) return;
            _settings = _settings with { DimScreen = value };
            Log.Info("Settings", $"Dim screen {(value ? "on" : "off")}");
            Save();
            OnPropertyChanged();
        }
    }

    public bool StartsWithWindows
    {
        get => _services.System.StartsWithWindows;
        set
        {
            if (value == _services.System.StartsWithWindows) return;
            _services.System.StartsWithWindows = value;
            Log.Info("Settings", $"Start with Windows {(value ? "on" : "off")}");
            OnPropertyChanged();
        }
    }

    private void RaiseSettings()
    {
        OnPropertyChanged(nameof(LightsText));
        OnPropertyChanged(nameof(PlaceText));
        OnPropertyChanged(nameof(HasPlace));
        OnPropertyChanged(nameof(PagesText));
        OnPropertyChanged(nameof(ThemeText));
        OnPropertyChanged(nameof(AccountText));
        OnPropertyChanged(nameof(DimScreen));
        OnPropertyChanged(nameof(StartsWithWindows));
    }

    private void OpenSetup(SetupReason reason)
    {
        Setup?.Close();
        Setup = new SetupViewModel(reason, _services, _ui, _lights, _settings, FinishSetup, HasBackup ? path => RestoreBackupAsync(path) : null);
    }

    private void CloseSetup()
    {
        Setup?.Close();
        Setup = null;
    }

    private void FinishSetup(Settings? settings)
    {
        var reason = Setup!.Reason;
        Setup = null;
        if (settings is not null)
        {
            var moved = settings.Latitude != _settings.Latitude || settings.Longitude != _settings.Longitude;
            var renamed = !settings.BulbNames.OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual(_settings.BulbNames.OrderBy(p => p.Key, StringComparer.Ordinal));
            // Only what setup asks about, so nothing changed meanwhile is lost.
            _settings = _settings with
            {
                Lights = settings.Lights, BulbNames = settings.BulbNames,
                PlaceName = settings.PlaceName, Latitude = settings.Latitude, Longitude = settings.Longitude,
            };
            if (moved)
            {
                (_weather, _nextWeather, _weatherFailures) = (null, DateTimeOffset.MinValue, 0);
                Log.Info("Settings", "Weather location changed");
            }
            if (reason != SetupReason.Place) Log.Info("Settings", $"Lights saved: {LightsText.Replace(" ·", ",")}");
            if (renamed) _tiles = [];
            BuildTiles(_settings.Lights);
            Tick();
            Save();
            RaiseSettings();
        }
        if (reason is SetupReason.Lights or SetupReason.Place) return;
        State = AppState.Ready;
        IsSettingsOpen = false;
        ScreenIndex = Screens.IndexOf(Home);
        _ = LoadLightsAsync();
        if (reason != SetupReason.First) return;
        Log.Info("Setup", "Setup finished");
        StartsWithWindows = true;
        StartTour();
    }

    public void StartTour()
    {
        Log.Info("App", "Started the tour");
        IsSettingsOpen = false;
        if (IsEditing) StopEditing();
        if (IsSelecting) StopSelecting();
        ShowTour(0);
    }

    public void NextTourStep()
    {
        if (Tour is not { } step) return;
        if (step.IsLast) EndTour();
        else ShowTour(step.Number);
    }

    public void PreviousTourStep()
    {
        if (Tour is { HasBack: true } step) ShowTour(step.Number - 2);
    }

    public void EndTour()
    {
        Log.Info("App", "Ended the tour");
        Tour = null;
        ScreenIndex = Screens.IndexOf(Home);
    }

    private void ShowTour(int index)
    {
        var step = TourStep.All[index];
        ScreenIndex = Screens.IndexOf(step.Target switch
        {
            TourTarget.Weather => _weatherScreen,
            TourTarget.Music => _musicScreen,
            TourTarget.System => _systemScreen,
            _ => Home,
        });
        Tour = step;
    }

    // ---- Colours ----

    public void OpenColours()
    {
        CloseLight();
        Log.Info("App", "Opened colour editing");
        EditColours = new EditColoursViewModel(Palette.From(_settings.Colours), _services.Time, UseColours);
    }

    public void CloseColours() => EditColours = null;

    private void UseColours(IReadOnlyList<Rgb> colours)
    {
        _settings = _settings with { Colours = [.. colours.Select(c => c.Hex)] };
        Log.Info("Settings", "Colours changed");
        Room.SetColours(colours);
        foreach (var tile in _tiles) tile.SetColours(colours);
        Save();
    }

    private void KeepSpeaker(string speakerId)
    {
        _settings = _settings with { SpeakerId = speakerId };
        Save();
    }

    private void KeepFollowing()
    {
        _settings = _settings with { Daylight = _lights.Following };
        Save();
    }

    public void KeepTheme(string id)
    {
        var stored = string.IsNullOrWhiteSpace(id) || string.Equals(id.Trim(), BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase)
            ? null
            : id.Trim();
        if (string.Equals(_settings.ThemeId, stored, StringComparison.Ordinal)) return;
        _settings = _settings with { ThemeId = stored };
        Log.Info("Settings", $"Theme chosen: {stored ?? "default"}");
        OnPropertyChanged(nameof(ThemeText));
        Save();
    }

    private void Save() => _saving = SaveAsync(_saving, _settings);

    private void OnScreenChanged()
    {
        Log.Info("App", $"Showing {Screen.GetType().Name.Replace("ScreenViewModel", "").Replace("ViewModel", "")}, page {ScreenIndex + 1} of {Screens.Count}");
        CloseLight();
        CloseColours();
        if (IsEditing && Screen != Home) StopEditing();
        if (IsSelecting && Screen is not TilesScreenViewModel) StopSelecting();
        RaiseScreenProperties();
    }

    private void RaiseScreenProperties()
    {
        OnPropertyChanged(nameof(Screen));
        OnPropertyChanged(nameof(IsRoomShown));
        OnPropertyChanged(nameof(AreLightToolsShown));
        OnPropertyChanged(nameof(IsPagerShown));
    }

    // ---- Lights ----

    /// <summary>A tap on a tile. In Select mode the grid ticks it instead, through <see cref="SetSelected"/>.</summary>
    /// <param name="disc">The light that was tapped in a group, or null for the whole tile.</param>
    public void Tap(TileViewModel tile, int? disc = null)
    {
        if (!IsEditing && !IsSelecting && OpenLight is null && !_lights.IsDisabled) tile.Toggle(disc);
    }

    /// <summary>A press and hold on a tile. Does nothing while selecting or editing.</summary>
    public bool Hold(TileViewModel tile)
    {
        if (IsEditing || IsSelecting || OpenLight is not null || _lights.IsDisabled) return false;
        tile.Open(Room.ModeIndex);
        Log.Info("Lights", $"Opened {tile.Light.Name}");
        OpenLight = tile;
        return true;
    }

    public void CloseLight() => OpenLight = null;

    /// <summary>Whether this tile can be dragged onto another. It has to be a light whose look is known.</summary>
    public bool CanCopyFrom(TileViewModel from) =>
        !IsEditing && !IsSelecting && !_lights.IsDisabled && !from.HasProblem && from.Status.Length > 0;

    public bool CanCopy(TileViewModel from, TileViewModel to) => from != to && !to.HasProblem && CanCopyFrom(from);

    /// <summary>
    /// One tile was dropped on another, which takes its colour or white and its brightness. An unlit light
    /// turns the other off. A group gives the look its tile shows, and every bulb in a group takes it.
    /// </summary>
    public void Copy(TileViewModel from, TileViewModel to)
    {
        if (!CanCopy(from, to)) return;
        var look = _lights.Look(from.Light.BulbIds);
        var change = !look.IsOn ? new LightChange { IsOn = false }
            : look.Mode == LightMode.White ? new LightChange { IsOn = true, Brightness = look.Brightness, Warmth = look.Warmth }
            : new LightChange { IsOn = true, Brightness = look.Brightness, Colour = (look.Colour.R, look.Colour.G, look.Colour.B) };
        Log.Info("Lights", $"Copied the look of {from.Light.Name} to {to.Light.Name}");
        _lights.Change("copy:" + to.Id, to.Light.BulbIds, change);
    }

    public void ToggleSelecting()
    {
        if (IsSelecting) StopSelecting();
        else if (!IsEditing)
        {
            IsSelecting = true;
            Log.Info("App", "Selecting lights");
            RefreshRoom();
        }
    }

    /// <summary>The ticks on one screen changed.</summary>
    public void SetSelected(IEnumerable<TileViewModel> added, IEnumerable<TileViewModel> removed)
    {
        if (!IsSelecting) return;
        foreach (var tile in added) tile.IsSelected = true;
        foreach (var tile in removed) tile.IsSelected = false;
        RefreshRoom();
    }

    private void StopSelecting()
    {
        IsSelecting = false;
        foreach (var tile in _tiles) tile.IsSelected = false;
        RefreshRoom();
    }

    private IReadOnlyList<string> PanelBulbs() =>
        [.. _tiles.Where(t => !IsSelecting || t.IsSelected).SelectMany(t => t.Light.BulbIds).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Ticked lights all change. For the whole room only lit bulbs change, so a slide does not turn on every light.
    /// When the room is off it brings back what was lit last, or everything.
    /// </summary>
    private IReadOnlyList<string> PanelBulbsToChange()
    {
        var all = PanelBulbs();
        if (IsSelecting) return all;
        var lit = all.Where(_lights.IsLit).ToList();
        if (lit.Count > 0) return lit;
        var last = _lastLit.Where(all.Contains).ToList();
        return last.Count > 0 ? last : all;
    }

    private void RefreshLights()
    {
        foreach (var tile in _tiles) tile.Refresh();
        RefreshRoom();
        RefreshRoutines();
    }

    private void RefreshRoom()
    {
        if (!IsSelecting)
        {
            var lit = PanelBulbs().Where(_lights.IsLit).ToList();
            if (lit.Count > 0) _lastLit = lit;
        }
        Room.Refresh();
        CanUseRoom = PanelBulbs().Count > 0 && !_lights.IsDisabled;
        RoomText = IsSelecting ? $"{_tiles.Count(t => t.IsSelected)} selected" : Room.IsOn ? "Room on" : "Room off";
    }

    private void OnConnection(ConnectionStatus status)
    {
        // Before the saved sign in has been checked, signed out only means not started yet.
        if (State == AppState.Starting) return;
        State = status == ConnectionStatus.SignedOut ? AppState.SignedOut : AppState.Ready;
        if (status == ConnectionStatus.SignedOut) Log.Warning("Setup", "Meross sign in is needed");
        // Meross ended the sign in, so it has to be done again.
        if (status == ConnectionStatus.SignedOut && Setup is not { Reason: SetupReason.First or SetupReason.SignInAgain })
        {
            Tour = null;
            OpenSetup(_settings.Lights.Count == 0 ? SetupReason.First : SetupReason.SignInAgain);
        }
        // It came back by itself before the next try.
        if (status == ConnectionStatus.Connected)
        {
            Recovered(StartService.Lights);
            _ = LoadLightsAsync();
        }
    }

    /// <summary>False when Meross could not be reached.</summary>
    private async Task<bool> LoadLightsAsync()
    {
        var worked = true;
        // The bulbs have to be listed once before they can be read.
        try { await _services.Bulbs.GetBulbsAsync(_stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        catch (Exception e)
        {
            Log.Warning("Lights", "Could not list the lights", e);
            // An incomplete inventory must not prevent an already-connected secondary provider from working.
            worked = _services.Bulbs is CompositeBulbService && _services.Bulbs.Status == ConnectionStatus.Connected;
        }
        var read = new TaskCompletionSource();
        _ui.Post(async () =>
        {
            try { await _lights.ReadAsync(_tiles.SelectMany(t => t.Light.BulbIds)); }
            finally { read.TrySetResult(); }
        });
        await read.Task.ConfigureAwait(false);
        // The lights may have come back just after a routine was due.
        if (worked) _ui.Post(RunSchedules);
        return worked;
    }

    private void BuildTiles(IReadOnlyList<Light> lights)
    {
        if (lights.Count == _tiles.Count && lights.Zip(_tiles).All(p => Same(p.First, p.Second.Light))) return;
        CloseLight();
        var colours = Palette.From(_settings.Colours);
        _tiles = [.. lights.Select(l => _tiles.Find(t => Same(l, t.Light)) ?? new TileViewModel(l, _lights, colours, _settings.BulbNames))];
        ArrangeScreens();
        RefreshLights();
    }

    private static bool Same(Light a, Light b) => a.Id == b.Id && a.Name == b.Name && a.BulbIds.SequenceEqual(b.BulbIds);

    /// <summary>The pinned lights that still exist. With none chosen, the first six.</summary>
    private IReadOnlyList<string> Pinned()
    {
        var pinned = _settings.PinnedLightIds.Distinct().Where(id => _tiles.Exists(t => t.Id == id)).ToList();
        if (pinned.Count == 0) pinned = [.. _tiles.Select(t => t.Id)];
        return [.. pinned.Take(TilesScreenViewModel.TilesPerScreen)];
    }

    /// <summary>Puts the pages in the chosen order. Without lights the music comes first.</summary>
    private void PutPagesInOrder()
    {
        var isMusicFirst = _lights.IsDisabled && !Music.IsFailed && _settings.SpeakerId is not null;
        var lights = Screens.OfType<LightsViewModel>().ToList();
        var wanted = PageOrder.From(_settings.PageOrder).OrderBy(p => isMusicFirst && p == AppPage.Music ? 0 : 1)
            .SelectMany(p => p == AppPage.Home ? [Home, .. lights] : new[] { ScreenOf(p) }).ToList();
        for (var i = 0; i < wanted.Count; i++)
        {
            if (Screens[i] == wanted[i]) continue;
            Screens.Remove(wanted[i]);
            Screens.Insert(i, wanted[i]);
        }
    }

    private ScreenViewModel ScreenOf(AppPage page) => page switch
    {
        AppPage.Routines => Routines,
        AppPage.Music => _musicScreen,
        AppPage.Weather => _weatherScreen,
        AppPage.Movies => _moviesScreen,
        AppPage.System => _systemScreen,
        _ => Home,
    };

    private void KeepStreamingServices(IReadOnlyList<string> services)
    {
        Log.Info("Settings", $"Streaming services chosen: {(services.Count == 0 ? "none" : string.Join(", ", services))}");
        _settings = _settings with { StreamingServices = [.. services] };
        Save();
    }

    /// <summary>Pinned lights go on Home. The rest fill as many lights screens as they need, six on each.</summary>
    private void ArrangeScreens()
    {
        var current = Screen;
        var pinned = Pinned();
        Home.Show([.. pinned.Select(id => _tiles.First(t => t.Id == id))]);
        var pages = _tiles.Where(t => !pinned.Contains(t.Id)).Chunk(TilesScreenViewModel.TilesPerScreen).ToList();
        var screens = Screens.OfType<LightsViewModel>().ToList();
        for (var i = 0; i < pages.Count; i++)
        {
            LightsViewModel screen;
            if (i < screens.Count) screen = screens[i];
            else Screens.Insert(Screens.IndexOf(Home) + 1 + i, screen = new LightsViewModel());
            screen.Show(pages[i]);
            screen.Resize();
        }
        for (var i = screens.Count - 1; i >= pages.Count; i--) Screens.Remove(screens[i]);
        PutPagesInOrder();

        OnPropertyChanged(nameof(ScreenCount));
        // Stay on the same screen even though its number may have changed.
        var index = Math.Max(0, Screens.IndexOf(current));
        if (index != _screenIndex)
        {
            _screenIndex = index;
            RaiseScreenProperties();
        }
        // Raised even when unchanged, because a control can lose its place while its list changes.
        OnPropertyChanged(nameof(ScreenIndex));
        ResizeHome();
    }

    // ---- Undo and redo ----

    private void OnLightsEdited(LightsChanged change)
    {
        _history.Add(change);
        RefreshHistory();
    }

    public void Undo()
    {
        _history.Undo(_lights.Restore, ShowLayout);
        RefreshHistory();
    }

    public void Redo()
    {
        _history.Redo(_lights.Restore, ShowLayout);
        RefreshHistory();
    }

    /// <summary>Goes to Home first, so an undone Home edit is always seen.</summary>
    private void ShowLayout(HomeLayout layout)
    {
        ScreenIndex = Screens.IndexOf(Home);
        UseLayout(layout);
    }

    private void RefreshHistory() => (CanUndo, CanRedo) = (_history.CanUndo, _history.CanRedo);

    // ---- Editing Home ----

    public bool ShowWeather
    {
        get => _settings.ShowWeather;
        set
        {
            if (value != _settings.ShowWeather) EditLayout(Layout() with { ShowWeather = value });
        }
    }

    public void StartEditing()
    {
        if (IsSelecting) StopSelecting();
        CloseLight();
        ScreenIndex = Screens.IndexOf(Home);
        SetEditing(true);
    }

    public void StopEditing() => SetEditing(false);

    /// <summary>Tiles on Home were dragged into a new order.</summary>
    public void KeepOrder()
    {
        var order = Home.Tiles.Select(t => t.Id).ToList();
        if (!order.SequenceEqual(Pinned())) EditLayout(Layout() with { Pinned = order });
    }

    public ChooseLightsViewModel ChooseLights() => new(_tiles, Pinned());

    public void KeepChoice(ChooseLightsViewModel choice)
    {
        // With nothing pinned Home would fill itself again, so an empty choice changes nothing.
        if (choice.Pinned.Count > 0 && !choice.Pinned.SequenceEqual(Pinned())) EditLayout(Layout() with { Pinned = choice.Pinned });
    }

    private HomeLayout Layout() => new(Pinned(), _settings.ShowWeather);

    private void EditLayout(HomeLayout layout)
    {
        _history.Add(Layout(), layout);
        UseLayout(layout);
        RefreshHistory();
    }

    private void UseLayout(HomeLayout layout)
    {
        _settings = _settings with { PinnedLightIds = layout.Pinned, ShowWeather = layout.ShowWeather };
        Log.Info("Settings", $"Home changed: {layout.Pinned.Count} lights pinned, weather {(layout.ShowWeather ? "shown" : "hidden")}");
        ArrangeScreens();
        foreach (var tile in _tiles) tile.IsEditing = IsEditing && Home.Tiles.Contains(tile);
        OnPropertyChanged(nameof(ShowWeather));
        Tick();
        Save();
    }

    private async Task SaveAsync(Task previous, Settings settings)
    {
        await previous.ConfigureAwait(false);
        try
        {
            await _services.Settings.SaveAsync(settings, CancellationToken.None).ConfigureAwait(false);
            Log.Info("Settings", "Saved");
        }
        // Kept on screen until Lumen closes.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Settings", "Could not save settings", e); }
    }

    private void SetEditing(bool editing)
    {
        if (editing != IsEditing) Log.Info("App", editing ? "Editing Home" : "Finished editing Home");
        IsEditing = Home.IsEditing = editing;
        foreach (var tile in _tiles) tile.IsEditing = editing && Home.Tiles.Contains(tile);
        RaiseScreenProperties();
    }

    // ---- Weather, battery and Wi-Fi ----

    private void OnDeviceChanged(object? sender, EventArgs e) => _ui.Post(() =>
    {
        Status.Update(_services.Device.Read());
        ResizeHome();
    });

    private void ResizeHome()
    {
        IsWeatherLoading = HasPlace && _loadingWeather && !Weather.HasForecast;
        Home.IsWeatherShown = _settings.ShowWeather && Weather.HasForecast;
        Home.IsMusicShown = Music.IsOnHome;
        Home.Resize();
    }

    private void UpdateWeather(DateTimeOffset now)
    {
        if (_weather is not null) Weather.Show(_weather, now);
        if (_loadingWeather || _disposed || now < _nextWeather || State == AppState.Starting) return;
        if (_settings is not { Latitude: { } latitude, Longitude: { } longitude }) return;
        _loadingWeather = true;
        _ = FetchWeatherAsync(latitude, longitude);
    }

    /// <summary>False when there is no new forecast.</summary>
    private async Task<bool> FetchWeatherAsync(double latitude, double longitude)
    {
        Weather? weather;
        Exception? error = null;
        try { weather = await _services.Weather.GetAsync(latitude, longitude, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return false; }
        // The last forecast stays up and another try follows.
        catch (Exception e) { (weather, error) = (null, e); }
        _ui.Post(() =>
        {
            var now = _services.Time.GetLocalNow();
            _loadingWeather = false;
            _nextWeather = now + (weather is not null ? WeatherEvery : IsWeatherFailed ? RetryEvery : WeatherRetry);
            NoteWeather(weather, error, _nextWeather - now);
            if (weather is null)
            {
                ResizeHome();
                return;
            }
            Recovered(StartService.Weather);
            _weather = weather;
            Weather.Show(weather, now);
            ResizeHome();
        });
        return weather is not null;
    }

    private void NoteWeather(Weather? weather, Exception? error, TimeSpan next)
    {
        if (weather is null)
        {
            _weatherFailures++;
            Log.Warning("Weather", $"Could not get the weather. Trying again in {(int)next.TotalMinutes} minutes", error);
            return;
        }
        Log.Info("Weather", _weatherFailures == 0 ? "Weather fetched" : $"Weather fetched after {_weatherFailures} failed {(_weatherFailures == 1 ? "try" : "tries")}");
        _weatherFailures = 0;
    }
}
