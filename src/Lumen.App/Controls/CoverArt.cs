using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App.Controls;

/// <summary>An album cover that pulses while it loads, then fades in.</summary>
public sealed partial class CoverArt : UserControl
{
    public static readonly DependencyProperty CoverProperty = DependencyProperty.Register(nameof(Cover), typeof(Uri), typeof(CoverArt),
        new PropertyMetadata(null, static (sender, _) => ((CoverArt)sender).Load()));

    private readonly Skeleton _loading = new() { Round = new CornerRadius(0) };
    private readonly Image _picture = new() { Stretch = Stretch.UniformToFill, OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(350) } };

    public CoverArt()
    {
        var area = new Grid();
        area.Children.Add(_loading);
        area.Children.Add(_picture);
        Content = area;
        (IsTabStop, HorizontalContentAlignment, VerticalContentAlignment) = (false, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        _picture.ImageOpened += (_, _) => Finish(true);
        _picture.ImageFailed += (_, _) => Finish(false);
    }

    public Uri? Cover { get => (Uri?)GetValue(CoverProperty); set => SetValue(CoverProperty, value); }

    /// <summary>The width a downloaded cover is decoded to. Set it before the cover.</summary>
    public int DecodeWidth { get; set; } = 880;

    public bool ShowsLoading { get; set; } = true;

    /// <summary>The picture on screen now, once it has loaded.</summary>
    public ImageSource? Picture => _picture.Opacity > 0 ? _picture.Source : null;

    private void Load()
    {
        var source = MusicUi.Cover(Cover, DecodeWidth);
        var isWaiting = source is BitmapImage;
        _loading.IsActive = isWaiting && ShowsLoading;
        _picture.Opacity = isWaiting ? 0 : 1;
        _picture.Source = source;
    }

    private void Finish(bool worked)
    {
        _loading.IsActive = false;
        _picture.Opacity = worked ? 1 : 0;
    }
}
