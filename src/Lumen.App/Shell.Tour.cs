using Lumen.App.Controls;
using Lumen.App.Screens;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Lumen.App;

/// <summary>The tour: a native Teaching Tip that points at the real screens.</summary>
public sealed partial class Shell
{
    private static readonly TimeSpan PageTime = TimeSpan.FromMilliseconds(450);
    private readonly TextBlock _tipTitle = new() { FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _tipCount = new() { FontSize = 18, Opacity = 0.9 };
    private readonly Button _tipSkip = new() { Content = "Skip", Height = 44, FontSize = 18, Margin = new Thickness(0, 0, -11, 0), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button _tipBack = new() { Content = "Back", Height = 44, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _tipNext = new() { Height = 44, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly LightPanel _example = new();

    private void MakeTip()
    {
        _tipNext.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        _tipSkip.Style = (Style)Application.Current.Resources["SubtleButtonStyle"];
        _tipSkip.Click += (_, _) => Model.EndTour();
        _tipBack.Click += (_, _) => Model.PreviousTourStep();
        _tipNext.Click += (_, _) => Model.NextTourStep();
        Example.Child = _example;

        var top = new Grid { Height = 32, Children = { _tipTitle, _tipSkip } };
        var buttons = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 18, 0, 0), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { _tipBack, _tipNext } };
        Grid.SetColumn(_tipNext, 1);
        Tip.Content = new StackPanel { Width = 446, Children = { top, _tipCount, buttons } };
    }

    private async Task ShowTourAsync()
    {
        Tip.IsOpen = false;
        if (Model.Tour is not { } step)
        {
            TourArea.Visibility = Dim.Visibility = Example.Visibility = Visibility.Collapsed;
            _example.Tile = null;
            return;
        }
        TourArea.Visibility = Visibility.Visible;
        // The page has to finish sliding before anything can be pointed at.
        await Task.Delay(PageTime);
        if (Model.Tour != step) return;

        var (target, place) = Find(step.Target);
        // The cover and buttons reach the edges, so the ring stands clear of them.
        if (step.Target == TourTarget.Music && place is { } tight) place = new Rect(tight.X - 14, tight.Y - 14, tight.Width + 28, tight.Height + 28);
        LightUp(place);
        PointAt(step.Target, place);
        _tipTitle.Text = step.Title;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Tip, step.Title);
        _tipSkip.Visibility = Ui.Show(!step.IsLast);
        _tipCount.Text = step.Detail;
        _tipBack.Visibility = Ui.Show(step.HasBack);
        _tipNext.Content = step.IsLast ? "Done" : "Next";
        Tip.Target = target;
        Tip.PreferredPlacement = step.Target switch
        {
            TourTarget.None => TeachingTipPlacementMode.Center,
            TourTarget.Room => TeachingTipPlacementMode.Right,
            TourTarget.FirstLight => TeachingTipPlacementMode.TopRight,
            TourTarget.SecondLight => TeachingTipPlacementMode.Top,
            TourTarget.Pager or TourTarget.Pencil => TeachingTipPlacementMode.BottomLeft,
            _ => TeachingTipPlacementMode.Bottom,
        };
        Tip.IsOpen = true;
    }

    /// <summary>Shows the finger, and what it does: a tap, a hold with its panel open, or a swipe.</summary>
    private void PointAt(TourTarget target, Rect? place)
    {
        var isSwipe = target == TourTarget.Pager;
        var isHold = target == TourTarget.SecondLight && Model.Home.Tiles.Count > 1;
        Arrow.Visibility = Ui.Show(isSwipe);
        Example.Visibility = Ui.Show(isHold && place is not null);
        Hand.Visibility = Ui.Show(place is not null && (isSwipe || target is TourTarget.FirstLight or TourTarget.SecondLight));
        if (place is not { } at) return;
        if (isSwipe)
        {
            var (x, y) = (Root.ActualWidth * 0.72, Root.ActualHeight * 0.68);
            Put(Hand, x, y);
            Put(Arrow, x - Arrow.Width + 12, y + 2);
            return;
        }
        Put(Hand, at.Right - Hand.Width - 28, at.Y + (at.Height - Hand.Height) / 2);
        if (!isHold) return;
        _example.Tile = Model.Home.Tiles[1];
        var left = at.Right + Gap;
        if (left + PanelWidth > Root.ActualWidth - Edge + 1) left = at.Left - Gap - PanelWidth;
        var (top, height) = PanelPlace(at);
        Example.Height = height;
        Put(Example, left, top);

        static void Put(FrameworkElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
        }
    }

    private (FrameworkElement? Target, Rect? Place) Find(TourTarget target)
    {
        FrameworkElement? first = null, last = null;
        switch (target)
        {
            case TourTarget.FirstLight: first = TileAt(0); break;
            case TourTarget.SecondLight: first = TileAt(1) ?? TileAt(0); break;
            case TourTarget.Room: first = Room; break;
            case TourTarget.Pager: first = Dots; break;
            case TourTarget.Pencil: first = Pencil; break;
            case TourTarget.Weather: first = Descendant<WeatherView>(Pages, _ => true)?.TourPlace; break;
            case TourTarget.Music: first = Descendant<MusicView>(Pages, _ => true)?.TourPlace; break;
            case TourTarget.System: if (Descendant<SystemView>(Pages, _ => true) is { } system) (first, last) = system.TourPlace; break;
        }
        if (first is null) return (null, null);
        var place = PlaceOf(first);
        if (last is not null) place.Union(PlaceOf(last));
        return (last ?? first, place);
    }

    private Rect PlaceOf(FrameworkElement element) => element.TransformToVisual(Root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    /// <summary>Sample mode only, for checking the press and hold panel.</summary>
    internal void Hold(int index)
    {
        if (TileAt(index) is { Tile: { } tile } view) OpenLight(tile, view);
    }

    private TileView? TileAt(int index) => index < Model.Home.Tiles.Count ? Descendant<TileView>(Pages, t => t.Tile == Model.Home.Tiles[index]) : null;

    private static T? Descendant<T>(DependencyObject from, Func<T, bool> isWanted) where T : class
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T found && isWanted(found)) return found;
            if (Descendant(child, isWanted) is { } deeper) return deeper;
        }
        return null;
    }
}
