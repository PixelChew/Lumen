using Lumen.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Takes an idea for a new feature and adds it to the Lumen repo.</summary>
public sealed partial class SuggestDialog : ContentDialog
{
    private const string Heading = "Suggest a feature";
    private const double BodyHeight = 160;
    private const double ShortBodyHeight = 64;
    /// <summary>Everything but the body while the keyboard is up: heading box, gaps and buttons.</summary>
    private const double Around = 300;

    private readonly IUpdates _updates;
    private readonly TextBox _heading = new() { Header = "Title", FontSize = 18, MinHeight = 48, MaxLength = 80 };
    private readonly TextBox _body = new()
    {
        Header = "Description", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = BodyHeight, FontSize = 18, MaxLength = 2000,
    };
    private readonly TextBlock _public = new() { FontSize = 16, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, Text = "Anyone can read suggestions on GitHub" };
    private readonly TextBlock _problem = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    public SuggestDialog(IUpdates updates)
    {
        _updates = updates;
        Title = Heading;
        PrimaryButtonText = "Send";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        IsPrimaryButtonEnabled = false;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        Content = new StackPanel { Width = 440, Spacing = 16, Children = { _heading, _body, _public, _problem } };
        _heading.TextChanged += (_, _) => IsPrimaryButtonEnabled = _heading.Text.Trim().Length > 0;
        PrimaryButtonClick += OnSend;
        DialogUi.ForTouch(this);
        _ = new KeyboardFit(this, [_heading, _body], Fit);
    }

    /// <summary>With less room the title goes and the body gets shorter.</summary>
    private void Fit(double? room)
    {
        Title = room is null ? Heading : null;
        _body.Height = room is { } height ? Math.Clamp(height - Around, ShortBodyHeight, BodyHeight) : BodyHeight;
    }

    private async void OnSend(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Stays open to say how it went.
        args.Cancel = true;
        IsPrimaryButtonEnabled = false;
        _heading.IsEnabled = _body.IsEnabled = false;
        _problem.Visibility = Visibility.Collapsed;
        string? problem;
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            problem = await _updates.SuggestAsync(_heading.Text, _body.Text, stop.Token);
        }
        catch (Exception) { problem = "Couldn't reach GitHub"; }
        if (problem is null)
        {
            Content = new TextBlock { Width = 440, FontSize = 18, Text = "Suggestion sent" };
            PrimaryButtonText = "";
            CloseButtonText = "Close";
            DefaultButton = ContentDialogButton.Close;
            return;
        }
        _problem.Text = problem;
        _problem.Visibility = Visibility.Visible;
        _heading.IsEnabled = _body.IsEnabled = true;
        IsPrimaryButtonEnabled = true;
    }
}
