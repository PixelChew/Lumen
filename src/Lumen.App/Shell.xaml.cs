using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.App.Controls;
using Lumen.App.Theming;
using Lumen.Core;
using Lumen.App.Screens;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace Lumen.App;

/// <summary>Everything in the window: wallpaper, sideways screens, room controls and the top strip.</summary>
public sealed partial class Shell : UserControl
{
    /// <summary>The size the screens are designed for. Nothing is ever laid out in less room than this.</summary>
    private const double LeastWidth = 1280;
    private const double LeastHeight = 805;
    private const double Edge = 32;
    private const double BottomEdge = 33;
    private const double Gap = 17;
    private const double PanelWidth = 294;
    private const double PanelHeight = 405;

    private readonly LightPanel _panel = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _clock;
    private readonly Flyout _flyout;
    private readonly ShellLayoutHost _layout;

    public Shell(AppViewModel model)
    {
        Model = model;
        Current = this;
        InitializeComponent();
        Room.Model = model;
        Strip.Status = model.Status;
        ElementCompositionPreview.SetIsTranslationEnabled(Room, true);
        _layout = new ShellLayoutHost(
            model, Root, Pages, Room, _panel, Strip, ThemeBackdrop, ThemeChrome, Cover, NormalTools, EditTools, Dots,
            MoodNow, ShowGlow, SyncRoomForTheme);
        SetTransitions();
        Pages.Loaded += (_, _) => WatchPages();
        Pages.SizeChanged += (_, _) => WatchPages();
        _ = DrawWallpaperAsync();
        Strip.NewsRequested += OnNews;
        Strip.SuggestRequested += OnSuggest;
        Loaded += (_, _) => TryAutoShowNews();
        ShowNews();
        model.Weather.PropertyChanged += (_, _) => _ = DrawWallpaperAsync();
        // The time of day moves on even when the weather does not.
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromMinutes(5);
        _clock.Tick += (_, _) => _ = DrawWallpaperAsync();
        _clock.Start();

        _flyout = new Flyout
        {
            Content = _panel,
            LightDismissOverlayMode = LightDismissOverlayMode.Off,
            FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
            {
                BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"],
                Setters =
                {
                    new Setter(Control.PaddingProperty, new Thickness(0)),
                    new Setter(FrameworkElement.MaxHeightProperty, PanelHeight * 1.25),
                    new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled),
                    new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled),
                },
            },
        };
        AlbumArt.Closed += (_, _) => { _layout.SetAlbumArtOpen(false); ShowGlow(); };
        _flyout.Closed += (_, _) => Model.CloseLight();
        _panel.CloseRequested += (_, _) => Model.CloseLight();
        model.PropertyChanged += OnModel;
        model.Music.PropertyChanged += (_, _) => ShowGlow();
        MakeTip();
        ShowGlow();
    }

    /// <summary>The one shell in the window. Screens made by templates use it to reach the app.</summary>
    public static Shell? Current { get; private set; }

    public AppViewModel Model { get; }

    /// <summary>Pauses or resumes backdrop animations when the screen dimmer turns on or off.</summary>
    public void SetDimmed(bool isDimmed) => _layout.SetDimmed(isDimmed);

    /// <summary>Lets the theme colour a card made after it was put on. Cards can be made before the shell is ready.</summary>
    internal void StyleNewCard(FrameworkElement card) => _layout?.StyleNewCard(card);

    /// <summary>The background for a card in a dialog. Dialogs follow the page, so a card colour meant for the other kind of text is not used there.</summary>
    internal static Microsoft.UI.Xaml.Media.Brush DialogCard(string usual) =>
        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[Current?._layout.HasOwnCardMode == true ? "SubtleFillBrush" : usual];

    /// <summary>Stops everything that moves by itself. Called as the window closes.</summary>
    public void StopMoving()
    {
        _clock.Stop();
        Glow.Stop();
        _layout.Stop();
    }

    public Visibility IsStarting(AppState state) => Ui.Show(state == AppState.Starting);
    public Visibility IsStarted(AppState state) => Ui.Show(state != AppState.Starting);
    public string SelectText(bool isSelecting) => isSelecting ? "Done" : "Select";

    /// <summary>Fills the screen with the cover of the song that is playing, zooming out of the one tapped.</summary>
    public void OpenAlbumArt(CoverArt from)
    {
        if (!Model.Music.HasMusic || Model.Tour is not null) return;
        var place = from.TransformToVisual(Root).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
        AlbumArt.Open(place, new Size(Root.Width, Root.Height), from.Picture);
        _layout.SetAlbumArtOpen(true);
        ShowAlbumArt();
        ShowGlow();
    }

    private void ShowAlbumArt() => AlbumArt.Show(Model.Music.Cover, Model.Music.Title, Model.Music.Byline, Model.Music.Colours);

    /// <summary>Opens the panel beside a tile: on its right if there is room, otherwise on its left.</summary>
    public void OpenLight(TileViewModel tile, FrameworkElement at)
    {
        if (!Model.Hold(tile)) return;
        var place = at.TransformToVisual(Root).TransformBounds(new Rect(0, 0, at.ActualWidth, at.ActualHeight));
        LightUp(place);

        var x = place.Right + Gap;
        if (x + PanelWidth > Root.ActualWidth - Edge + 1) x = place.Left - Gap - PanelWidth;
        var (y, height) = PanelPlace(place);
        _panel.Height = height;
        _panel.Tile = tile;
        _flyout.ShowAt(Root, new FlyoutShowOptions { Position = new Point(x, y), Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    /// <summary>Starts level with the tile and ends level with the bottom tiles, so it never cuts through one.</summary>
    private (double Top, double Height) PanelPlace(Rect tile)
    {
        var bottom = Root.ActualHeight - BottomEdge;
        var height = Math.Clamp(bottom - tile.Top, PanelHeight, PanelHeight * 1.2);
        return (Math.Min(tile.Top, bottom - height), height);
    }

    /// <summary>Dims everything except one place. With no place it dims the lot.</summary>
    private void LightUp(Rect? place)
    {
        DimAll.Rect = new Rect(0, 0, Root.ActualWidth, Root.ActualHeight);
        DimHole.Rect = place ?? new Rect(0, 0, 0, 0);
        Ring.Visibility = Ui.Show(place is not null);
        if (place is { } at)
        {
            (Ring.Width, Ring.Height) = (at.Width, at.Height);
            Canvas.SetLeft(Ring, at.X);
            Canvas.SetTop(Ring, at.Y);
        }
        Dim.Visibility = Visibility.Visible;
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppViewModel.OpenLight) when Model.OpenLight is null:
                if (Model.Tour is null) Dim.Visibility = Visibility.Collapsed;
                _flyout.Hide();
                break;
            case nameof(AppViewModel.Setup) or nameof(AppViewModel.IsSettingsOpen):
                ShowCover();
                break;
            case nameof(AppViewModel.EditColours):
                ColoursPanel.Edit = Model.EditColours;
                ColoursPanel.Visibility = Ui.Show(Model.EditColours is not null);
                break;
            case nameof(AppViewModel.UpdatesText):
                ShowNews();
                TryAutoShowNews();
                break;
            case nameof(AppViewModel.IsMainShown):
                ShowGlow();
                TryAutoShowNews();
                break;
            case nameof(AppViewModel.Tour):
                ShowGlow();
                _ = ShowTourAsync();
                TryAutoShowNews();
                break;
            case nameof(AppViewModel.ScreenIndex):
                ShowPage();
                break;
            case nameof(AppViewModel.IsRoomShown):
                ShowRoom(_layout.ShouldShowVerticalRoom(Model.Screen));
                break;
            case nameof(AppViewModel.Screen):
                ShowGlow();
                _layout.OnScreenChanged();
                ShowRoom(_layout.ShouldShowVerticalRoom(Model.Screen));
                break;
        }
    }

    private bool _isSuggestOpen;

    private async void OnSuggest(object? sender, EventArgs e)
    {
        if (_isSuggestOpen || Model.Updates is not { } updates) return;
        _isSuggestOpen = true;
        try { await new SuggestDialog(updates) { XamlRoot = XamlRoot, RequestedTheme = Root.ActualTheme }.ShowAsync(); }
        catch (Exception ex) { Log.Warning("Updates", "Could not show the suggestion box", ex); }
        finally { _isSuggestOpen = false; }
    }

    private bool _isNewsOpen;
    private bool _hasAutoShownNews;

    private void ShowNews() => Strip.ShowNews(Model.Updates?.HasNews == true);

    private void TryAutoShowNews()
    {
        if (_hasAutoShownNews || _isNewsOpen || _isSuggestOpen) return;
        if (!IsLoaded || XamlRoot is null) return;
        if (!Model.IsMainShown || Model.Tour is not null) return;
        if (Model.Updates?.HasNews != true || Model.Updates.Progress is { IsClosing: true }) return;
        _hasAutoShownNews = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Model.IsMainShown || Model.Tour is not null || Model.Updates?.HasNews != true || Model.Updates.Progress is { IsClosing: true })
            {
                _hasAutoShownNews = false;
                return;
            }
            _ = OpenNewsAsync();
        });
    }

    private void OnNews(object? sender, EventArgs e) => _ = OpenNewsAsync();

    /// <summary>Opens the What's new dialog, from first launch, the megaphone, or the Updates menu.</summary>
    public async Task OpenNewsAsync()
    {
        if (_isNewsOpen || Model.Updates is not { } updates || XamlRoot is null) return;
        _isNewsOpen = true;
        try
        {
            var dialog = new NewsDialog { XamlRoot = XamlRoot, RequestedTheme = Root.ActualTheme };
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var shown = dialog.ShowAsync().AsTask();
            await dialog.LoadAsync(updates, stop.Token);
            await shown;
            // Notes that could not be fetched keep the megaphone there to try again.
            if (dialog.WasRead && updates.HasNews) updates.NewsRead();
        }
        catch (Exception ex) { Log.Warning("Updates", "Could not show what's new", ex); }
        finally
        {
            _isNewsOpen = false;
            ShowNews();
        }
    }

    private void ShowCover()
    {
        Cover.Child = Model.Setup is { } setup ? new SetupView(setup) : Model.IsSettingsOpen ? new SettingsView() : null;
        var isCovered = Cover.Child is not null;
        Cover.Visibility = Ui.Show(isCovered);
        _layout.OnCoverChanged(isCovered);
        ShowGlow();
    }

    private void ShowGlow()
    {
        var isMusicShown = Model.IsMainShown && Model.Screen is MusicScreenViewModel && Model.Music.HasMusic;
        if (AlbumArt.IsOpen)
        {
            // Closes by itself when the music stops or something else takes the screen.
            if (isMusicShown && Cover.Child is null && Model.Tour is null) ShowAlbumArt();
            else
            {
                AlbumArt.Close();
                _layout.SetAlbumArtOpen(false);
            }
        }
        // The glow is hidden behind the album art, so it rests.
        var showGlow = isMusicShown && _layout.AllowAlbumGlow;
        Glow.Show(showGlow, showGlow && Model.Music.IsPlaying && !AlbumArt.IsOpen, Model.Music.Colours);
    }

    /// <summary>With enough room everything keeps its real size and spreads out. With less, the whole screen shrinks together.</summary>
    private void OnSize(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        if (width <= 0 || height <= 0) return;
        var zoom = Math.Min(1, Math.Min(width / LeastWidth, height / LeastHeight));
        Zoom.ScaleX = Zoom.ScaleY = zoom;
        (Root.Width, Root.Height) = (width / zoom, height / zoom);
        // The pager sizes its pages from the window unless it is told otherwise.
        (Pages.Width, Pages.Height) = (Root.Width, Root.Height);
    }

    private bool _isRoomIn = true;
    private int _roomTurn;

    private void SyncRoomForTheme()
    {
        var want = _layout.ShouldShowVerticalRoom(Model.Screen);
        var visual = ElementCompositionPreview.GetElementVisual(Room);
        visual.StopAnimation("Translation");
        _isRoomIn = want;
        ++_roomTurn;
        Room.Visibility = Ui.Show(want);
        Room.IsHitTestVisible = want;
        if (want)
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        _ = DrawWallpaperAsync();
    }

    /// <summary>
    /// Slides the room controls in from the left edge, or out past it. A change part way carries on from wherever
    /// they are. The graphics chip does the sliding.
    /// </summary>
    private void ShowRoom(bool isShown)
    {
        var sidebarPos = _layout.SidebarPosition;
        if (sidebarPos is not (Lumen.Core.Theming.SidebarPosition.Left or Lumen.Core.Theming.SidebarPosition.Right))
            isShown = false;

        if (isShown == _isRoomIn) return;
        _isRoomIn = isShown;
        var turn = ++_roomTurn;
        if (isShown) Room.Visibility = Visibility.Visible;
        Room.IsHitTestVisible = isShown;

        var visual = ElementCompositionPreview.GetElementVisual(Room);
        var durationMs = _layout.RoomSlideMs(isShown);
        if (durationMs <= 0)
        {
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", isShown ? Vector3.Zero : _layout.RoomSlideOffset);
            if (!isShown) Room.Visibility = Visibility.Collapsed;
            return;
        }

        var compositor = visual.Compositor;
        var move = compositor.CreateVector3KeyFrameAnimation();
        // With no first key frame it starts from where the panel is now.
        move.InsertKeyFrame(1, isShown ? Vector3.Zero : _layout.RoomSlideOffset,
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1)));
        move.Duration = TimeSpan.FromMilliseconds(durationMs);

        var batch = compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        visual.StartAnimation("Translation", move);
        batch.Completed += (_, _) => { if (turn == _roomTurn && !isShown) Room.Visibility = Visibility.Collapsed; };
        batch.End();
    }

    private bool _isWatchingPages;
    private bool _isDragging;
    private double _dragFrom;
    private int _dragPage;

    /// <summary>
    /// A swipe says where it is heading before the page changes, so the room controls can move straight away.
    /// </summary>
    private void WatchPages()
    {
        if (_isWatchingPages) return;
        _pageScroller ??= Descendant<ScrollViewer>(Pages, _ => true);
        if (_pageScroller is not { } scroller) return;
        _isWatchingPages = true;
        scroller.DirectManipulationStarted += (_, _) => (_isDragging, _dragFrom, _dragPage) = (true, scroller.HorizontalOffset, Pages.SelectedIndex);
        scroller.ViewChanging += (_, e) =>
        {
            if (!_isDragging || _isTravelling || scroller.ViewportWidth <= 0) return;
            // Counted in screen widths, which holds whether the pager measures in pixels or in pages.
            var page = _dragPage + (int)Math.Round((e.FinalView.HorizontalOffset - _dragFrom) / scroller.ViewportWidth);
            if (page >= 0 && page < Model.Screens.Count) ShowRoom(_layout.ShouldShowVerticalRoom(Model.Screens[page]));
        };
        scroller.DirectManipulationCompleted += (_, _) =>
        {
            _isDragging = false;
            ShowRoom(_layout.ShouldShowVerticalRoom(Model.Screen));
        };
    }

    private static readonly TimeSpan LongestSlide = TimeSpan.FromMilliseconds(700);
    /// <summary>By now a page is nearly in place, so the next can follow without a visible stop.</summary>
    private static readonly TimeSpan PassingSlide = TimeSpan.FromMilliseconds(260);
    private ScrollViewer? _pageScroller;
    private bool _isTravelling;
    private int _passing = -1;

    private void OnPage(object sender, SelectionChangedEventArgs e)
    {
        WatchPages();
        // Pages passed on the way somewhere else are not chosen.
        if (_isTravelling && Pages.SelectedIndex == _passing) return;
        _passing = -1;
        Model.ScreenIndex = Pages.SelectedIndex;
    }

    /// <summary>Slides past every page on the way. The tour goes straight there, because it points at things on the page.</summary>
    private async void ShowPage()
    {
        if (_isTravelling || Pages.SelectedIndex == Model.ScreenIndex) return;
        var transition = _layout.PageTransition;
        if (Model.Tour is not null || !Model.IsMainShown || transition == Lumen.Core.Theming.PageTransitionKind.None)
        {
            Pages.UseTouchAnimationsForAllNavigation = false;
            Pages.SelectedIndex = Model.ScreenIndex;
            Pages.UseTouchAnimationsForAllNavigation = transition != Lumen.Core.Theming.PageTransitionKind.None;
            return;
        }
        if (transition == Lumen.Core.Theming.PageTransitionKind.Fade)
        {
            Pages.UseTouchAnimationsForAllNavigation = false;
            Pages.SelectedIndex = Model.ScreenIndex;
            Pages.UseTouchAnimationsForAllNavigation = true;
            var visual = ElementCompositionPreview.GetElementVisual(Pages);
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0.35f);
            fade.InsertKeyFrame(1, 1f);
            fade.Duration = TimeSpan.FromMilliseconds(Math.Clamp(220.0 / Math.Max(0.25, _layout.MotionSpeed), 60, 600));
            visual.StartAnimation("Opacity", fade);
            return;
        }
        _isTravelling = true;
        Pages.UseTouchAnimationsForAllNavigation = true;
        try
        {
            // The place to go is read each time, so a new choice on the way is followed.
            while (Pages.SelectedIndex >= 0 && Pages.SelectedIndex != Model.ScreenIndex)
            {
                _passing = Pages.SelectedIndex + Math.Sign(Model.ScreenIndex - Pages.SelectedIndex);
                var landed = NextLanding(_passing == Model.ScreenIndex ? LongestSlide : PassingSlide);
                Pages.SelectedIndex = _passing;
                await landed;
            }
        }
        finally
        {
            _isTravelling = false;
            _passing = -1;
            // A page further away is only made on arrival, after the theme was last put on.
            _layout.OnScreenChanged();
        }
    }

    /// <summary>Ends when the slide has stopped, or after the longest time.</summary>
    private async Task NextLanding(TimeSpan longest)
    {
        _pageScroller ??= Descendant<ScrollViewer>(Pages, _ => true);
        if (_pageScroller is not { } scroller) return;
        var done = new TaskCompletionSource();
        void OnMoved(object? sender, ScrollViewerViewChangedEventArgs e) { if (!e.IsIntermediate) done.TrySetResult(); }
        scroller.ViewChanged += OnMoved;
        await Task.WhenAny(done.Task, Task.Delay(longest));
        scroller.ViewChanged -= OnMoved;
    }
    private void OnSystem(object? sender, EventArgs e) => Model.ShowSystem();

    private async void OnChooseLights(object sender, RoutedEventArgs e)
    {
        var choose = Model.ChooseLights();
        var dialog = new ChooseLightsDialog(choose) { XamlRoot = XamlRoot, RequestedTheme = Root.ActualTheme };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Model.KeepChoice(choose);
    }

    private Mood? _mood;
    private int _wallpaperTurn;

    private Mood MoodNow()
    {
        var weather = Model.Weather;
        // Nothing is known until the first reading arrives.
        var sky = string.IsNullOrEmpty(weather.Temperature) ? (Sky?)null : weather.Sky;
        return Mood.At(DateTime.Now.Hour, sky, weather.IsNight, weather.IsSunset);
    }

    /// <summary>
    /// Drawn in the background, and only when the time of day or the weather changes. The first fades in from a
    /// plain colour, and each one after it fades in over the last.
    /// </summary>
    private async Task DrawWallpaperAsync()
    {
        var mood = MoodNow();
        if (_layout.RefreshWeatherBackdrop(mood)) return;
        if (mood == _mood) return;
        _mood = mood;
        var turn = ++_wallpaperTurn;
        const int width = 1280, height = 805;
        var pixels = await Task.Run(() => Backdrop.Draw(width, height, mood));
        if (turn != _wallpaperTurn) return;
        var picture = new WriteableBitmap(width, height);
        pixels.CopyTo(0, picture.PixelBuffer, 0, pixels.Length);
        picture.Invalidate();

        var visual = ElementCompositionPreview.GetElementVisual(NextWallpaper);
        visual.Opacity = 0;
        NextWallpaper.Source = picture;
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1);
        fade.Duration = TimeSpan.FromSeconds(2);
        var batch = visual.Compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) => { if (turn == _wallpaperTurn) Wallpaper.Source = picture; };
        batch.End();
    }

    /// <summary>
    /// The room controls slide off to the left on System, the colour editor rises from the bottom, and whole pages fade.
    /// The graphics chip runs all of these.
    /// </summary>
    private void SetTransitions()
    {
        Slide(ColoursPanel, new Vector3(0, 340, 0));
        Fade(Starting);
        Fade(Main);
        Fade(Cover);
    }

    private static void Slide(UIElement element, Vector3 away)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0, 0), new Vector2(0, 1));

        var slideIn = compositor.CreateVector3KeyFrameAnimation();
        slideIn.Target = "Translation";
        slideIn.InsertKeyFrame(0, away);
        slideIn.InsertKeyFrame(1, Vector3.Zero, ease);
        slideIn.Duration = TimeSpan.FromMilliseconds(300);

        var slideOut = compositor.CreateVector3KeyFrameAnimation();
        slideOut.Target = "Translation";
        slideOut.InsertKeyFrame(1, away);
        slideOut.Duration = TimeSpan.FromMilliseconds(200);

        ElementCompositionPreview.SetImplicitShowAnimation(element, slideIn);
        ElementCompositionPreview.SetImplicitHideAnimation(element, slideOut);
    }

    private static void Fade(UIElement element)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(element).Compositor;
        ElementCompositionPreview.SetImplicitShowAnimation(element, To(0, 1, 300));
        ElementCompositionPreview.SetImplicitHideAnimation(element, To(1, 0, 180));

        Microsoft.UI.Composition.ScalarKeyFrameAnimation To(float from, float to, double time)
        {
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = "Opacity";
            fade.InsertKeyFrame(0, from);
            fade.InsertKeyFrame(1, to);
            fade.Duration = TimeSpan.FromMilliseconds(time);
            return fade;
        }
    }
}
