using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Lumen.App.Controls;
using Lumen.App.Screens;
using Lumen.Core;
using Lumen.Core.Theming;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;
using Lumen.Presentation.Screens;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Point = Windows.Foundation.Point;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: coordinates WinUI 3 theme resources, layout chrome, typography, card materials and light indicator styling around Shell.
/// </summary>
internal sealed class ShellLayoutHost
{
    private const double DefaultEdge = 32;
    private const double DefaultBottomEdge = 33;
    private const double DefaultStripHeight = 48;
    private const double TabBarHeight = 56;
    private const DynamicallyAccessedMemberTypes KeptMakers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;
    private const string AcrylicLayerTag = "LumenThemeAcrylicLayer";

    private sealed class ValueBox<T>(T value)
    {
        public T Value { get; } = value;
    }

    private sealed class TextSnapshot
    {
        public required FontFamily FontFamily { get; init; }
        public required double FontSize { get; init; }
        public required Windows.UI.Text.FontWeight FontWeight { get; init; }
        public required int CharacterSpacing { get; init; }
        public required HorizontalAlignment HorizontalAlignment { get; init; }
        public required Visibility Visibility { get; init; }
        public required Transform? RenderTransform { get; init; }
        public required Point RenderTransformOrigin { get; init; }
        public bool ModifiedFontSize { get; set; }
        public bool ModifiedFont { get; set; }
    }

    private sealed class SurfaceSnapshot
    {
        public required Thickness BorderThickness { get; init; }
        public required CornerRadius CornerRadius { get; init; }
    }

    private sealed class HomeHeaderSnapshot
    {
        public required GridLength Row0 { get; init; }
        public required GridLength Row1 { get; init; }
    }

    private sealed class DiscWatcher
    {
        private readonly ShellLayoutHost _host;
        public LightDiscs Discs { get; }
        public TileViewModel? Tile { get; private set; }
        private bool _attached;
        private bool _tileSubscribed;

        public DiscWatcher(ShellLayoutHost host, LightDiscs discs)
        {
            _host = host;
            Discs = discs;
            Attach();
            SyncTile(discs.Tile);
        }

        public void SyncTile(TileViewModel? tile)
        {
            if (!ReferenceEquals(Tile, tile))
            {
                UnsubscribeTile();
                Tile = tile;
            }
            if (_attached && Tile is not null && !_tileSubscribed)
            {
                Tile.PropertyChanged += OnTileChanged;
                _tileSubscribed = true;
            }
        }

        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            Discs.SizeChanged += OnSizeChanged;
            Discs.Loaded += OnLoaded;
            Discs.Unloaded += OnUnloaded;
            if (Tile is not null && !_tileSubscribed)
            {
                Tile.PropertyChanged += OnTileChanged;
                _tileSubscribed = true;
            }
        }

        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            Discs.SizeChanged -= OnSizeChanged;
            Discs.Loaded -= OnLoaded;
            Discs.Unloaded -= OnUnloaded;
            UnsubscribeTile();
        }

        private void UnsubscribeTile()
        {
            if (!_tileSubscribed || Tile is null) return;
            Tile.PropertyChanged -= OnTileChanged;
            _tileSubscribed = false;
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e) => _host.OnLightDiscsChanged();
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SyncTile(Discs.Tile);
            _host.OnLightDiscsChanged();
        }
        private void OnUnloaded(object sender, RoutedEventArgs e) => UnsubscribeTile();
        private void OnTileChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TileViewModel.Discs) or nameof(TileViewModel.Size))
                _host.OnLightDiscsChanged();
        }
    }

    private readonly AppViewModel _model;
    private readonly Grid _root;
    private readonly FlipView _pages;
    private readonly RoomPanel _room;
    private readonly LightPanel _lightPanel;
    private readonly StatusStrip _strip;
    private readonly ThemedBackdrop _backdrop;
    private readonly Grid _chrome;
    private readonly Border _cover;
    private readonly StackPanel _normalTools;
    private readonly StackPanel _editTools;
    private readonly PipsPager _dots;
    private readonly Func<Mood> _moodProvider;
    private readonly Action _syncGlow;
    private readonly Action _syncRoom;
    private readonly DispatcherQueueTimer _restyleTimer;

    private static readonly ElementNotes<Grid, ValueBox<Thickness>> _originalPadding = new("Padding");
    private static readonly ElementNotes<FrameworkElement, ValueBox<Thickness>> _originalElementMargin = new("ElementMargin");
    private static readonly ElementNotes<FrameworkElement, ValueBox<HorizontalAlignment>> _originalHAlign = new("HAlign");
    private static readonly ElementNotes<FrameworkElement, ValueBox<VerticalAlignment>> _originalVAlign = new("VAlign");
    private static readonly ElementNotes<Grid, SurfaceSnapshot> _originalSurfaces = new("Surfaces");
    private static readonly ElementNotes<TextBlock, TextSnapshot> _originalText = new("Text");
    private static readonly ElementNotes<Grid, HomeHeaderSnapshot> _originalHomeRows = new("HomeRows");
    private readonly ConditionalWeakTable<LightDiscs, DiscWatcher> _watchedDiscs = new();
    private readonly List<WeakReference<DiscWatcher>> _activeDiscWatchers = [];

    private CompactRoomBar? _compactRoomBar;
    private Button? _drawerButton;
    private Button? _cornerSystemButton;
    private ThemeNavigationBar? _navBar;
    private bool _hasAppliedCustom;
    private ThemeTime _time;
    private LoadedTheme? _source;
    private LoadedTheme? _current;
    private ThemeTime _currentTime;
    private bool _isStopped;
    private bool _isCovered;
    private bool _isAlbumArtOpen;
    private bool _isDimmed;
    private bool _isUnloaded;
    private Brush? _originalRoomBackground;
    private bool _capturedRoomBackground;
    private double _originalRoomWidth;
    private Thickness _originalRoomMargin;
    private HorizontalAlignment _originalRoomAlign;
    private VerticalAlignment _originalStripAlign;
    private double _originalStripHeight;
    private Visibility _originalBrandVisibility = Visibility.Visible;
    private bool _capturedChromeDefaults;

    public ShellLayoutHost(
        AppViewModel model,
        Grid root,
        FlipView pages,
        RoomPanel room,
        LightPanel lightPanel,
        StatusStrip strip,
        ThemedBackdrop backdrop,
        Grid chrome,
        Border cover,
        StackPanel normalTools,
        StackPanel editTools,
        PipsPager dots,
        Func<Mood> moodProvider,
        Action syncGlow,
        Action syncRoom)
    {
        _model = model;
        _root = root;
        _pages = pages;
        _room = room;
        _lightPanel = lightPanel;
        _strip = strip;
        _backdrop = backdrop;
        _chrome = chrome;
        _cover = cover;
        _normalTools = normalTools;
        _editTools = editTools;
        _dots = dots;
        _moodProvider = moodProvider;
        _syncGlow = syncGlow;
        _syncRoom = syncRoom;
        _time = TimeOf(moodProvider());

        _restyleTimer = root.DispatcherQueue.CreateTimer();
        _restyleTimer.IsRepeating = false;
        _restyleTimer.Interval = TimeSpan.FromMilliseconds(160);
        _restyleTimer.Tick += (_, _) => Guard(ApplyVisualTreeStyling);

        _model.Themes.PropertyChanged += OnThemesChanged;
        _model.PropertyChanged += OnModelChanged;
        _model.Screens.CollectionChanged += OnScreensChanged;
        _root.Loaded += OnRootLoaded;
        _root.Unloaded += OnRootUnloaded;
        _pages.Loaded += OnPagesLoaded;
        _lightPanel.Loaded += OnLightPanelLoaded;

        // Strict Default fast path: do nothing at startup when Default is active and no custom theme has run.
        if (!IsDefaultActive)
            Guard(() => ApplyCurrentTheme());
    }

    public bool IsDefaultActive =>
        string.Equals(_model.Themes.Current.Theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase);

    /// <summary>The chosen theme as it looks at this time of day. Every part of the shell reads this one.</summary>
    private LoadedTheme Current
    {
        get
        {
            var source = _model.Themes.Current;
            if (_current is null || _currentTime != _time || !ReferenceEquals(source, _source))
                (_source, _currentTime, _current) = (source, _time, source.ForTime(_time));
            return _current;
        }
    }

    private static ThemeTime TimeOf(Mood mood) => mood.Time switch
    {
        DayTime.Dawn => ThemeTime.Dawn,
        DayTime.Day => ThemeTime.Day,
        DayTime.Sunset => ThemeTime.Sunset,
        _ => ThemeTime.Night,
    };

    public SidebarPosition SidebarPosition => Current.Theme.Layout.Sidebar.Position;

    public bool AllowAlbumGlow =>
        IsDefaultActive && !_hasAppliedCustom
            ? true
            : Current.Theme.Layout.Music.AllowAlbumGlow;

    public PageTransitionKind PageTransition =>
        IsDefaultActive && !_hasAppliedCustom
            ? PageTransitionKind.Slide
            : Current.Theme.Layout.Motion.Speed <= 0
                ? PageTransitionKind.None
                : Current.Theme.Layout.Motion.PageTransition;

    public double MotionSpeed =>
        IsDefaultActive && !_hasAppliedCustom ? 1.0 : Current.Theme.Layout.Motion.Speed;

    public Vector3 RoomSlideOffset
    {
        get
        {
            var layout = Current.Theme.Layout;
            if (!layout.Motion.EnablePanelSlides || layout.Motion.Speed <= 0)
                return Vector3.Zero;

            var distance = (float)(layout.Sidebar.Width + layout.Sidebar.Margin + 8);
            return layout.Sidebar.Position == SidebarPosition.Right
                ? new Vector3(distance, 0, 0)
                : new Vector3(-distance, 0, 0);
        }
    }

    public double RoomSlideMs(bool isShown)
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return isShown ? 260 : 200;

        var motion = Current.Theme.Layout.Motion;
        if (!motion.EnablePanelSlides || motion.Speed <= 0)
            return 0;

        var baseMs = isShown ? 260.0 : 200.0;
        return Math.Clamp(baseMs / Math.Max(0.25, motion.Speed), 40, 800);
    }

    public bool ShouldShowVerticalRoom(ScreenViewModel screen)
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return screen is not SystemScreenViewModel;

        var sidebar = Current.Theme.Layout.Sidebar;
        if (sidebar.Position is not (SidebarPosition.Left or SidebarPosition.Right))
            return false;

        return MatchesScope(sidebar.Scope, screen);
    }

    public bool RefreshWeatherBackdrop(Mood mood)
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return false;

        var time = TimeOf(mood);
        if (time != _time)
        {
            var before = Current.Theme;
            _time = time;
            if (!ReferenceEquals(before, Current.Theme))
            {
                Guard(() => ApplyCurrentTheme(fade: true));
                // A look that failed has gone back to Default by now.
                if (IsDefaultActive && !_hasAppliedCustom) return false;
            }
        }

        return _backdrop.UpdateMood(mood);
    }

    public void OnScreenChanged()
    {
        if (IsDefaultActive && !_hasAppliedCustom)
        {
            // A page that was away when the theme was taken off still has its cards in the old colours.
            if (_hasStyledCards) Guard(RestoreCards);
            return;
        }

        UpdateChromeVisibilityForScreen();
        ScheduleVisualTreeStyling();
    }

    public void OnCoverChanged(bool isCovered)
    {
        _isCovered = isCovered;
        UpdatePaused();
        WatchSetup(isCovered && _hasAppliedCustom ? _model.Setup : null);
        if (isCovered && !(IsDefaultActive && !_hasAppliedCustom))
        {
            // Its rows are coloured before they are first seen. The rest follows with the timer.
            if (_cover.Child is FrameworkElement { IsLoaded: false } cover) cover.Loaded += OnCoverLoaded;
            ScheduleVisualTreeStyling();
        }
    }

    private void OnCoverLoaded(object sender, RoutedEventArgs e)
    {
        var cover = (FrameworkElement)sender;
        cover.Loaded -= OnCoverLoaded;
        if (_isStopped || IsDefaultActive || !_hasAppliedCustom) return;
        Guard(() =>
        {
            var theme = Current.Theme;
            ReadCardStyle(theme);
            if (!HasCardStyle) return;
            _hasStyledCards = true;
            StyleCardsIn(cover, theme);
        });
    }

    public void SetAlbumArtOpen(bool isOpen)
    {
        _isAlbumArtOpen = isOpen;
        UpdatePaused();
    }

    public void SetDimmed(bool isDimmed)
    {
        _isDimmed = isDimmed;
        UpdatePaused();
    }

    public void Pause() => _backdrop.Pause();
    public void Resume() => _backdrop.Resume();

    public void Stop()
    {
        if (_isStopped) return;
        _isStopped = true;
        _restyleTimer.Stop();
        _backdrop.Stop();
        _model.Themes.PropertyChanged -= OnThemesChanged;
        _model.PropertyChanged -= OnModelChanged;
        _model.Screens.CollectionChanged -= OnScreensChanged;
        _root.Loaded -= OnRootLoaded;
        _root.Unloaded -= OnRootUnloaded;
        _pages.Loaded -= OnPagesLoaded;
        _lightPanel.Loaded -= OnLightPanelLoaded;
        WatchSetup(null);
        _compactRoomBar?.Detach();
        _navBar?.Detach();
        DetachAllDiscWatchers();
    }

    private void UpdatePaused() =>
        _backdrop.SetPaused(_isCovered || _isAlbumArtOpen || _isDimmed || _isUnloaded);

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        _isUnloaded = false;
        UpdatePaused();
    }

    private void OnRootUnloaded(object sender, RoutedEventArgs e)
    {
        _isUnloaded = true;
        UpdatePaused();
    }

    private void OnThemesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ThemeViewModel.Current))
            Guard(() => ApplyCurrentTheme());
    }

    /// <summary>A look that cannot be drawn must not close Lumen. It is logged, and Lumen goes back to Default.</summary>
    private void Guard(Action style)
    {
        try { style(); }
        catch (Exception ex)
        {
            Log.Error("Theming", $"Could not use the theme {_model.Themes.ActiveId}", ex);
            // Default is where a failed theme goes, so a problem with Default itself is only logged.
            if (!IsDefaultActive) _model.Themes.UseDefaultAfterFailure();
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(AppViewModel.State))
            return;

        if (IsDefaultActive && !_hasAppliedCustom)
            return;

        if (Current.Theme.Layout.StatusStrip.Position == StatusStripPosition.Hidden)
            _strip.Visibility = Visibility.Collapsed;
    }

    private void OnScreensChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return;

        ScheduleVisualTreeStyling();
    }

    private void OnPagesLoaded(object sender, RoutedEventArgs e)
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return;

        ScheduleVisualTreeStyling();
    }

    private void ApplyCurrentTheme(bool fade = false)
    {
        var mood = _moodProvider();
        _time = TimeOf(mood);
        var loaded = Current;
        var theme = loaded.Theme;
        var isDefault = string.Equals(theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase);

        // Strict Default fast path: zero visual tree walks, zero resource mutations, zero padding edits, zero RequestedTheme toggles.
        if (isDefault && !_hasAppliedCustom)
            return;

        CaptureChromeDefaults();
        // Cards follow the page again first. Ones held light or dark would miss the new colours below.
        RestoreCards();

        if (isDefault)
        {
            ThemeResourceApplier.Apply(loaded, _root, () => ApplyAllElementResources(loaded));
            _backdrop.Apply(loaded, mood);
            SliderHandle.Use(null);
            RestoreButtons();
            RestoreChrome();
            RestoreVisualTree();
            _hasAppliedCustom = false;
            _syncGlow();
            _syncRoom();
            return;
        }

        _hasAppliedCustom = true;
        ThemeResourceApplier.Apply(loaded, _root, () => ApplyAllElementResources(loaded));
        _backdrop.Apply(loaded, mood, fade);
        SliderHandle.Use(loaded);
        UpdatePaused();
        ApplyChrome(loaded);
        _syncGlow();
        _syncRoom();
        ApplyVisualTreeStyling();
        ScheduleVisualTreeStyling();
    }

    private void ApplyAllElementResources(LoadedTheme loaded)
    {
        ThemeResourceApplier.ApplyToElementResources(_room, loaded);
        ThemeResourceApplier.ApplyToElementResources(_lightPanel, loaded);
        if (_compactRoomBar is not null)
            ThemeResourceApplier.ApplyToElementResources(_compactRoomBar, loaded);
        WalkAll(_pages, element =>
        {
            if (element is TileView or MusicView)
                ThemeResourceApplier.ApplyToElementResources((FrameworkElement)element, loaded);
        });
    }

    private void CaptureChromeDefaults()
    {
        if (_capturedChromeDefaults) return;
        _capturedChromeDefaults = true;
        _originalRoomWidth = _room.Width;
        _originalRoomMargin = _room.Margin;
        _originalRoomAlign = _room.HorizontalAlignment;
        _originalStripAlign = _strip.VerticalAlignment;
        _originalStripHeight = _strip.Content is FrameworkElement fe && !double.IsNaN(fe.Height) ? fe.Height : DefaultStripHeight;
        if (_strip.Content is Grid stripGrid && stripGrid.Children.FirstOrDefault() is FrameworkElement brand)
            _originalBrandVisibility = brand.Visibility;

        if (!_capturedRoomBackground && _room.Content is Grid roomGrid)
        {
            _capturedRoomBackground = true;
            _originalRoomBackground = roomGrid.Background;
        }
    }

    private void ApplyChrome(LoadedTheme loaded)
    {
        var theme = loaded.Theme;
        var layout = theme.Layout;
        var strip = layout.StatusStrip;
        var sidebar = layout.Sidebar;
        var nav = layout.Navigation;

        // Clear dynamic chrome controls before rebuilding cleanly.
        _compactRoomBar?.Detach();
        _compactRoomBar = null;
        _drawerButton = null;
        _cornerSystemButton = null;
        _navBar?.Detach();
        _navBar = null;
        _chrome.Children.Clear();

        // Status strip position, height and brand visibility.
        if (strip.Position == StatusStripPosition.Hidden)
        {
            _strip.Visibility = Visibility.Collapsed;
            _cornerSystemButton = CreateCornerSystemButton();
            _chrome.Children.Add(_cornerSystemButton);
        }
        else
        {
            _strip.Visibility = _model.State == AppState.Starting ? Visibility.Collapsed : Visibility.Visible;
            _strip.VerticalAlignment = strip.Position == StatusStripPosition.Bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            if (_strip.Content is Grid stripGrid)
            {
                stripGrid.Height = strip.Height;
                if (stripGrid.Children.FirstOrDefault() is FrameworkElement brand)
                    brand.Visibility = strip.ShowBrand ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        var topStripSpace = strip.Position == StatusStripPosition.Top ? strip.Height : 0;
        var bottomStripSpace = strip.Position == StatusStripPosition.Bottom ? strip.Height : 0;

        // RoomPanel material.
        var sidebarBrush = BuildSidebarBrush(theme.Colours);
        ApplyRoomMaterial(sidebarBrush, theme.Colours.CardStrokeThickness);

        // Build drawer trigger before ThemeNavigationBar so hidden sidebar embeds inline without overlapping titles.
        var inlineDrawer = false;
        if (sidebar.Position == SidebarPosition.Hidden)
        {
            inlineDrawer = nav.Mode != NavigationMode.FlipHorizontal;
            _drawerButton = CompactRoomBar.CreateDrawerTrigger(
                _model, loaded, sidebarBrush, theme.Colours.CardStrokeThickness, compact: nav.Mode == NavigationMode.DockLeft);
            if (!inlineDrawer)
            {
                _drawerButton.HorizontalAlignment = HorizontalAlignment.Left;
                _drawerButton.VerticalAlignment = VerticalAlignment.Top;
                _drawerButton.Margin = new Thickness(DefaultEdge, topStripSpace + 6, 0, 0);
                _chrome.Children.Add(_drawerButton);
            }
        }

        // Navigation bar (SelectorBar tabs or ToggleButton dock). FlipView orientation stays horizontal always.
        if (nav.Mode != NavigationMode.FlipHorizontal)
        {
            _navBar = new ThemeNavigationBar(_model);
            _navBar.ApplyMode(nav.Mode, inlineDrawer ? _drawerButton : null);
            _navBar.Margin = nav.Mode switch
            {
                NavigationMode.TabBarTop => new Thickness(0, topStripSpace + 8, 0, 0),
                NavigationMode.TabBarBottom => new Thickness(0, 0, 0, bottomStripSpace + 10),
                NavigationMode.DockBottom => new Thickness(0, 0, 0, bottomStripSpace + 10),
                NavigationMode.DockLeft => new Thickness(12, topStripSpace, 0, bottomStripSpace),
                _ => new Thickness(0),
            };
            _chrome.Children.Add(_navBar);
        }

        var navTopReserve = nav.Mode == NavigationMode.TabBarTop ? TabBarHeight + 8 : 0;
        var navBottomReserve = nav.Mode is NavigationMode.TabBarBottom or NavigationMode.DockBottom ? 68 : 0;
        var navLeftReserve = nav.Mode == NavigationMode.DockLeft ? 88 : 0;

        // Sidebar positioning (Left, Right, Top, Bottom, Hidden).
        var topGap = Math.Max(8, topStripSpace + navTopReserve + 8);
        var bottomGap = Math.Max(12, bottomStripSpace + navBottomReserve + 16);

        if (sidebar.Position is SidebarPosition.Left or SidebarPosition.Right)
        {
            _room.Width = sidebar.Width;
            if (sidebar.Position == SidebarPosition.Left)
            {
                _room.HorizontalAlignment = HorizontalAlignment.Left;
                _room.Margin = new Thickness(sidebar.Margin + navLeftReserve, topGap, 0, bottomGap);
            }
            else
            {
                _room.HorizontalAlignment = HorizontalAlignment.Right;
                _room.Margin = new Thickness(0, topGap, sidebar.Margin, bottomGap);
            }
        }
        else if (sidebar.Position is SidebarPosition.Top or SidebarPosition.Bottom)
        {
            _room.Visibility = Visibility.Collapsed;
            _compactRoomBar = new CompactRoomBar(_model)
            {
                Height = sidebar.BarHeight,
                VerticalAlignment = sidebar.Position == SidebarPosition.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                Margin = sidebar.Position == SidebarPosition.Top
                    ? new Thickness(Math.Max(sidebar.Margin, DefaultEdge) + navLeftReserve, topStripSpace + navTopReserve + 8, Math.Max(sidebar.Margin, DefaultEdge), 0)
                    : new Thickness(Math.Max(sidebar.Margin, DefaultEdge) + navLeftReserve, 0, Math.Max(sidebar.Margin, DefaultEdge), bottomStripSpace + navBottomReserve + 12),
            };
            _compactRoomBar.SetSurface(sidebarBrush, theme.Colours.CardStrokeThickness);
            ThemeResourceApplier.ApplyToElementResources(_compactRoomBar, loaded);
            _chrome.Children.Add(_compactRoomBar);
        }
        else
        {
            _room.Visibility = Visibility.Collapsed;
        }

        ApplyPager(nav, strip, sidebar);
        UpdateChromeVisibilityForScreen();
    }

    private void ApplyPager(NavigationLayout nav, StatusStripLayout strip, SidebarLayout sidebar)
    {
        if (!_originalElementMargin.TryGetValue(_normalTools, out _))
        {
            _originalElementMargin.Add(_normalTools, new ValueBox<Thickness>(_normalTools.Margin));
            _originalHAlign.Add(_normalTools, new ValueBox<HorizontalAlignment>(_normalTools.HorizontalAlignment));
            _originalVAlign.Add(_normalTools, new ValueBox<VerticalAlignment>(_normalTools.VerticalAlignment));
        }
        if (!_originalElementMargin.TryGetValue(_editTools, out _))
        {
            _originalElementMargin.Add(_editTools, new ValueBox<Thickness>(_editTools.Margin));
            _originalHAlign.Add(_editTools, new ValueBox<HorizontalAlignment>(_editTools.HorizontalAlignment));
            _originalVAlign.Add(_editTools, new ValueBox<VerticalAlignment>(_editTools.VerticalAlignment));
        }

        var bottomStrip = strip.Position == StatusStripPosition.Bottom ? strip.Height : 0;
        var topToolsOffset = ComputeTopToolsOffset(nav, strip, sidebar);

        var sidebarOnRight = sidebar.Position == SidebarPosition.Right && MatchesScope(sidebar.Scope, _model.Screen);
        var rightReserve = sidebarOnRight ? sidebar.Width + sidebar.Margin + 16 : DefaultEdge;

        _dots.Visibility = nav.PagerPosition == PagerPosition.Hidden ? Visibility.Collapsed : Visibility.Visible;
        _dots.PreviousButtonVisibility = nav.ShowPagerArrows ? PipsPagerButtonVisibility.Visible : PipsPagerButtonVisibility.Collapsed;
        _dots.NextButtonVisibility = nav.ShowPagerArrows ? PipsPagerButtonVisibility.Visible : PipsPagerButtonVisibility.Collapsed;

        switch (nav.PagerPosition)
        {
            case PagerPosition.TopCenter:
                _normalTools.HorizontalAlignment = HorizontalAlignment.Center;
                _normalTools.VerticalAlignment = VerticalAlignment.Top;
                _normalTools.Margin = new Thickness(0, topToolsOffset, 0, 0);
                break;

            case PagerPosition.BottomCenter:
                _normalTools.HorizontalAlignment = HorizontalAlignment.Center;
                _normalTools.VerticalAlignment = VerticalAlignment.Bottom;
                _normalTools.Margin = new Thickness(0, 0, 0, bottomStrip + (nav.Mode is NavigationMode.TabBarBottom or NavigationMode.DockBottom ? 72 : 18));
                break;

            default:
                _normalTools.HorizontalAlignment = HorizontalAlignment.Right;
                _normalTools.VerticalAlignment = VerticalAlignment.Top;
                _normalTools.Margin = new Thickness(0, topToolsOffset, rightReserve, 0);
                break;
        }

        _editTools.HorizontalAlignment = HorizontalAlignment.Right;
        _editTools.VerticalAlignment = VerticalAlignment.Top;
        _editTools.Margin = new Thickness(0, topToolsOffset, rightReserve, 0);
    }

    private static double ComputeTopToolsOffset(NavigationLayout nav, StatusStripLayout strip, SidebarLayout sidebar)
    {
        var topStrip = strip.Position == StatusStripPosition.Top ? strip.Height : 0;
        var topToolsOffset = topStrip + 19;

        if (strip.Position == StatusStripPosition.Hidden)
            topToolsOffset = Math.Max(topToolsOffset, 60);

        if (nav.Mode == NavigationMode.TabBarTop)
        {
            var tabBottom = topStrip + 8 + TabBarHeight;
            topToolsOffset = Math.Max(topToolsOffset, tabBottom + 12);
        }

        if (sidebar.Position == SidebarPosition.Top)
        {
            var barTop = topStrip + (nav.Mode == NavigationMode.TabBarTop ? TabBarHeight + 8 : 0) + 8;
            topToolsOffset = Math.Max(topToolsOffset, barTop + sidebar.BarHeight + 12);
        }

        return topToolsOffset;
    }

    private void ApplyRoomMaterial(Brush brush, double strokeThickness)
    {
        if (_room.Content is not Grid roomGrid)
            return;

        roomGrid.Background = brush;
        roomGrid.BorderThickness = new Thickness(strokeThickness);
    }

    private static Brush BuildSidebarBrush(ThemeColours c) => c.SidebarMaterial switch
    {
        SurfaceMaterial.Solid => new SolidColorBrush(ThemeResourceApplier.ToColor(c.SidebarTint)),
        SurfaceMaterial.Transparent => new SolidColorBrush(Colors.Transparent),
        SurfaceMaterial.Gradient => BuildSidebarGradient(c),
        _ => new AcrylicBrush
        {
            TintColor = ThemeResourceApplier.ToColor(c.SidebarTint),
            TintOpacity = Math.Clamp(c.SidebarTintOpacity, 0, 1),
            TintLuminosityOpacity = Math.Clamp(c.SidebarLuminosityOpacity, 0, 1),
            FallbackColor = ThemeResourceApplier.ToColor(c.SidebarFallback),
        },
    };

    private static LinearGradientBrush BuildSidebarGradient(ThemeColours c)
    {
        var end = c.SidebarGradientEnd ?? c.SidebarFallback;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        brush.GradientStops.Add(new GradientStop { Color = ThemeResourceApplier.ToColor(c.SidebarTint), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = ThemeResourceApplier.ToColor(end), Offset = 1 });
        return brush;
    }

    private Button CreateCornerSystemButton()
    {
        var button = new Button
        {
            Width = 44,
            Height = 44,
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 12, 0),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { FontSize = 18, Glyph = "\uE713" },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "System and settings");
        button.Click += (_, _) => _model.ShowSystem();
        return button;
    }

    private void UpdateChromeVisibilityForScreen()
    {
        var layout = Current.Theme.Layout;
        var showRoomForScreen = MatchesScope(layout.Sidebar.Scope, _model.Screen);

        if (_compactRoomBar is not null)
            _compactRoomBar.Visibility = showRoomForScreen ? Visibility.Visible : Visibility.Collapsed;

        if (_drawerButton is not null)
            _drawerButton.Visibility = showRoomForScreen && _model.Screen is not SystemScreenViewModel
                ? Visibility.Visible
                : Visibility.Collapsed;

        if (layout.StatusStrip.Position != StatusStripPosition.Hidden)
            _strip.Visibility = _model.State == AppState.Starting ? Visibility.Collapsed : Visibility.Visible;

        // Recompute pager/tools right margin per screen (so SystemView reclaims right rail space when the sidebar is on the right).
        ApplyPager(layout.Navigation, layout.StatusStrip, layout.Sidebar);
    }

    private static bool MatchesScope(SidebarScope scope, ScreenViewModel screen) => scope switch
    {
        SidebarScope.Always => true,
        SidebarScope.HomeAndLightsOnly => screen is TilesScreenViewModel,
        _ => screen is not SystemScreenViewModel,
    };

    private void ScheduleVisualTreeStyling()
    {
        if (_isStopped) return;
        _restyleTimer.Stop();
        _restyleTimer.Start();
    }

    private void ApplyVisualTreeStyling()
    {
        if (_isStopped) return;
        var loaded = Current;
        var theme = loaded.Theme;
        if (string.Equals(theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase))
            return;

        ApplyScreenPaddings(theme);
        ApplyWeatherCardStyles(loaded);
        ApplyCardStyles(theme);
        ApplyButtonStyles(theme.Colours);
        ApplyTypographyAndCards(_pages, loaded, includeAcrylicOverlay: true);
        ApplyTypographyAndCards(_room, loaded, includeAcrylicOverlay: false);
        ApplyTypographyAndCards(_normalTools, loaded, includeAcrylicOverlay: false);
        ApplyTypographyAndCards(_editTools, loaded, includeAcrylicOverlay: false);
        if (_cover.Child is not null)
            ApplyTypographyAndCards(_cover.Child, loaded, includeAcrylicOverlay: false);
        ApplySliderDictionaries(_pages, loaded);
        WatchLightDiscs(_pages);
        LightIndicatorStyler.ApplyToTree(_pages, theme.LightIndicator);
    }

    private void ApplyScreenPaddings(ResolvedTheme theme)
    {
        var layout = theme.Layout;
        var sidebar = layout.Sidebar;
        var strip = layout.StatusStrip;
        var nav = layout.Navigation;

        var statusTop = strip.Position == StatusStripPosition.Top ? strip.Height : 0;
        var statusBottom = strip.Position == StatusStripPosition.Bottom ? strip.Height : 0;
        // Never pull titles higher than 16 px from the top edge (44 - 28 = 16).
        var topDelta = Math.Max(-28, statusTop - DefaultStripHeight);

        if (nav.Mode == NavigationMode.TabBarTop)
        {
            var tabBottom = statusTop + 8 + TabBarHeight;
            topDelta = Math.Max(topDelta, tabBottom + 12 - 44);
        }

        if (sidebar.Position == SidebarPosition.Top)
        {
            var barTop = statusTop + (nav.Mode == NavigationMode.TabBarTop ? TabBarHeight + 8 : 0) + 8;
            topDelta = Math.Max(topDelta, barTop + sidebar.BarHeight + 12 - 44);
        }

        if (sidebar.Position == SidebarPosition.Hidden && nav.Mode == NavigationMode.FlipHorizontal)
        {
            var drawerBottom = statusTop + 6 + 44;
            topDelta = Math.Max(topDelta, drawerBottom + 12 - 44);
        }

        var topToolsOffset = ComputeTopToolsOffset(nav, strip, sidebar);
        var toolsAtTop = nav.PagerPosition != PagerPosition.BottomCenter;
        var toolsDelta = toolsAtTop ? topToolsOffset - 67 : double.NegativeInfinity;

        var bottomChrome = statusBottom
            + (nav.Mode is NavigationMode.TabBarBottom or NavigationMode.DockBottom ? 68 : 0)
            + (sidebar.Position == SidebarPosition.Bottom ? sidebar.BarHeight + 16 : 0);
        var navLeft = nav.Mode == NavigationMode.DockLeft ? 88 : 0;

        var edge = Math.Max(DefaultEdge, layout.Home.ContentPadding);
        var baseLeft = sidebar.Position == SidebarPosition.Left ? sidebar.Width + sidebar.Margin + 16 + navLeft : edge + navLeft;
        var baseRight = sidebar.Position == SidebarPosition.Right ? sidebar.Width + sidebar.Margin + 16 : edge;

        WalkScreens(_pages, view =>
        {
            var viewTopDelta = view is LightsView or WeatherView ? Math.Max(topDelta, toolsDelta) : topDelta;
            var minTop = view is SystemView ? 128 : view is WeatherView ? 101 : 0;
            var screenLeft = view is SystemView && sidebar.Scope != SidebarScope.Always ? edge + navLeft : baseLeft;
            var screenRight = view is SystemView && sidebar.Scope != SidebarScope.Always ? edge : baseRight;
            foreach (var grid in PaddedGrids(view))
            {
                var orig = _originalPadding.GetValue(grid, static g => new ValueBox<Thickness>(g.Padding)).Value;
                var screenTop = Math.Max(minTop, orig.Top + viewTopDelta);
                var screenBottom = bottomChrome > 0 ? Math.Max(orig.Bottom, bottomChrome + 16) : orig.Bottom;
                grid.Padding = new Thickness(screenLeft, screenTop, screenRight, screenBottom);
            }

            if (view is MusicView music)
                music.SetPanel(layout.Music.ShowPanel);

            if (view is HomeView && view.Content is Grid rootGrid)
                ApplyHomeHeader(rootGrid, layout.Home);
        });
    }

    private void ApplyHomeHeader(Grid homeGrid, HomeLayoutTheme home)
    {
        if (homeGrid.RowDefinitions.Count >= 2)
        {
            var rows = _originalHomeRows.GetValue(homeGrid, static g => new HomeHeaderSnapshot
            {
                Row0 = g.RowDefinitions[0].Height,
                Row1 = g.RowDefinitions[1].Height,
            });
            homeGrid.RowDefinitions[0].Height = home.HeaderVisible ? rows.Row0 : new GridLength(0);
            homeGrid.RowDefinitions[1].Height = home.HeaderVisible ? rows.Row1 : new GridLength(0);
        }

        // Greeting and TimeAndDate are the first two direct TextBlock children of HomeView's root Grid.
        var textBlocks = homeGrid.Children.OfType<TextBlock>().Take(2).ToList();
        var align = home.GreetingAlignment switch
        {
            HorizontalAlign.Center => HorizontalAlignment.Center,
            HorizontalAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left,
        };

        foreach (var tb in textBlocks)
        {
            SnapshotText(tb);
            tb.Visibility = home.HeaderVisible ? Visibility.Visible : Visibility.Collapsed;
            tb.HorizontalAlignment = align;
        }
    }

    private void ApplyWeatherCardStyles(LoadedTheme loaded)
    {
        var theme = loaded.Theme;
        var tinted = theme.WeatherCard.Style == WeatherCardStyleKind.TintedCard;
        var custom = theme.WeatherCard.Style == WeatherCardStyleKind.Custom ? theme.WeatherCard : null;
        var font = custom is null ? null : ThemeResourceApplier.ResolveFontFamily(loaded, theme.Typography.DisplayFont);
        var cardTheme = ToElementTheme(theme.Colours.CardMode ?? theme.Mode);
        WalkAll(_pages, element =>
        {
            if (element is WeatherWidget widget)
            {
                widget.SetCustomStyle(custom, font);
                if (custom is null) widget.SetTintedStyle(tinted, cardTheme);
            }
            else if (element is WeatherView view)
            {
                view.SetCustomStyle(custom, font);
                if (custom is null) view.SetTintedStyle(tinted, cardTheme);
            }
        });
    }

    private static ElementTheme ToElementTheme(ThemeMode mode) => mode == ThemeMode.Light ? ElementTheme.Light : ElementTheme.Dark;

    // ---- Cards ----

    // Marked on the elements themselves, so nothing is held for cards that have gone.
    /// <summary>0 for text the theme has not touched, 1 for ordinary text and 2 for quiet text.</summary>
    private static readonly DependencyProperty CardInkProperty = DependencyProperty.RegisterAttached("CardInk", typeof(int),
        typeof(ShellLayoutHost), new PropertyMetadata(0));
    private static readonly DependencyProperty HasCardThemeProperty = DependencyProperty.RegisterAttached("HasCardTheme", typeof(bool),
        typeof(ShellLayoutHost), new PropertyMetadata(false));

    private static readonly DependencyProperty IsWatchedProperty = DependencyProperty.RegisterAttached("IsWatched", typeof(bool),
        typeof(ShellLayoutHost), new PropertyMetadata(false));

    private ResolvedTheme? _cardsFor;
    /// <summary>Default while cards are light or dark along with the page.</summary>
    private ElementTheme _cardTheme;
    private Brush? _cardInk;
    private Brush? _cardQuietInk;
    private bool _hasStyledCards;
    private FlyoutPresenter? _panelPresenter;
    private SetupViewModel? _setup;
    private readonly Dictionary<Button, ButtonPaint> _toolPaints = [];

    /// <summary>Whether cards are light on a dark page, or dark on a light one.</summary>
    public bool HasOwnCardMode => !IsDefaultActive && Current.Theme.Colours.CardMode is { } mode && mode != Current.Theme.Mode;

    private bool HasCardStyle => _cardTheme != ElementTheme.Default || _cardInk is not null || _cardQuietInk is not null;

    /// <summary>Works out how this theme colours what sits on cards. Does nothing when the theme is the same one.</summary>
    private void ReadCardStyle(ResolvedTheme theme)
    {
        if (ReferenceEquals(theme, _cardsFor)) return;
        _cardsFor = theme;
        var c = theme.Colours;
        var mode = c.CardMode ?? theme.Mode;
        _cardTheme = mode == theme.Mode ? ElementTheme.Default : ToElementTheme(mode);
        // The page's quiet text would vanish on a card of the other kind.
        var quiet = c.CardTextQuiet is { } own ? ThemeResourceApplier.ToColor(own)
            : _cardTheme == ElementTheme.Default ? (Windows.UI.Color?)null
            : _cardTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(0xB3, 0, 0, 0) : Windows.UI.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF);
        _cardInk = c.CardText is { } text ? new SolidColorBrush(ThemeResourceApplier.ToColor(text)) : null;
        _cardQuietInk = quiet is { } colour ? new SolidColorBrush(colour) : null;
    }

    private void ApplyCardStyles(ResolvedTheme theme)
    {
        ReadCardStyle(theme);
        if (!HasCardStyle)
        {
            // A page that was away when the last look was taken off still has its colours.
            if (_hasStyledCards) RestoreCard(_pages);
            return;
        }

        _hasStyledCards = true;
        StyleCard(_room);
        if (_compactRoomBar is not null)
        {
            StyleCard(_compactRoomBar);
            _compactRoomBar.SetPanelTheme(ToElementTheme(theme.Mode));
        }
        StyleCardsIn(_pages, theme);
        if (_cover.Child is { } cover) StyleCardsIn(cover, theme);
        if (_lightPanel.IsLoaded) StyleLightPanel();
    }

    /// <summary>A card made after the theme was put on. It is coloured before it is first seen.</summary>
    public void StyleNewCard(FrameworkElement card)
    {
        if (_isStopped) return;
        if (IsDefaultActive)
        {
            if (_hasStyledCards && !_hasAppliedCustom) Guard(() => RestoreCard(card));
            return;
        }
        if (!_hasAppliedCustom) return;

        Guard(() =>
        {
            var theme = Current.Theme;
            ReadCardStyle(theme);
            if (card is RoomPanel room) StyleRoomButton(theme.Colours, room.SetButtonStyle);
            if (!HasCardStyle)
            {
                if (_hasStyledCards) RestoreCard(card);
                return;
            }
            _hasStyledCards = true;
            StyleCard(card);
        });
        if (card is not RoomPanel) ScheduleVisualTreeStyling();
    }

    [DynamicDependency(KeptMakers, typeof(Expander))]
    [DynamicDependency(KeptMakers, typeof(Button))]
    [DynamicDependency(KeptMakers, typeof(GridView))]
    [DynamicDependency(KeptMakers, typeof(FontIcon))]
    private void StyleCardsIn(DependencyObject from, ResolvedTheme theme)
    {
        var resources = Application.Current.Resources;
        var card = resources["CardBrush"];
        var row = resources["RowBrush"];
        Walk(from);

        void Walk(DependencyObject at)
        {
            var count = VisualTreeHelper.GetChildrenCount(at);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                switch (child)
                {
                    case TileView or MusicWidget:
                        StyleCard((FrameworkElement)child);
                        continue;
                    // The weather sets light or dark for itself.
                    case WeatherWidget:
                        if (theme.WeatherCard.Style == WeatherCardStyleKind.TintedCard) InkText(child);
                        continue;
                    case Grid grid when IsWeatherSceneCard(grid):
                        if (theme.WeatherCard.Style == WeatherCardStyleKind.TintedCard) InkText(child);
                        continue;
                    case Grid grid when IsCardBrush(grid.Background):
                        // Words over a poster are on the picture's own shade, not on the card.
                        if (!grid.Children.Any(c => c is CoverArt)) StyleCard(grid);
                        continue;
                    case Button button when IsCardBrush(button.Background):
                        StyleCard(button);
                        continue;
                    // Only Lumen settings has these, and they are rows.
                    case Expander expander:
                        StyleCard(expander);
                        continue;
                    case MusicView { CardContent: { } content }:
                        StyleCard(content);
                        break;
                    // Rows can come later, when something is added or scrolled to.
                    case GridView list when !(bool)list.GetValue(IsWatchedProperty):
                        list.SetValue(IsWatchedProperty, true);
                        list.ContainerContentChanging += OnRowMade;
                        break;
                }
                Walk(child);
            }
        }

        bool IsCardBrush(Brush? brush) => brush is not null && (ReferenceEquals(brush, card) || ReferenceEquals(brush, row));
    }

    private void OnRowMade(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (_isStopped || e.InRecycleQueue || IsDefaultActive || !_hasAppliedCustom) return;
        Guard(() =>
        {
            var theme = Current.Theme;
            ReadCardStyle(theme);
            if (HasCardStyle) StyleCardsIn(e.ItemContainer, theme);
        });
        ScheduleVisualTreeStyling();
    }

    private void StyleCard(FrameworkElement card)
    {
        if (_cardTheme != ElementTheme.Default && card.RequestedTheme != _cardTheme)
        {
            card.RequestedTheme = _cardTheme;
            card.SetValue(HasCardThemeProperty, true);
        }
        else if (_cardTheme == ElementTheme.Default && (bool)card.GetValue(HasCardThemeProperty))
        {
            // It was away when the cards went back to following the page.
            card.ClearValue(FrameworkElement.RequestedThemeProperty);
            card.ClearValue(HasCardThemeProperty);
        }
        // Rows that are buttons keep the button's own text colours.
        if (card is UserControl or Grid) InkText(card);
    }

    private void InkText(DependencyObject from)
    {
        if (_cardInk is null && _cardQuietInk is null) return;
        var quiet = Application.Current.Resources["QuietTextBrush"];
        Walk(from);

        void Walk(DependencyObject at)
        {
            var count = VisualTreeHelper.GetChildrenCount(at);
            for (var i = 0; i < count; i++)
            {
                switch (VisualTreeHelper.GetChild(at, i))
                {
                    case TextBlock text:
                        Ink(text);
                        break;
                    // Icons, buttons and other native controls look after their own colours.
                    case IconElement or LightIcon:
                    case Control and not UserControl:
                        break;
                    case { } other:
                        Walk(other);
                        break;
                }
            }
        }

        void Ink(TextBlock text)
        {
            var kind = (int)text.GetValue(CardInkProperty);
            if (kind == 0)
                kind = ReferenceEquals(text.Foreground, quiet) ? 2 : text.ReadLocalValue(TextBlock.ForegroundProperty) == DependencyProperty.UnsetValue ? 1 : 0;
            var ink = kind switch { 1 => _cardInk, 2 => _cardQuietInk, _ => null };
            if (ink is null || ReferenceEquals(text.Foreground, ink)) return;
            text.Foreground = ink;
            text.SetValue(CardInkProperty, kind);
        }
    }

    private void RestoreCards()
    {
        _cardsFor = null;
        if (!_hasStyledCards) return;
        RestoreCard(_room);
        if (_compactRoomBar is not null) RestoreCard(_compactRoomBar);
        RestoreCard(_pages);
        if (_cover.Child is { } cover) RestoreCard(cover);
        RestoreCard(_lightPanel);
        if (_panelPresenter is { } presenter) presenter.RequestedTheme = ToElementTheme(Current.Theme.Mode);
        _panelPresenter = null;
    }

    private static void RestoreCard(DependencyObject card)
    {
        Restore(card);
        WalkAll(card, Restore);

        static void Restore(DependencyObject element)
        {
            if (element is TextBlock text)
            {
                var kind = (int)text.GetValue(CardInkProperty);
                if (kind == 0) return;
                if (kind == 2) text.Foreground = (Brush)Application.Current.Resources["QuietTextBrush"];
                else text.ClearValue(TextBlock.ForegroundProperty);
                text.ClearValue(CardInkProperty);
            }
            else if (element is FrameworkElement part && (bool)part.GetValue(HasCardThemeProperty))
            {
                part.ClearValue(FrameworkElement.RequestedThemeProperty);
                part.ClearValue(HasCardThemeProperty);
            }
        }
    }

    private void OnLightPanelLoaded(object sender, RoutedEventArgs e)
    {
        if (IsDefaultActive || !_hasAppliedCustom) return;
        Guard(() =>
        {
            ReadCardStyle(Current.Theme);
            if (!HasCardStyle) return;
            _hasStyledCards = true;
            StyleLightPanel();
        });
    }

    /// <summary>The panel for one light opens in its own window layer, so the whole of it is made light or dark there.</summary>
    private void StyleLightPanel()
    {
        if (_cardTheme != ElementTheme.Default)
        {
            DependencyObject? at = _lightPanel;
            while (at is not null and not FlyoutPresenter) at = VisualTreeHelper.GetParent(at);
            if (at is FlyoutPresenter presenter)
            {
                _panelPresenter = presenter;
                presenter.RequestedTheme = _cardTheme;
            }
        }
        InkText(_lightPanel);
    }

    /// <summary>The steps of setup make their cards as they are reached.</summary>
    private void WatchSetup(SetupViewModel? setup)
    {
        if (ReferenceEquals(setup, _setup)) return;
        if (_setup is not null) _setup.PropertyChanged -= OnSetupChanged;
        _setup = setup;
        if (setup is not null) setup.PropertyChanged += OnSetupChanged;
    }

    private void OnSetupChanged(object? sender, PropertyChangedEventArgs e) => ScheduleVisualTreeStyling();

    // ---- Buttons ----

    private void ApplyButtonStyles(ThemeColours c)
    {
        StyleRoomButton(c, _room.SetButtonStyle);
        if (_compactRoomBar is not null) StyleRoomButton(c, _compactRoomBar.SetButtonStyle);

        if (c.ToolButton is null && c.ToolButtonText is null)
        {
            ClearToolButtons();
            return;
        }
        var page = _root.ActualTheme;
        var styles = Application.Current.Resources;
        var (subtle, accent) = (styles["SubtleButtonStyle"], styles["AccentButtonStyle"]);
        var fill = c.ToolButton is { } own ? ThemeResourceApplier.ToColor(own)
            // What Windows gives a plain button.
            : page == ElementTheme.Light ? Windows.UI.Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF);
        var text = c.ToolButtonText is { } ink ? ThemeResourceApplier.ToColor(ink) : Ui.Ink(page);
        PaintTools(_normalTools);
        PaintTools(_editTools);

        void PaintTools(Panel tools)
        {
            foreach (var child in tools.Children)
            {
                // The see-through and accent buttons keep their own look.
                if (child is Button button && !(button.Style is { } style && (ReferenceEquals(style, subtle) || ReferenceEquals(style, accent))))
                {
                    if (!_toolPaints.TryGetValue(button, out var paint)) _toolPaints[button] = paint = new ButtonPaint(button);
                    paint.Set(fill, text);
                }
                else if (child is Panel inner)
                {
                    PaintTools(inner);
                }
            }
        }
    }

    private static void StyleRoomButton(ThemeColours c, Action<Brush?, Brush?, Brush?, Brush?> set)
    {
        set(ToBrush(c.RoomButtonOn), ToBrush(c.RoomButtonOnText), ToBrush(c.RoomButtonOff), ToBrush(c.RoomButtonOffText));

        static Brush? ToBrush(ThemeRgba? colour) => colour is { } own ? new SolidColorBrush(ThemeResourceApplier.ToColor(own)) : null;
    }

    private void ClearToolButtons()
    {
        foreach (var paint in _toolPaints.Values) paint.Clear();
        _toolPaints.Clear();
    }

    private void RestoreButtons()
    {
        _room.SetButtonStyle(null, null, null, null);
        ClearToolButtons();
    }

    private void ApplyTypographyAndCards(DependencyObject root, LoadedTheme loaded, bool includeAcrylicOverlay)
    {
        var theme = loaded.Theme;
        var typo = theme.Typography;
        var colours = theme.Colours;
        var displayFont = ThemeResourceApplier.ResolveFontFamily(loaded, typo.DisplayFont);
        var bodyFont = string.IsNullOrWhiteSpace(typo.BodyFont)
            ? null
            : ThemeResourceApplier.ResolveFontFamily(loaded, typo.BodyFont, "Segoe UI Variable Text");
        var titleWeight = ThemeResourceApplier.ToFontWeight(typo.TitleWeight);
        var spacing = (int)Math.Round(typo.LetterSpacing * 100);
        var screenTitleStyle = Application.Current.Resources.TryGetValue("ScreenTitleStyle", out var styleObj)
            ? styleObj as Style
            : null;
        var cardRadius = (CornerRadius)Application.Current.Resources["CardCornerRadius"];
        AcrylicBrush? sharedAcrylic = includeAcrylicOverlay && colours.CardMaterial == CardMaterial.Acrylic
            ? new AcrylicBrush
            {
                TintColor = ThemeResourceApplier.ToColor(colours.Card),
                TintOpacity = Math.Clamp(colours.Card.A / 255.0, 0.08, 0.85),
                TintLuminosityOpacity = Math.Clamp(colours.SidebarLuminosityOpacity, 0, 0.5),
                FallbackColor = ThemeResourceApplier.ToColor(colours.Card),
            }
            : null;

        WalkAll(root, element =>
        {
            if (element is TextBlock tb)
            {
                if (IsIconFont(tb.FontFamily))
                    return;

                var snap = SnapshotText(tb);
                var isScreenTitle = screenTitleStyle is not null && ReferenceEquals(tb.Style, screenTitleStyle);
                if (isScreenTitle)
                {
                    tb.FontFamily = displayFont;
                    tb.FontWeight = titleWeight;
                    tb.CharacterSpacing = spacing;

                    // Never overwrite HomeView greeting FontSize directly because it uses {x:Bind GreetingSize(...)}.
                    if (IsHomeGreeting(tb))
                    {
                        var scale = Math.Clamp(typo.TitleScale, 0.8, 1.15);
                        if (Math.Abs(scale - 1.0) < 0.001)
                        {
                            tb.RenderTransform = snap.RenderTransform;
                            tb.RenderTransformOrigin = snap.RenderTransformOrigin;
                        }
                        else
                        {
                            var originX = tb.HorizontalAlignment switch
                            {
                                HorizontalAlignment.Center => 0.5,
                                HorizontalAlignment.Right => 1.0,
                                _ => 0.0,
                            };
                            tb.RenderTransformOrigin = new Point(originX, 0.5);
                            tb.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
                        }
                    }
                    else
                    {
                        tb.FontSize = Math.Clamp(snap.FontSize * typo.TitleScale, 16, 96);
                        snap.ModifiedFontSize = true;
                    }
                }
                else
                {
                    var font = typo.DisplayFontOnHeadings && snap.FontWeight.Weight >= 600 ? displayFont : bodyFont;
                    if (font is not null)
                    {
                        tb.FontFamily = font;
                        snap.ModifiedFont = true;
                    }
                    else if (snap.ModifiedFont)
                    {
                        tb.FontFamily = snap.FontFamily;
                        snap.ModifiedFont = false;
                    }

                    var scale = Math.Clamp(typo.BodyScale, 0.9, 1.1);
                    if (IsTileBoundText(tb))
                    {
                        if (Math.Abs(scale - 1.0) < 0.001)
                        {
                            tb.RenderTransform = snap.RenderTransform;
                            tb.RenderTransformOrigin = snap.RenderTransformOrigin;
                        }
                        else
                        {
                            var originX = tb.HorizontalAlignment switch
                            {
                                HorizontalAlignment.Center => 0.5,
                                HorizontalAlignment.Right => 1.0,
                                _ => 0.0,
                            };
                            tb.RenderTransformOrigin = new Point(originX, 0.5);
                            tb.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
                        }
                    }
                    else if (Math.Abs(scale - 1.0) >= 0.001 || snap.ModifiedFontSize)
                    {
                        tb.FontSize = Math.Clamp(snap.FontSize * scale, 10, 48);
                        snap.ModifiedFontSize = true;
                    }
                }
            }
            else if (element is Grid grid && IsCardOrRowGrid(grid))
            {
                _originalSurfaces.GetValue(grid, static g => new SurfaceSnapshot
                {
                    BorderThickness = g.BorderThickness,
                    CornerRadius = g.CornerRadius,
                });
                grid.BorderThickness = new Thickness(colours.CardStrokeThickness);
                grid.CornerRadius = cardRadius;

                if (includeAcrylicOverlay && !IsWeatherSceneCard(grid))
                    UpdateAcrylicLayer(grid, sharedAcrylic, cardRadius);
            }
        });
    }

    private static void UpdateAcrylicLayer(Grid grid, AcrylicBrush? brush, CornerRadius cardRadius)
    {
        var existing = grid.Children.OfType<Border>().FirstOrDefault(b => Equals(b.Tag, AcrylicLayerTag));
        if (brush is null)
        {
            if (existing is not null)
                grid.Children.Remove(existing);
            return;
        }

        if (existing is null)
        {
            existing = new Border
            {
                Tag = AcrylicLayerTag,
                IsHitTestVisible = false,
                Background = brush,
                CornerRadius = cardRadius,
                Opacity = 0.65,
            };
            grid.Children.Insert(0, existing);
        }
        else
        {
            existing.Background = brush;
            existing.CornerRadius = cardRadius;
        }

        Grid.SetRowSpan(existing, Math.Max(1, grid.RowDefinitions.Count));
        Grid.SetColumnSpan(existing, Math.Max(1, grid.ColumnDefinitions.Count));
    }

    private static bool IsWeatherSceneCard(Grid grid) =>
        grid.Children.Any(c => c is WeatherScene);

    private static bool IsHomeGreeting(TextBlock tb) =>
        tb.Parent is Grid parent && parent.Parent is HomeView;

    private static bool IsTileBoundText(TextBlock tb)
    {
        DependencyObject? at = VisualTreeHelper.GetParent(tb);
        for (var depth = 0; at is not null && depth < 5; depth++)
        {
            if (at is TileView)
                return true;
            if (at is GridViewItem or FlipView)
                return false;
            at = VisualTreeHelper.GetParent(at);
        }
        return false;
    }

    private static bool IsIconFont(FontFamily? family)
    {
        var source = family?.Source;
        if (string.IsNullOrEmpty(source))
            return false;
        return source.Contains("Symbol", StringComparison.OrdinalIgnoreCase)
            || source.Contains("Fluent Icons", StringComparison.OrdinalIgnoreCase)
            || source.Contains("MDL2", StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySliderDictionaries(DependencyObject root, LoadedTheme loaded)
    {
        WalkAll(root, element =>
        {
            if (element is TileView or MusicView)
                ThemeResourceApplier.ApplyToElementResources((FrameworkElement)element, loaded);
        });
    }

    private void WatchLightDiscs(DependencyObject root)
    {
        WalkAll(root, element =>
        {
            if (element is not LightDiscs discs)
                return;

            if (_watchedDiscs.TryGetValue(discs, out var existing))
            {
                existing.Attach();
                existing.SyncTile(discs.Tile);
                return;
            }

            var watcher = new DiscWatcher(this, discs);
            _watchedDiscs.Add(discs, watcher);
            _activeDiscWatchers.Add(new WeakReference<DiscWatcher>(watcher));
        });
    }

    private void DetachAllDiscWatchers()
    {
        foreach (var weak in _activeDiscWatchers)
        {
            if (weak.TryGetTarget(out var watcher))
            {
                watcher.Detach();
                _watchedDiscs.Remove(watcher.Discs);
            }
        }
        _activeDiscWatchers.Clear();
    }

    private bool _indicatorStyleQueued;

    private void OnLightDiscsChanged()
    {
        if (IsDefaultActive && !_hasAppliedCustom)
            return;
        if (_indicatorStyleQueued)
            return;
        _indicatorStyleQueued = true;
        _pages.DispatcherQueue.TryEnqueue(() =>
        {
            _indicatorStyleQueued = false;
            if (IsDefaultActive && !_hasAppliedCustom)
                return;
            Guard(() => LightIndicatorStyler.ApplyToTree(_pages, Current.Theme.LightIndicator));
        });
    }

    private TextSnapshot SnapshotText(TextBlock tb) => _originalText.GetValue(tb, static t => new TextSnapshot
    {
        FontFamily = t.FontFamily,
        FontSize = t.FontSize,
        FontWeight = t.FontWeight,
        CharacterSpacing = t.CharacterSpacing,
        HorizontalAlignment = t.HorizontalAlignment,
        Visibility = t.Visibility,
        RenderTransform = t.RenderTransform,
        RenderTransformOrigin = t.RenderTransformOrigin,
    });

    private bool IsCardOrRowGrid(Grid grid) =>
        _originalSurfaces.TryGetValue(grid, out _)
        || (grid.BorderThickness.Left > 0
            && ReferenceEquals(grid.BorderBrush, Application.Current.Resources["CardStrokeBrush"]));

    private void RestoreChrome()
    {
        _compactRoomBar?.Detach();
        _compactRoomBar = null;
        _drawerButton = null;
        _cornerSystemButton = null;
        _navBar?.Detach();
        _navBar = null;
        _chrome.Children.Clear();

        _room.Width = _originalRoomWidth;
        _room.Margin = _originalRoomMargin;
        _room.HorizontalAlignment = _originalRoomAlign;
        if (_capturedRoomBackground && _room.Content is Grid roomGrid)
        {
            roomGrid.Background = _originalRoomBackground;
            roomGrid.BorderThickness = new Thickness(1);
        }

        _strip.VerticalAlignment = _originalStripAlign;
        _strip.Visibility = _model.State == AppState.Starting ? Visibility.Collapsed : Visibility.Visible;
        if (_strip.Content is Grid stripGrid)
        {
            stripGrid.Height = _originalStripHeight;
            if (stripGrid.Children.FirstOrDefault() is FrameworkElement brand)
                brand.Visibility = _originalBrandVisibility;
        }

        _dots.Visibility = Visibility.Visible;
        _dots.PreviousButtonVisibility = PipsPagerButtonVisibility.Visible;
        _dots.NextButtonVisibility = PipsPagerButtonVisibility.Visible;

        if (_originalElementMargin.TryGetValue(_normalTools, out var nMargin))
            _normalTools.Margin = nMargin.Value;
        if (_originalHAlign.TryGetValue(_normalTools, out var nH))
            _normalTools.HorizontalAlignment = nH.Value;
        if (_originalVAlign.TryGetValue(_normalTools, out var nV))
            _normalTools.VerticalAlignment = nV.Value;

        if (_originalElementMargin.TryGetValue(_editTools, out var eMargin))
            _editTools.Margin = eMargin.Value;
        if (_originalHAlign.TryGetValue(_editTools, out var eH))
            _editTools.HorizontalAlignment = eH.Value;
        if (_originalVAlign.TryGetValue(_editTools, out var eV))
            _editTools.VerticalAlignment = eV.Value;
    }

    private void RestoreVisualTree()
    {
        LightIndicatorStyler.RestoreTree(_pages);
        var defaultLoaded = _model.Themes.Current;
        ThemeResourceApplier.ApplyToElementResources(_room, defaultLoaded);
        ThemeResourceApplier.ApplyToElementResources(_lightPanel, defaultLoaded);

        WalkScreens(_pages, view =>
        {
            foreach (var grid in PaddedGrids(view))
            {
                if (_originalPadding.TryGetValue(grid, out var pad))
                    grid.Padding = pad.Value;
            }

            if (view.Content is Grid rootGrid)
            {
                if (view is HomeView && _originalHomeRows.TryGetValue(rootGrid, out var rows) && rootGrid.RowDefinitions.Count >= 2)
                {
                    rootGrid.RowDefinitions[0].Height = rows.Row0;
                    rootGrid.RowDefinitions[1].Height = rows.Row1;
                }
            }
        });

        RestoreSubtree(_pages);
        RestoreSubtree(_room);
        RestoreSubtree(_normalTools);
        RestoreSubtree(_editTools);
        if (_cover.Child is not null)
            RestoreSubtree(_cover.Child);
        DetachAllDiscWatchers();
    }

    private void RestoreSubtree(DependencyObject root)
    {
        var defaultLoaded = _model.Themes.Current;
        WalkAll(root, element =>
        {
            if (element is TextBlock tb && _originalText.TryGetValue(tb, out var textSnap))
            {
                tb.FontFamily = textSnap.FontFamily;
                if (textSnap.ModifiedFontSize)
                {
                    tb.FontSize = textSnap.FontSize;
                    textSnap.ModifiedFontSize = false;
                }
                tb.FontWeight = textSnap.FontWeight;
                tb.CharacterSpacing = textSnap.CharacterSpacing;
                tb.HorizontalAlignment = textSnap.HorizontalAlignment;
                tb.Visibility = textSnap.Visibility;
                tb.RenderTransform = textSnap.RenderTransform;
                tb.RenderTransformOrigin = textSnap.RenderTransformOrigin;
            }
            else if (element is Grid grid)
            {
                var acrylic = grid.Children.OfType<Border>().FirstOrDefault(b => Equals(b.Tag, AcrylicLayerTag));
                if (acrylic is not null)
                    grid.Children.Remove(acrylic);

                if (_originalSurfaces.TryGetValue(grid, out var surfaceSnap))
                {
                    grid.BorderThickness = surfaceSnap.BorderThickness;
                    grid.CornerRadius = surfaceSnap.CornerRadius;
                }
            }
            else if (element is WeatherWidget widget)
            {
                widget.SetCustomStyle(null, null);
                widget.SetTintedStyle(tinted: false, ElementTheme.Dark);
            }
            else if (element is WeatherView view)
            {
                view.SetCustomStyle(null, null);
                view.SetTintedStyle(tinted: false, ElementTheme.Dark);
            }
            else if (element is LightDiscs discs && _watchedDiscs.TryGetValue(discs, out var watcher))
            {
                watcher.Detach();
                _watchedDiscs.Remove(discs);
            }
            else if (element is TileView or MusicView)
            {
                if (element is MusicView music) music.SetPanel(false);
                ThemeResourceApplier.ApplyToElementResources((FrameworkElement)element, defaultLoaded);
            }
        });
    }

    /// <summary>The grids whose padding keeps a screen clear of the room panel and bars. Movies has one for each of its layers.</summary>
    private static IReadOnlyList<Grid> PaddedGrids(UserControl view) =>
        view is MoviesView movies ? movies.Layers : view.Content is Grid root ? [root] : [];

    private static void WalkScreens(DependencyObject from, Action<UserControl> action)
    {
        var count = VisualTreeHelper.GetChildrenCount(from);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is HomeView or LightsView or WeatherView or MusicView or SystemView or RoutinesView or MoviesView)
            {
                action((UserControl)child);
                continue;
            }
            WalkScreens(child, action);
        }
    }

    private static void WalkAll(DependencyObject from, Action<DependencyObject> action)
    {
        var count = VisualTreeHelper.GetChildrenCount(from);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            action(child);
            WalkAll(child, action);
        }
    }
}
