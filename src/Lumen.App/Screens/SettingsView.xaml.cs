using Lumen.App.Controls;
using Lumen.Core;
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
        var count = Rows.Children.Count(row => row is FrameworkElement { Visibility: Visibility.Visible });
        if (count == 0) return;
        var height = Math.Max(58, Math.Floor((e.NewSize.Height - 156 - 37 - Rows.Spacing * (count - 1)) / count));
        foreach (var row in Rows.Children)
            row.SetValue(HeightProperty, height);
    }

    public string OnOff(bool isOn) => isOn ? "On" : "Off";

    private bool _isDialogOpen;

    private async void OnLighting(object sender, RoutedEventArgs e)
    {
        if (_isDialogOpen) return;
        _isDialogOpen = true;
        try
        {
            while (true)
            {
                var dialog = new LightingDialog(App) { XamlRoot = XamlRoot, RequestedTheme = RootTheme() };
                await dialog.ShowAsync();
                switch (dialog.Selection)
                {
                    case "lights": App.ChangeLights(); return;
                    case "meross":
                        if (!App.IsMerossSignedIn) { App.ReconnectMeross(); return; }
                        if (await ShowMerossAccountAsync()) return;
                        break;
                    case "tapo":
                        if (await ShowTapoAsync()) return;
                        break;
                    case { } id when App.LanSetup(id) is { } lan:
                        if (await ShowLanAsync(lan)) return;
                        break;
                    default: return;
                }
            }
        }
        finally { _isDialogOpen = false; }
    }

    private async Task<bool> ShowMerossAccountAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = RootTheme(), Title = "Meross account",
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 16,
                Text = $"{App.AccountText}\n\nSigning out opens Lumen's Meross sign-in again. Sign back into the same account to keep your existing Meross lights and groups." },
            PrimaryButtonText = "Sign out", CloseButtonText = "Back", DefaultButton = ContentDialogButton.Close
        };
        DialogUi.ForTouch(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        await App.SignOutAsync();
        return true;
    }

    private async Task<bool> ShowTapoAsync()
    {
        if (App.TapoSetup is not { } setup) return false;
        var modeBox = new ComboBox
        {
            Header = "Connection",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Items = { "Local Wi-Fi (same network)", "TP-Link Cloud (any network)" },
            SelectedIndex = setup.UsesCloud ? 1 : 0,
        };
        var username = new TextBox { Header = "Tapo account email", IsSpellCheckEnabled = false };
        var password = new PasswordBox { Header = "Tapo account password" };
        const string localNote = "Experimental. Works with Tapo bulbs and light strips on your Wi-Fi. Sign in with your Tapo account and Lumen finds them automatically. "
            + "If a light does not show up, turn on Third-Party Compatibility in the Tapo app under Me, then Third-Party Services, or switch to TP-Link Cloud.";
        const string cloudNote = "Experimental. Connects through TP-Link Cloud so your Tapo lights work even on a different Wi-Fi network. "
            + "Sign in with your Tapo account email and password.";
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = setup.UsesCloud ? cloudNote : localNote };
        modeBox.SelectionChanged += (_, _) => note.Text = modeBox.SelectedIndex == 1 ? cloudNote : localNote;
        try
        {
            return await ShowFindLightsAsync("Tapo lights", note, [modeBox, username, password], setup.LightCount > 0, "Sign in and restart",
                token => setup.ConfigureAsync(username.Text, password.Password,
                    modeBox.SelectedIndex == 1 ? TapoConnectionMode.Cloud : TapoConnectionMode.Local, token),
                setup.Forget);
        }
        finally { password.Password = ""; }
    }

    private Task<bool> ShowLanAsync(ILanBulbSetup setup) => ShowFindLightsAsync(setup.Name,
        new TextBlock { TextWrapping = TextWrapping.Wrap, Text = setup.Instructions }, [],
        setup.LightCount > 0, "Find and restart", setup.ConfigureAsync, setup.Forget);

    /// <summary>True when Lumen is restarting to use what was found or removed.</summary>
    private async Task<bool> ShowFindLightsAsync(string title, TextBlock note, Control[] fields, bool isConnected, string action,
        Func<CancellationToken, Task<string?>> find, Action forget)
    {
        var problem = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Width = 440, Spacing = 12 };
        panel.Children.Add(note);
        foreach (var field in fields) panel.Children.Add(field);
        panel.Children.Add(problem);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = RootTheme(), Title = title,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"], Content = new ScrollViewer { MaxHeight = 460, Content = panel },
            PrimaryButtonText = action, CloseButtonText = "Back", DefaultButton = ContentDialogButton.Close,
            SecondaryButtonText = isConnected ? "Remove and restart" : ""
        };
        DialogUi.ForTouch(dialog);
        using var cancel = new CancellationTokenSource();
        dialog.Closing += (_, args) => { if (args.Result == ContentDialogResult.None) cancel.Cancel(); };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            args.Cancel = true;
            dialog.IsPrimaryButtonEnabled = false;
            dialog.IsSecondaryButtonEnabled = false;
            try
            {
                problem.Text = "Looking for lights…";
                problem.Text = await find(cancel.Token) ?? "";
                args.Cancel = problem.Text.Length != 0;
            }
            catch (Exception) { problem.Text = "Could not save the connection."; }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                dialog.IsSecondaryButtonEnabled = true;
                deferral.Complete();
            }
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            try { forget(); }
            catch (Exception) { args.Cancel = true; problem.Text = "Could not remove the connection."; }
        };
        var result = await dialog.ShowAsync();
        if (result is not (ContentDialogResult.Primary or ContentDialogResult.Secondary)) return false;
        App.System.RestartLumen();
        return true;
    }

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
