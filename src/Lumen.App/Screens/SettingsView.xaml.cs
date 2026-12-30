using Lumen.App.Controls;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

public sealed partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    public AppViewModel App { get; } = Shell.Current!.Model;

    /// <summary>The rows share the screen, so the last one ends where every other screen ends.</summary>
    private void OnSize(object sender, SizeChangedEventArgs e)
    {
        var count = Rows.Children.Count;
        var height = Math.Max(58, Math.Floor((e.NewSize.Height - 156 - 37 - Rows.Spacing * (count - 1)) / count));
        foreach (var row in Rows.Children)
        {
            if (row == Account) AccountHeader.Height = height - 2;
            else row.SetValue(HeightProperty, height);
        }
    }

    public string OnOff(bool isOn) => isOn ? "On" : "Off";

    private void OnSignOut(object sender, RoutedEventArgs e) => _ = App.SignOutAsync();
    private bool _isDialogOpen;

    private async void OnPages(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new PageOrderDialog(App.Pages) { XamlRoot = XamlRoot, RequestedTheme = RootTheme() };
            DialogUi.ForTouch(dialog);
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) App.KeepPageOrder(dialog.Pages.Select(p => p.Page));
        }
        finally { _isDialogOpen = false; }
    }

    private async void OnMovies(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new MoviesDialog(App.Movies) { XamlRoot = XamlRoot, RequestedTheme = ElementTheme.Dark };
            await dialog.ShowAsync();
        }
        finally { _isDialogOpen = false; }
    }

    private async void OnUpdates(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen || App.Updates is not { } updates) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new UpdatesDialog(updates) { XamlRoot = XamlRoot, RequestedTheme = RootTheme() };
            DialogUi.ForTouch(dialog);
            await dialog.ShowAsync();
            if (dialog.WantsNews && Shell.Current is { } shell) await shell.OpenNewsAsync();
        }
        finally { _isDialogOpen = false; }
    }

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen || !App.HasBackup) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new BackupDialog(App) { XamlRoot = XamlRoot, RequestedTheme = RootTheme() };
            await dialog.ShowAsync();
        }
        finally { _isDialogOpen = false; }
    }

    private async void OnThemes(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen) return;
        _isDialogOpen = true;
        try
        {
            var dialog = new ThemesDialog(App.Themes) { XamlRoot = XamlRoot, RequestedTheme = RootTheme() };
            await dialog.ShowAsync();
        }
        finally { _isDialogOpen = false; }
    }

    private ElementTheme RootTheme() => Shell.Current?.ActualTheme ?? ElementTheme.Dark;

    private void OnSpeaker(object sender, RoutedEventArgs e) => SpeakerButton.ShowSpeakers(App.Music, Speaker);
}
