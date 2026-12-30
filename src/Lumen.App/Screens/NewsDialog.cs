using Lumen.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>What changed in this version, fetched from GitHub as it opens.</summary>
public sealed partial class NewsDialog : ContentDialog
{
    private readonly StackPanel _lines = new() { Spacing = 8 };

    public NewsDialog()
    {
        Title = "What's new";
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Close;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        _lines.Children.Add(new ProgressRing { IsActive = true, Margin = new Thickness(0, 24, 0, 24) });
        Content = new ScrollViewer { Width = 440, MaxHeight = 440, Content = _lines };
    }

    /// <summary>True once the notes are on screen.</summary>
    public bool WasRead { get; private set; }

    public async Task LoadAsync(IUpdates updates, CancellationToken ct)
    {
        IReadOnlyList<NewsLine> news;
        try { news = await updates.NewsAsync(ct); }
        catch (Exception e)
        {
            Log.Warning("Updates", "Could not get what's new", e);
            Say("Couldn't load release notes.");
            return;
        }
        if (news.Count == 0)
        {
            Say("No release notes for this version");
            WasRead = true;
            return;
        }
        _lines.Children.Clear();
        foreach (var line in news)
        {
            _lines.Children.Add(line.IsHeading
                ? new TextBlock { Text = line.Text, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) }
                : new TextBlock { Text = "•  " + line.Text, FontSize = 16, Opacity = 0.85, TextWrapping = TextWrapping.Wrap });
        }
        WasRead = true;
    }

    private void Say(string text)
    {
        _lines.Children.Clear();
        _lines.Children.Add(new TextBlock { Text = text, FontSize = 16, TextWrapping = TextWrapping.Wrap });
    }
}
