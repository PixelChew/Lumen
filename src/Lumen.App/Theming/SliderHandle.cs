using System.Diagnostics.CodeAnalysis;
using Lumen.Core;
using Lumen.Core.Theming;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: gives the native WinUI 3 brightness sliders the theme's colours, sizes and handle.
/// The native handle stays in place under the theme's one and still does all the work. Public because XAML sets <c>IsThemed</c>.
/// </summary>
public static class SliderHandle
{
    private const string DiscTag = "LumenSliderHandle";
    private const DynamicallyAccessedMemberTypes Makers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;

    public static readonly DependencyProperty IsThemedProperty = DependencyProperty.RegisterAttached("IsThemed", typeof(bool),
        typeof(SliderHandle), new PropertyMetadata(false, OnIsThemedChanged));

    // Which look a slider has now. 0 is Lumen's own.
    private static readonly DependencyProperty LookProperty = DependencyProperty.RegisterAttached("Look", typeof(int),
        typeof(SliderHandle), new PropertyMetadata(0));

    // Only sliders on screen are held, from Loaded to Unloaded. The others catch up when they are next shown.
    private static readonly HashSet<Slider> Live = [];
    private static readonly Dictionary<string, object> Values = new(StringComparer.Ordinal);
    private static ResolvedTheme? _theme;
    private static int _look;
    private static int _lastLook;

    public static bool GetIsThemed(DependencyObject element) => (bool)element.GetValue(IsThemedProperty);
    public static void SetIsThemed(DependencyObject element, bool value) => element.SetValue(IsThemedProperty, value);

    /// <summary>Gives every brightness slider this theme's look. Null or Default puts Lumen's own back.</summary>
    public static void Use(LoadedTheme? loaded)
    {
        var theme = loaded?.Theme;
        if (theme is not null && string.Equals(theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase)) theme = null;
        if (ReferenceEquals(theme, _theme)) return;

        _theme = theme;
        _look = theme is null ? 0 : ++_lastLook;
        if (theme is not null) Guard(() => ReadValues(theme));
        foreach (var slider in Live.ToArray()) Update(slider);
    }

    private static void OnIsThemedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider) return;
        slider.Loaded -= OnLoaded;
        slider.Unloaded -= OnUnloaded;
        slider.IsEnabledChanged -= OnIsEnabledChanged;
        if (e.NewValue is not true)
        {
            Live.Remove(slider);
            return;
        }
        slider.Loaded += OnLoaded;
        slider.Unloaded += OnUnloaded;
        slider.IsEnabledChanged += OnIsEnabledChanged;
        if (slider.IsLoaded) OnLoaded(slider, null);
    }

    private static void OnLoaded(object sender, RoutedEventArgs? e)
    {
        if (sender is not Slider slider) return;
        Live.Add(slider);
        Update(slider);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Moving a slider can report Unloaded after the new Loaded.
        if (sender is Slider { IsLoaded: false } slider) Live.Remove(slider);
    }

    private static void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_theme is { } theme && HasHandle(theme.Shapes) && sender is Slider { IsLoaded: true } slider)
            Guard(() => DrawHandle(slider, theme));
    }

    /// <summary>Brings one slider up to the current look. Does nothing when it already has it.</summary>
    private static void Update(Slider slider) => Guard(() =>
    {
        if ((int)slider.GetValue(LookProperty) == _look) return;
        slider.SetValue(LookProperty, _look);

        // Windows refuses changes to a dictionary loaded from a file, and the error closes the app.
        var resources = slider.Resources;
        if (resources.Source is null)
        {
            foreach (var (key, value) in Values)
            {
                if (_theme is null) resources.Remove(key);
                else resources[key] = value;
            }
            Refresh(slider);
        }
        DrawHandle(slider, _theme);
    });

    /// <summary>What goes in each slider's own resources. The keys are the same for every theme, so taking them out restores the slider.</summary>
    private static void ReadValues(ResolvedTheme theme)
    {
        var c = theme.Colours;
        var s = theme.Shapes;
        var accent = Brush(c.Accent);
        Values["SliderTrackValueFill"] = accent;
        Values["SliderTrackValueFillPointerOver"] = accent;
        Values["SliderTrackValueFillPressed"] = accent;
        var handle = Brush(s.SliderHandleFill ?? c.Accent);
        Values["SliderThumbBackground"] = handle;
        Values["SliderThumbBackgroundPointerOver"] = handle;
        Values["SliderThumbBackgroundPressed"] = handle;
        var track = Brush(c.SliderTrack);
        Values["SliderTrackFill"] = track;
        Values["SliderTrackFillPointerOver"] = track;
        Values["SliderTrackFillPressed"] = track;
        Values["SliderTrackFillDisabled"] = Brush(c.SliderTrackDisabled);

        var inner = Math.Round(s.SliderThumbSize * 0.6);
        Values["SliderTrackThemeHeight"] = s.SliderTrackThickness;
        Values["SliderHorizontalThumbWidth"] = s.SliderThumbSize;
        Values["SliderHorizontalThumbHeight"] = s.SliderThumbSize;
        Values["SliderVerticalThumbWidth"] = s.SliderThumbSize;
        Values["SliderVerticalThumbHeight"] = s.SliderThumbSize;
        Values["SliderInnerThumbWidth"] = inner;
        Values["SliderInnerThumbHeight"] = inner;
        Values["SliderThumbCornerRadius"] = new CornerRadius(s.SliderThumbSize / 2);
        Values["SliderTrackCornerRadius"] = new CornerRadius(s.SliderCornerRadius);
    }

    private static SolidColorBrush Brush(ThemeRgba colour) => new(ThemeResourceApplier.ToColor(colour));

    /// <summary>Windows only looks its theme resources up again when the light or dark setting changes.</summary>
    private static void Refresh(Slider slider)
    {
        var own = slider.RequestedTheme;
        slider.RequestedTheme = slider.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        slider.RequestedTheme = own;
    }

    private static void DrawHandle(Slider slider, ResolvedTheme? theme)
    {
        var isDrawn = theme is not null && HasHandle(theme.Shapes);
        if (isDrawn) slider.ApplyTemplate();
        foreach (var thumb in Thumbs(slider))
        {
            if (VisualTreeHelper.GetParent(thumb) is not Grid track) continue;
            for (var i = track.Children.Count - 1; i >= 0; i--)
            {
                if (track.Children[i] is Grid { Tag: DiscTag }) track.Children.RemoveAt(i);
            }
            if (!isDrawn)
            {
                thumb.ClearValue(UIElement.OpacityProperty);
                continue;
            }
            // In the same cell as the native handle, so the slider moves both. Touch goes through to the native one,
            // which is see-through rather than collapsed so it still takes it.
            var disc = BuildDisc(theme!, slider.IsEnabled);
            Grid.SetRow(disc, Grid.GetRow(thumb));
            Grid.SetRowSpan(disc, Grid.GetRowSpan(thumb));
            Grid.SetColumn(disc, Grid.GetColumn(thumb));
            Grid.SetColumnSpan(disc, Grid.GetColumnSpan(thumb));
            track.Children.Add(disc);
            thumb.Opacity = 0;
        }
    }

    private static bool HasHandle(ThemeShapes shapes) =>
        shapes.SliderHandleArtwork is { Count: > 0 } || (shapes.SliderHandleBorder is not null && shapes.SliderHandleBorderThickness > 0);

    private static Grid BuildDisc(ResolvedTheme theme, bool isEnabled)
    {
        var shapes = theme.Shapes;
        var size = shapes.SliderThumbSize;
        var fill = ThemeResourceApplier.ToColor(shapes.SliderHandleFill ?? theme.Colours.Accent);
        if (!isEnabled) fill = Grey(fill);

        var disc = new Grid
        {
            Tag = DiscTag,
            Width = size,
            Height = size,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = isEnabled ? 1 : 0.5,
        };
        var circle = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(fill) };
        disc.Children.Add(circle);

        var edge = 0.0;
        if (shapes.SliderHandleBorder is { } border && shapes.SliderHandleBorderThickness > 0)
        {
            edge = shapes.SliderHandleBorderThickness;
            var line = ThemeResourceApplier.ToColor(border);
            circle.Stroke = new SolidColorBrush(isEnabled ? line : Grey(line));
            circle.StrokeThickness = edge;
        }
        // Inside the border, so the artwork never covers it.
        Color? ink = isEnabled ? null : Luma(fill) > 140 ? Colors.Black : Colors.White;
        if (ThemeArtwork.Build(shapes.SliderHandleArtwork, size - edge * 2, ink) is { } artwork) disc.Children.Add(artwork);
        return disc;
    }

    private static byte Luma(Color colour) => (byte)Math.Round(colour.R * 0.299 + colour.G * 0.587 + colour.B * 0.114);

    private static Color Grey(Color colour)
    {
        var level = Luma(colour);
        return Color.FromArgb(colour.A, level, level, level);
    }

    /// <summary>The upright and sideways handles of the native slider. Both exist, and Windows shows one.</summary>
    [DynamicDependency(Makers, typeof(Thumb))]
    [DynamicDependency(Makers, typeof(Slider))]
    [DynamicDependency(Makers, typeof(Grid))]
    private static List<Thumb> Thumbs(Slider slider)
    {
        var found = new List<Thumb>(2);
        Find(slider);
        return found;

        void Find(DependencyObject from)
        {
            var count = VisualTreeHelper.GetChildrenCount(from);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(from, i);
                if (child is Thumb { Name: "VerticalThumb" or "HorizontalThumb" } thumb) found.Add(thumb);
                else Find(child);
            }
        }
    }

    /// <summary>A handle that cannot be drawn is logged. An error left to escape these events would close Lumen.</summary>
    private static void Guard(Action work)
    {
        try { work(); }
        catch (Exception ex) { Log.Error("Theming", "Could not style a slider", ex); }
    }
}
