using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Presentation;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;
using Windows.Graphics.Imaging;

namespace Lumen.App.Platform;

internal sealed class CoverReader(HttpClient http) : ICoverReader
{
    private const int LargestFile = 5 * 1024 * 1024;
    private const uint Size = 48;

    public async Task<CoverColours?> MainColoursAsync(Uri cover, CancellationToken ct = default)
    {
        if (cover.Scheme is not ("http" or "https")) return null;
        using var reply = await http.GetAsync(cover, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        if (reply.Content.Headers.ContentLength > LargestFile) return null;
        await reply.Content.LoadIntoBufferAsync(LargestFile, ct).ConfigureAwait(false);
        await using var file = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var picture = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream()).AsTask(ct).ConfigureAwait(false);
        var pixels = await picture.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform { ScaledWidth = Size, ScaledHeight = Size }, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);
        return MainColour.Of(pixels.DetachPixelData());
    }
}
