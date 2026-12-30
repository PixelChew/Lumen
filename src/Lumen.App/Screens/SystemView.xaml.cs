using Lumen.Core;
using Lumen.Presentation;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

public sealed partial class SystemView : UserControl
{
    private static readonly TimeSpan ReadTime = TimeSpan.FromMilliseconds(800);
    private bool _isAsking;

    public SystemView()
    {
        InitializeComponent();
        Battery.ActualThemeChanged += (_, _) => Bindings.Update();
    }

    public AppViewModel App { get; } = Shell.Current!.Model;

    /// <summary>The tour points at the settings, Wi-Fi and battery together.</summary>
    public (FrameworkElement First, FrameworkElement Last) TourPlace => (Settings, Battery);

    public Brush BatteryInk(BatteryLevel level) => Ui.BatteryInk(level, Battery.ActualTheme);

    private async void OnRestartLumen(object sender, RoutedEventArgs e) =>
        await AskAsync("Restart Lumen?", "Your lights won't change.", "Restart", false, App.System.RestartLumen);
    private async void OnExit(object sender, RoutedEventArgs e) =>
        await AskAsync("Exit Lumen?", "Your lights won't change.", "Exit", false, App.System.Exit);
    private async void OnRestart(object sender, RoutedEventArgs e) =>
        await AskAsync("Restart device?", "Unsaved work will be lost.", "Restart", true, App.System.Restart);
    private async void OnShutDown(object sender, RoutedEventArgs e) =>
        await AskAsync("Shut down device?", "Unsaved work will be lost.", "Shut down", true, App.System.ShutDown);

    private async void OnActivity(object sender, RoutedEventArgs e)
    {
        if (_isAsking) return;
        _isAsking = true;
        var dialog = new LogDialog(Lumen.App.App.ActivityLog) { XamlRoot = XamlRoot, RequestedTheme = Shell.Current?.ActualTheme ?? ElementTheme.Dark };
        DialogUi.ForTouch(dialog);
        try { await dialog.ShowAsync(); }
        finally { _isAsking = false; }
    }

    private async Task AskAsync(string question, string detail, string action, bool isRed, Action act)
    {
        if (_isAsking) return;
        _isAsking = true;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = Shell.Current?.ActualTheme ?? ElementTheme.Dark, Title = question, Content = detail, PrimaryButtonText = action, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        };
        if (isRed)
        {
            dialog.PrimaryButtonStyle = new Style(typeof(Button))
            {
                BasedOn = (Style)Application.Current.Resources["DefaultButtonStyle"],
                Setters =
                {
                    new Setter(BackgroundProperty, new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC0, 0x27, 0x20))),
                    new Setter(ForegroundProperty, new SolidColorBrush(Microsoft.UI.Colors.White)),
                },
            };
        }
        DialogUi.ForTouch(dialog);
        // A double tap on the row must not also press the button that appears under the finger.
        dialog.Opened += async (_, _) =>
        {
            await Task.Delay(ReadTime);
            dialog.IsPrimaryButtonEnabled = true;
        };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            Log.Info("App", $"{action} chosen");
            act();
        }
        finally { _isAsking = false; }
    }
}
