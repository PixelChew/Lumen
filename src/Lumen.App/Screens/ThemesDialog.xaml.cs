using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Lumen.App.Theming;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Screens;

/// <summary>
/// One theme in the list, with the brushes and picture for its small preview.
/// </summary>
public sealed class ThemeCardItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Meta { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsBuiltIn { get; set; }
    public bool IsActive { get; set; }
    public Brush FillBrush { get; set; } = null!;
    public Brush BackgroundBrush { get; set; } = null!;
    public Brush CardBrush { get; set; } = null!;
    public Brush AccentBrush { get; set; } = null!;
    public Brush TextBrush { get; set; } = null!;
    public Brush OutlineBrush { get; set; } = null!;
    public Thickness OutlineThickness { get; set; }
    public ImageSource? PreviewImage { get; set; }
    public Visibility PreviewImageVisibility => PreviewImage is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DescriptionVisibility => string.IsNullOrWhiteSpace(Description) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ActiveVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// Picks, imports, exports and removes themes.
/// </summary>
public sealed partial class ThemesDialog : ContentDialog
{
    private readonly ThemeViewModel _themes;

    public ThemesDialog(ThemeViewModel themes)
    {
        _themes = themes;
        InitializeComponent();
        DialogUi.ForTouch(this);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RebuildCards();
        UpdateStatus();
    }

    public ObservableCollection<ThemeCardItem> Cards { get; } = [];

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _themes.PropertyChanged += OnThemesChanged;
        _themes.Available.CollectionChanged += OnAvailableChanged;
        await _themes.RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _themes.PropertyChanged -= OnThemesChanged;
        _themes.Available.CollectionChanged -= OnAvailableChanged;
    }

    private bool _rebuildQueued;

    private void OnThemesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ThemeViewModel.Current) or nameof(ThemeViewModel.ActiveId))
            ScheduleRebuildCards();

        if (e.PropertyName is nameof(ThemeViewModel.StatusMessage) or nameof(ThemeViewModel.HasError)
            or nameof(ThemeViewModel.IsBusy) or nameof(ThemeViewModel.Current))
            UpdateStatus();
    }

    private void OnAvailableChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRebuildCards();

    private void ScheduleRebuildCards()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            RebuildCards();
        });
    }

    private void RebuildCards()
    {
        var activeId = _themes.ActiveId;
        var strokeBrush = (Brush)Application.Current.Resources["CardStrokeBrush"];
        Cards.Clear();

        foreach (var summary in _themes.Available)
        {
            var isActive = string.Equals(summary.Id, activeId, StringComparison.OrdinalIgnoreCase);
            var accentBrush = new SolidColorBrush(ThemeResourceApplier.ToColor(summary.PreviewAccent));
            var authorText = string.IsNullOrWhiteSpace(summary.Author) ? "" : $"{summary.Author} · ";
            Cards.Add(new ThemeCardItem
            {
                Id = summary.Id,
                Name = summary.Name,
                Meta = $"{authorText}{summary.PreviewBadge}",
                Description = summary.Description,
                IsBuiltIn = summary.IsBuiltIn,
                IsActive = isActive,
                FillBrush = Shell.DialogCard("RowBrush"),
                BackgroundBrush = new SolidColorBrush(ThemeResourceApplier.ToColor(summary.PreviewBackground)),
                CardBrush = new SolidColorBrush(ThemeResourceApplier.ToColor(summary.PreviewCard)),
                AccentBrush = accentBrush,
                TextBrush = new SolidColorBrush(ThemeResourceApplier.ToColor(summary.PreviewText)),
                OutlineBrush = isActive ? accentBrush : strokeBrush,
                OutlineThickness = new Thickness(isActive ? 2 : 1),
                PreviewImage = TryLoadPreviewImage(summary.PreviewImagePath),
            });
        }

        UpdateRemoveButton();
    }

    private static BitmapImage? TryLoadPreviewImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 480,
                DecodePixelType = DecodePixelType.Physical,
                CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            };
            bitmap.SetSource(stream.AsRandomAccessStream());
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void UpdateRemoveButton()
    {
        var active = _themes.Available.FirstOrDefault(t => string.Equals(t.Id, _themes.ActiveId, StringComparison.OrdinalIgnoreCase));
        var canRemove = active is { IsBuiltIn: false };
        RemoveButton.Visibility = canRemove ? Visibility.Visible : Visibility.Collapsed;
        RemoveButton.IsEnabled = canRemove && !_themes.IsBusy;
    }

    private void UpdateStatus()
    {
        ImportButton.IsEnabled = !_themes.IsBusy;
        ExportButton.IsEnabled = !_themes.IsBusy;
        UpdateRemoveButton();

        if (string.IsNullOrWhiteSpace(_themes.StatusMessage))
        {
            StatusBar.IsOpen = false;
            return;
        }

        StatusBar.Severity = _themes.HasError
            ? InfoBarSeverity.Error
            : _themes.Issues.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
        StatusBar.Message = _themes.StatusMessage;
        StatusBar.IsOpen = true;
    }

    private async void OnThemeClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ThemeCardItem card) return;
        await _themes.SelectAsync(card.Id);
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        string? path;
        try
        {
            path = await ThemePickerHelper.PickImportFileAsync();
        }
        catch (Exception)
        {
            StatusBar.Severity = InfoBarSeverity.Error;
            StatusBar.Message = "Couldn't open file picker";
            StatusBar.IsOpen = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(path)) return;
        var result = await _themes.ImportAsync(path);
        if (result.Succeeded && result.Theme is not null)
            await _themes.SelectAsync(result.Theme.Id);
    }

    private async void OnExportStarter(object sender, RoutedEventArgs e)
    {
        string? path;
        try
        {
            path = await ThemePickerHelper.PickExportFileAsync("my-theme");
        }
        catch (Exception)
        {
            StatusBar.Severity = InfoBarSeverity.Error;
            StatusBar.Message = "Couldn't open save dialog";
            StatusBar.IsOpen = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(path)) return;
        await _themes.ExportStarterAsync(path);
    }

    private string _removing = "";

    // What the question names is what goes, even if the theme in use changes meanwhile.
    private void OnRemoveOpening(object? sender, object e)
    {
        _removing = _themes.ActiveId;
        var name = _themes.Available.FirstOrDefault(t => string.Equals(t.Id, _removing, StringComparison.OrdinalIgnoreCase))?.Name;
        RemoveQuestion.Text = $"Remove {name ?? "this theme"}?";
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        RemoveFlyout.Hide();
        await _themes.DeleteAsync(_removing);
    }
}
