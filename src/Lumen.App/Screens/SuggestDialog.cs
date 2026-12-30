using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Lumen.App.Screens;

/// <summary>Shows a code that opens a new suggestion on a phone.</summary>
public sealed partial class SuggestDialog : ContentDialog
{
    /// <summary>The side of one square of the code, and the clear squares around it.</summary>
    private const int Module = 8;
    private const int Quiet = 4;

    /// <summary>A QR code for https://github.com/PixelChew/Lumen/issues/new. It has to be made again if that changes.</summary>
    private static readonly string[] Code =
    [
        "#######.##.#.##.#......#..#######",
        "#.....#..###.##.#.##.##...#.....#",
        "#.###.#..#....#..##..#.##.#.###.#",
        "#.###.#.#..##...##.#.####.#.###.#",
        "#.###.#.###.#...##.#...#..#.###.#",
        "#.....#.#.####.#..#.##....#.....#",
        "#######.#.#.#.#.#.#.#.#.#.#######",
        "........#.#......#.######........",
        "#...#.###......#.#..##...#####..#",
        ".#..#..#####...#.##..#.#.#...###.",
        "#####.##.#.#.###..#....#.#...#.#.",
        ".#####.#######........##.#.....#.",
        "....#.#.##.#.#..#..#..###.####..#",
        "..##...##.#.#.#...####.#.#.#.#...",
        "##.#..###.##.#.#.##.#..#.##..###.",
        "..#.#..#..#.##.####..##.######...",
        "##..####...####.##.#.####.#.#..#.",
        ".#.#...#.##.#####.##...#.#...###.",
        "...#..#..#...###.#..####.#.#.#.#.",
        "##.....##..##..#.#####.###.#...#.",
        "..#.#.#.#.###.#...#.#...#.####...",
        "#.##...#....#...##.#..##...#.#.#.",
        "..#..##.##...##.####..####....##.",
        "..#.##.####......#.###..#####..#.",
        "####..###..#.#.#....#########....",
        "........###....####.##.##...#.##.",
        "#######.#..#..###.#.#...#.#.##.#.",
        "#.....#...#.#..##...#.#.#...#..#.",
        "#.###.#.######.##.....#.######..#",
        "#.###.#...#.#.....####.##.###..#.",
        "#.###.#..##.#..#....#..##.###....",
        "#.....#..##.#######..#.##........",
        "#######.##....#..#.####.#....#..#",
    ];

    public SuggestDialog()
    {
        Title = "Suggest a feature";
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Close;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        var text = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Text = "Scan with your phone. You need a GitHub account, and suggestions are public." };
        Content = new StackPanel { Width = 440, Spacing = 16, Children = { text, Picture() } };
        DialogUi.ForTouch(this);
    }

    /// <summary>Always black on white, so that it scans in every theme.</summary>
    private static Border Picture()
    {
        var dark = new GeometryGroup();
        for (var y = 0; y < Code.Length; y++)
        {
            // Squares side by side are drawn as one, so no seam shows between them.
            for (int x = 0, start; x < Code[y].Length; x++)
            {
                if (Code[y][x] != '#') continue;
                for (start = x; x + 1 < Code[y].Length && Code[y][x + 1] == '#'; x++) { }
                dark.Children.Add(new RectangleGeometry { Rect = new Rect(start * Module, y * Module, (x - start + 1) * Module, Module) });
            }
        }
        var side = Code.Length * Module;
        var picture = new Border
        {
            Background = new SolidColorBrush(Colors.White),
            Padding = new Thickness(Quiet * Module),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Microsoft.UI.Xaml.Shapes.Path { Data = dark, Fill = new SolidColorBrush(Colors.Black), Width = side, Height = side },
        };
        AutomationProperties.SetName(picture, "QR code for a new suggestion");
        return picture;
    }
}
