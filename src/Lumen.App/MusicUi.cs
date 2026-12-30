using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Presentation.Sample;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lumen.App;

/// <summary>Music helpers called straight from compiled bindings.</summary>
public static class MusicUi
{
    public static string PlayGlyph(bool isPlaying) => isPlaying ? "\uF8AE" : "\uF5B0";
    public static string PlayName(bool isPlaying) => isPlaying ? "Pause" : "Play";

    public static ImageSource? Cover(Uri? cover, int width)
    {
        if (cover is null) return null;
        if (cover.Scheme is "http" or "https") return new BitmapImage(cover) { DecodePixelWidth = width };
        if (cover.Scheme != SampleCovers.Scheme) return null;
        var size = Math.Min(440, width);
        var picture = new WriteableBitmap(size, size);
        SampleCovers.Draw(cover, size).CopyTo(0, picture.PixelBuffer, 0, size * size * 4);
        return picture;
    }
}
