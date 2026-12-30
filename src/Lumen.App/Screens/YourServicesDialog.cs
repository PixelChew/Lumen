using Lumen.App.Controls;
using Lumen.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

/// <summary>Lets the user choose which streaming services they have, matching the Your services Figma design.</summary>
public sealed partial class YourServicesDialog : ContentDialog
{
    private readonly HashSet<string> _chosen;
    private readonly TextBlock _subtitle;

    public YourServicesDialog(IReadOnlyList<string> current, Func<string, Uri?> logoFor)
    {
        _chosen = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
        Title = "Your services";
        PrimaryButtonText = "Done";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];

        _subtitle = new TextBlock
        {
            FontSize = 16,
            Foreground = (Brush)Application.Current.Resources["QuietTextBrush"],
            TextWrapping = TextWrapping.Wrap,
        };
        UpdateSubtitle();

        var grid = new Grid { ColumnSpacing = 14, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var services = StreamingServices.All;
        var rows = (services.Count + 1) / 2;
        for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var i = 0; i < services.Count; i++)
        {
            var name = services[i];
            var card = BuildServiceCard(name, logoFor(name));
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            grid.Children.Add(card);
        }

        Content = new StackPanel
        {
            Width = 640,
            Spacing = 16,
            Children = { _subtitle, grid },
        };
        Resources["ContentDialogMaxWidth"] = 720.0;
        DialogUi.ForTouch(this);
    }

    public IReadOnlyList<string> Chosen => [.. StreamingServices.All.Where(_chosen.Contains)];

    private Border BuildServiceCard(string name, Uri? logo)
    {
        var badge = new ServiceBadge(name, name[..1].ToUpperInvariant(), logo, 36, 6);

        var label = new TextBlock
        {
            Text = name,
            FontSize = 18,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var inner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            FlowDirection = FlowDirection.LeftToRight,
            Children = { badge, label },
        };

        var check = new CheckBox
        {
            IsChecked = _chosen.Contains(name),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Thickness(14, 12, 14, 12),
            Content = inner,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(check, name);
        check.Checked += (_, _) => { _chosen.Add(name); UpdateSubtitle(); };
        check.Unchecked += (_, _) => { _chosen.Remove(name); UpdateSubtitle(); };

        return new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = check,
        };
    }

    private void UpdateSubtitle() =>
        _subtitle.Text = $"{_chosen.Count} chosen. The country is set in Lumen settings";
}
