using Lumen.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>A streaming service's logo. Its first letter shows until the logo loads, and stays if it cannot.</summary>
public sealed partial class ServiceBadge : UserControl
{
    private readonly string _service;
    private readonly Border _letter;
    private readonly Border _picture;

    public ServiceBadge(string service, string letter, Uri? logo, double size, double corner)
    {
        _service = service;
        (Width, Height, IsTabStop) = (size, size, false);
        _letter = new Border
        {
            CornerRadius = new CornerRadius(corner),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
            Child = new TextBlock
            {
                Text = letter,
                FontSize = size >= 44 ? 20 : 18,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _picture = new Border { CornerRadius = new CornerRadius(corner) };
        // The chooser's boxes run right to left, which would mirror a logo.
        var area = new Grid { FlowDirection = FlowDirection.LeftToRight };
        area.Children.Add(_letter);
        area.Children.Add(_picture);
        Content = area;
        if (logo is not null) Load(logo);
    }

    private void Load(Uri logo)
    {
        var brush = new ImageBrush { ImageSource = new BitmapImage(logo), Stretch = Stretch.UniformToFill };
        brush.ImageOpened += (_, _) => _letter.Visibility = Visibility.Collapsed;
        brush.ImageFailed += (_, _) =>
        {
            _picture.Background = null;
            if (StreamingServices.SpareLogo(_service) is { } spare && spare != logo) Load(spare);
        };
        _picture.Background = brush;
    }
}
