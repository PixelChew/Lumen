using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Takes the TMDB key for Movies and TV, and holds the credit TMDB asks for. The key is never shown again.</summary>
public sealed partial class MoviesDialog : ContentDialog
{
    private const string Heading = "Movies & TV";

    private readonly MoviesViewModel _movies;
    private readonly PasswordBox _key = new() { Height = 48, Padding = new Thickness(16, 10, 16, 10), FontSize = 18, PlaceholderText = "TMDB API key" };
    private readonly TextBlock _problem = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock _credit;
    private CancellationTokenSource? _saveCts;

    public MoviesDialog(MoviesViewModel movies)
    {
        _movies = movies;
        Title = Heading;
        PrimaryButtonText = "Save";
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Primary;
        IsPrimaryButtonEnabled = false;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_key, "TMDB API key");
        _credit = Quiet("Film data from TMDB. Streaming data from JustWatch. This product uses the TMDB API but is not endorsed or certified by TMDB.");
        Content = new StackPanel
        {
            Width = 440,
            Spacing = 16,
            Children = { Quiet("Requires a free API key from themoviedb.org."), _key, _problem, _credit },
        };
        if (movies.HasKey)
        {
            SecondaryButtonText = "Remove key";
            _key.PlaceholderText = "Key saved (enter new key to replace)";
        }
        _key.PasswordChanged += (_, _) => UpdateSaveButton();
        PrimaryButtonClick += OnSave;
        SecondaryButtonClick += (_, _) => _movies.RemoveKey();
        Closed += (_, _) =>
        {
            _saveCts?.Cancel();
            _saveCts?.Dispose();
            _saveCts = null;
        };
        DialogUi.ForTouch(this);
        _ = new KeyboardFit(this, [_key], Fit);
    }

    private void UpdateSaveButton() => IsPrimaryButtonEnabled = _key.IsEnabled && _key.Password.Trim().Length > 0;

    private static TextBlock Quiet(string text) => new()
    {
        FontSize = 16,
        TextWrapping = TextWrapping.Wrap,
        Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["QuietTextBrush"],
        Text = text,
    };

    /// <summary>With the keyboard up the title and the credit make way.</summary>
    private void Fit(double? room)
    {
        Title = room is null ? Heading : null;
        _credit.Visibility = Ui.Show(room is null);
    }

    private async void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Stays open until TMDB has accepted the key.
        var wait = args.GetDeferral();
        _key.IsEnabled = false;
        IsPrimaryButtonEnabled = false;
        _saveCts?.Cancel();
        _saveCts?.Dispose();
        _saveCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        string? problem;
        try { problem = await _movies.UseKeyAsync(_key.Password, _saveCts.Token); }
        catch (OperationCanceledException) { problem = "Cancelled"; }
        catch (Exception) { problem = "Couldn't reach TMDB"; }
        args.Cancel = problem is not null;
        _problem.Text = problem ?? "";
        _problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        _key.IsEnabled = true;
        UpdateSaveButton();
        wait.Complete();
    }
}
