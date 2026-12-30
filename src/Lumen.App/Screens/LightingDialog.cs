using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

/// <summary>Windows-only feature: native WinUI dialog for managing lighting brands without changing room controls.
/// The screen uses the same themed card, text and button resources as other settings dialogs.</summary>
public sealed partial class LightingDialog : ContentDialog
{
    private readonly AppViewModel _app;
    private readonly Dictionary<string, TextBlock> _statuses = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    public LightingDialog(AppViewModel app)
    {
        _app = app;
        Title = "Lighting";
        AutomationProperties.SetName(this, "Lighting settings");
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Close;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];

        var panel = new StackPanel { Width = 440, Spacing = 12 };
        panel.Children.Add(BuildRow("Lights & groups", app.LightsText, null, "Edit", "lights"));
        panel.Children.Add(new TextBlock { Text = "Lighting providers", FontSize = 18, Margin = new Thickness(0, 8, 0, 0) });
        foreach (var provider in app.LightingProviders)
            panel.Children.Add(BuildRow(provider.Name, provider.Connection, $"{provider.StatusText} · {provider.Detail}", provider.ManageText, provider.Id));
        Content = new ScrollViewer
        {
            MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel,
        };
        Loaded += (_, _) => { RefreshStatuses(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => RefreshStatuses();
        DialogUi.ForTouch(this);
    }

    public string? Selection { get; private set; }

    private Border BuildRow(string title, string detail, string? status, string action, string id)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        text.Children.Add(new TextBlock { Text = title, FontSize = 20, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(QuietText(detail));
        if (status is not null)
        {
            var state = QuietText(status);
            text.Children.Add(state);
            _statuses.Add(id, state);
        }

        var button = new Button
        {
            Content = action, MinHeight = 48, MinWidth = 92, Padding = new Thickness(14, 0, 14, 0),
            FontSize = 16, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, $"{action} {title}");
        button.Click += (_, _) => { Selection = id; Hide(); };
        var grid = new Grid { Padding = new Thickness(16, 12, 16, 12), ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        grid.Children.Add(button);
        Grid.SetColumn(button, 1);
        return new Border
        {
            MinHeight = 72, Background = Shell.DialogCard("RowBrush"),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)Application.Current.Resources["RowCornerRadius"], Child = grid,
        };
    }

    private static TextBlock QuietText(string value) => new()
    {
        Text = value, FontSize = 15, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Application.Current.Resources["QuietTextBrush"],
    };

    private void RefreshStatuses()
    {
        foreach (var provider in _app.LightingProviders)
            if (_statuses.TryGetValue(provider.Id, out var text))
            {
                var status = $"{provider.StatusText} · {provider.Detail}";
                if (text.Text != status) text.Text = status;
            }
    }
}
