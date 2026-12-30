using System.Collections.ObjectModel;
using System.ComponentModel;
using Lumen.App.Controls;
using Lumen.Core;
using Lumen.Presentation.Screens;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

/// <summary>
/// Movies and TV screen: weekly trending overview, All/Movies/TV filter, dedicated search bar,
/// fullscreen Genres picker, Your services chooser, and per-title profile.
/// </summary>
public sealed partial class MoviesView : UserControl
{
    private CancellationTokenSource? _searchCts;
    private bool _isDialogOpen;
    private ObservableCollection<Pick>? _shownPicks;
    private (int, bool)? _shownTitle;

    public MoviesView()
    {
        // Read first, because the selector starts on All and would set the filter back.
        var filter = Movies.Filter;
        InitializeComponent();
        KindBar.SelectedItem = filter switch { MediaFilter.Movies => KindMovies, MediaFilter.Tv => KindTv, _ => KindAll };
        Movies.Filter = filter;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Refresh();
    }

    public MoviesViewModel Movies { get; } = Shell.Current!.Model.Movies;

    /// <summary>What a theme moves clear of its bars. The picture behind a title still fills the screen.</summary>
    internal IReadOnlyList<Grid> Layers => [BrowseLayer, GenresLayer, ProfileContent];

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Movies.PropertyChanged += OnMoviesChanged;
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Movies.PropertyChanged -= OnMoviesChanged;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
    }

    private void OnKindChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        Movies.Filter = sender.SelectedItem == KindMovies ? MediaFilter.Movies
            : sender.SelectedItem == KindTv ? MediaFilter.Tv
            : MediaFilter.All;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        _ = RunSearchAsync(sender.Text, wait: true);
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => _ = RunSearchAsync(args.QueryText, wait: false);

    /// <summary>Waits for a short pause in the typing, so TMDB is not asked about every letter.</summary>
    private async Task RunSearchAsync(string query, bool wait)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        if (wait && !string.IsNullOrWhiteSpace(query))
        {
            try { await Task.Delay(TimeSpan.FromMilliseconds(300), ct); }
            catch (OperationCanceledException) { return; }
        }
        Movies.Search(query);
    }

    private void OnListScrolled(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNear();

    // After the layout is done, when the scroller knows the new height.
    private void OnListSized(object sender, SizeChangedEventArgs e) => DispatcherQueue.TryEnqueue(LoadMoreIfNear);

    /// <summary>Fetches more titles about four rows before the end of the list, so scrolling does not have to stop.</summary>
    private void LoadMoreIfNear()
    {
        if (!IsLoaded || !Movies.IsBrowseOpen || ListScroller.ViewportHeight <= 0) return;
        if (ListScroller.ExtentHeight - ListScroller.VerticalOffset - ListScroller.ViewportHeight < 1100) Movies.LoadMore();
    }

    private void OnViewGenres(object sender, RoutedEventArgs e) => Movies.OpenGenres();
    private void OnBackFromGenres(object sender, RoutedEventArgs e) => Movies.CloseGenres();
    private void OnClearGenres(object sender, RoutedEventArgs e) => Movies.ClearGenres();

    private void OnGenreCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string genre }) Movies.SelectGenreAndClose(genre);
    }

    private async void OnChooseServices(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen || XamlRoot is null) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new YourServicesDialog(Movies.MyServices, Movies.LogoFor) { XamlRoot = XamlRoot, RequestedTheme = ElementTheme.Dark };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) Movies.SetMyServices(dialog.Chosen);
        }
        catch (Exception ex) { Log.Warning("Movies", "Could not open Your services", ex); }
        finally { _isDialogOpen = false; }
    }

    private void OnHeroClick(object sender, RoutedEventArgs e)
    {
        if (Movies.Hero is { } hero) _ = Movies.OpenPickAsync(hero);
    }

    private void OnPosterClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Pick pick }) _ = Movies.OpenPickAsync(pick);
    }

    private void OnBackFromProfile(object sender, RoutedEventArgs e) => Movies.ClosePick();
    private void OnRetry(object sender, RoutedEventArgs e) => Movies.RetryNow();
    private void OnRetryMore(object sender, RoutedEventArgs e) => Movies.RetryMore();

    // Only what changed is drawn again. The rest is bound in the XAML.
    private void OnMoviesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MoviesViewModel.Hero):
                RefreshHero();
                break;
            case nameof(MoviesViewModel.GridPicks):
                RefreshPosters();
                break;
            case nameof(MoviesViewModel.GenreCards):
                GenresGrid.ItemsSource = Movies.GenreCards.ToList();
                break;
            case nameof(MoviesViewModel.SelectedDetails):
            case nameof(MoviesViewModel.SelectedWatchOptions):
            case nameof(MoviesViewModel.IsLoadingDetails):
                RefreshProfile();
                break;
        }
    }

    private void Refresh()
    {
        // The search outlives this screen, so the box has to show it to be cleared.
        SearchBox.Text = Movies.SearchQuery;
        RefreshHero();
        RefreshPosters();
        GenresGrid.ItemsSource = Movies.GenreCards.ToList();
        RefreshProfile();
    }

    private void RefreshHero()
    {
        var hero = Movies.Hero;
        HeroButton.Visibility = Ui.Show(hero is not null);
        if (hero is null) return;
        HeroArt.Cover = hero.Backdrop ?? hero.Poster;
        HeroTitle.Text = hero.Title;
        HeroMeta.Text = hero.SummaryLine;
        HeroServices.Text = hero.ServicesLine;
        HeroServices.Visibility = Ui.Show(hero.ServicesLine.Length > 0);
    }

    /// <summary>More of the same list arrives in the same collection. Only a different list starts again from the top.</summary>
    private void RefreshPosters()
    {
        if (ReferenceEquals(_shownPicks, Movies.GridPicks)) return;
        _shownPicks = Movies.GridPicks;
        PosterGrid.ItemsSource = _shownPicks;
        ListScroller.ChangeView(null, 0, null, true);
    }

    private void RefreshProfile()
    {
        var details = Movies.SelectedDetails;
        if (details is null)
        {
            _shownTitle = null;
            return;
        }

        ProfileBackdrop.Cover = details.Backdrop ?? details.Poster;
        ProfileTitle.Text = details.Title;
        ProfileMeta.Text = details.MetaLine;
        ProfileOverview.Text = details.Overview;
        // Details arrive in steps. Only another title closes the description again.
        if (_shownTitle != (details.Id, details.IsTv))
        {
            _shownTitle = (details.Id, details.IsTv);
            ShowWholeOverview(false);
            ProfileScroller.ChangeView(null, 0, null, true);
        }

        ProfileCredits.Children.Clear();
        AddCreditRow(details.LeadCreditLabel, details.LeadCredit);
        AddCreditRow(details.SecondCreditLabel, details.SecondCredit);
        AddCreditRow(details.Cast is { Length: > 0 } ? "With" : null, details.Cast);
        AddCreditRow(details.FourthCreditLabel, details.FourthCredit);

        WatchOnList.Children.Clear();
        foreach (var option in Movies.SelectedWatchOptions)
        {
            WatchOnList.Children.Add(BuildWatchOption(option));
        }
        NoWatchOnText.Visibility = Ui.Show(!Movies.IsLoadingDetails && Movies.SelectedWatchOptions.Count == 0);
    }

    private void OnMore(object sender, RoutedEventArgs e) => ShowWholeOverview(ProfileOverview.MaxLines != 0);

    private void OnOverviewTrimmed(TextBlock sender, IsTextTrimmedChangedEventArgs args) => ShowMore();

    private void ShowWholeOverview(bool isWhole)
    {
        ProfileOverview.MaxLines = isWhole ? 0 : 3;
        ProfileMore.Content = isWhole ? "Less" : "More";
        ShowMore();
    }

    private void ShowMore() => ProfileMore.Visibility = Ui.Show(ProfileOverview.MaxLines == 0 || ProfileOverview.IsTextTrimmed);

    private void AddCreditRow(string? label, string? value)
    {
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value)) return;
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new TextBlock
        {
            Text = label,
            FontSize = 15,
            Foreground = (Brush)Application.Current.Resources["QuietTextBrush"],
        };
        var right = new TextBlock
        {
            Text = value,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        ProfileCredits.Children.Add(row);
    }

    /// <summary>A tick in a circle. A screen reader says the words it stands for.</summary>
    private static TextBlock Tick(string meaning)
    {
        var tick = new TextBlock
        {
            Text = "\uEC61",
            FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
            FontSize = 18,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"],
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(tick, meaning);
        return tick;
    }

    private static StackPanel BuildWatchOption(WatchOptionViewModel option)
    {
        var badge = new ServiceBadge(option.Name, option.Badge, option.Logo, 44, 8);

        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = option.Name, FontSize = 16, FontWeight = FontWeights.SemiBold },
                option.IsMine ? Tick(option.Subtitle) : new TextBlock
                {
                    Text = option.Subtitle,
                    FontSize = 14,
                    Opacity = 0.8,
                },
            },
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { badge, text },
        };
    }
}
