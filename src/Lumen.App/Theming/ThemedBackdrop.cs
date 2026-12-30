using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Lumen.Core.Theming;
using Lumen.Presentation.Look;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;
using Point = Windows.Foundation.Point;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: WinUI 3 and Composition renderer for solid, gradient, mesh, image and low-power animated theme backgrounds.
/// </summary>
public sealed partial class ThemedBackdrop : Grid
{
    private const int MeshWidth = 1280;
    private const int MeshHeight = 805;
    private const int ImageDecodeWidth = 1920;

    private sealed record AnimatedLayer(UIElement Element, string PropertyName);

    private readonly List<AnimatedLayer> _compositionLayers = [];
    private CancellationTokenSource? _drawCts;
    private Image? _meshCurrent;
    private Image? _meshNext;
    private LoadedTheme? _loaded;
    private BackgroundKind? _activeKind;
    private Mood _lastMood = new(DayTime.Night, Lumen.Core.Sky.Clear);
    private string? _lastImageKey;
    private (string Path, DateTime Written)? _bitmapKey;
    private BitmapImage? _bitmap;
    private Grid? _leaving;
    private int[]? _lastMeshPools;
    private double _speed = 1.0;
    private bool _paused;
    private int _turn;

    public ThemedBackdrop()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Unloaded += (_, _) => Stop();
    }

    /// <summary>
    /// Applies a theme background. Returns true when this control renders the background (and Shell's default wallpaper should stand down).
    /// With <paramref name="fade"/> the old background fades away over the new one.
    /// </summary>
    public bool Apply(LoadedTheme loaded, Mood mood, bool fade = false)
    {
        _loaded = loaded;
        _lastMood = mood;
        var bg = loaded.Theme.Background;
        _speed = loaded.Theme.Layout.Motion.Speed;

        if (bg.Kind == BackgroundKind.WeatherMesh)
        {
            var customPools = FindWeatherPools(bg, mood);
            if (customPools is null)
            {
                Clear();
                Visibility = Visibility.Collapsed;
                return false;
            }

            if (_activeKind != BackgroundKind.WeatherMesh)
            {
                ResetLayers();
                Background = null;
            }

            _activeKind = BackgroundKind.WeatherMesh;
            Visibility = Visibility.Visible;
            if (_lastMeshPools is null || !_lastMeshPools.SequenceEqual(customPools))
            {
                _lastMeshPools = customPools;
                _ = DrawMeshAsync(customPools, ++_turn, animate: _speed > 0 && !_paused);
            }
            return true;
        }

        // Switching away from WeatherMesh or between custom backgrounds resets state cleanly.
        var turn = ++_turn;
        var leaving = fade && Visibility == Visibility.Visible && _speed > 0 && !_paused ? TakeLayers() : null;
        ResetLayers();
        if (bg.Kind != BackgroundKind.Image) (_bitmap, _bitmapKey) = (null, null);
        _activeKind = bg.Kind;
        Background = new SolidColorBrush(ThemeResourceApplier.ToColor(bg.Colour));
        Visibility = Visibility.Visible;

        switch (bg.Kind)
        {
            case BackgroundKind.Solid:
                break;

            case BackgroundKind.LinearGradient:
                BuildLinearGradient(bg);
                break;

            case BackgroundKind.RadialGradient:
                BuildRadialGradient(bg);
                break;

            case BackgroundKind.Mesh:
                var meshPools = bg.MeshPools.Count > 0
                    ? bg.MeshPools.Select(ToRgbInt).ToArray()
                    : Backdrop.Pools(mood);
                _lastMeshPools = meshPools;
                _ = DrawMeshAsync(meshPools, turn, animate: false);
                break;

            case BackgroundKind.Image:
                BuildImage(loaded, bg, mood);
                break;

            case BackgroundKind.AnimatedOrbs:
                BuildAnimatedOrbs(loaded.Theme, bg);
                break;

            case BackgroundKind.AnimatedGradient:
                BuildAnimatedGradient(bg);
                break;

            case BackgroundKind.AnimatedAurora:
                BuildAnimatedAurora(bg);
                break;

            case BackgroundKind.AnimatedParticles:
                BuildAnimatedParticles(bg);
                break;
        }

        if (bg.ScrimColour is { } scrim && scrim.A > 0)
        {
            Children.Add(new Rectangle
            {
                Fill = bg.Kind == BackgroundKind.Image
                    ? CreateImageVignetteScrim(scrim)
                    : new SolidColorBrush(ThemeResourceApplier.ToColor(scrim)),
                IsHitTestVisible = false,
            });
        }

        if (leaving is not null) FadeAway(leaving);
        return true;
    }

    /// <summary>Lifts what is showing now into one layer, so it can fade as a whole.</summary>
    private Grid TakeLayers()
    {
        if (_leaving is not null) Children.Remove(_leaving);
        _leaving = null;
        StopCompositionLayers();
        var layers = new List<UIElement>(Children.Count);
        for (var i = 0; i < Children.Count; i++) layers.Add(Children[i]);
        Children.Clear();

        var holder = new Grid { Background = Background, IsHitTestVisible = false };
        foreach (var layer in layers) holder.Children.Add(layer);
        return holder;
    }

    private void FadeAway(Grid holder)
    {
        _leaving = holder;
        Children.Add(holder);
        var visual = ElementCompositionPreview.GetElementVisual(holder);
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 1);
        fade.InsertKeyFrame(1, 0);
        fade.Duration = TimeSpan.FromSeconds(2);
        var batch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_leaving, holder)) return;
            _leaving = null;
            Children.Remove(holder);
        };
        batch.End();
    }

    /// <summary>Updates weather-dependent palettes or time-of-day images. Returns true if this control owns the backdrop.</summary>
    public bool UpdateMood(Mood mood)
    {
        if (_loaded is not { } loaded)
            return false;

        _lastMood = mood;
        var bg = loaded.Theme.Background;
        if (bg.Kind == BackgroundKind.WeatherMesh)
            return Apply(loaded, mood);

        if (bg.Kind == BackgroundKind.Image && bg.TimeImages.Count > 0)
        {
            var nextKey = ResolveImagePath(loaded, bg, mood);
            if (!string.Equals(nextKey, _lastImageKey, StringComparison.OrdinalIgnoreCase))
                Apply(loaded, mood, fade: true);
            return true;
        }

        if (bg.Kind == BackgroundKind.Mesh && bg.MeshPools.Count == 0 && bg.FollowsWeather)
        {
            var pools = Backdrop.Pools(mood);
            if (_lastMeshPools is null || !_lastMeshPools.SequenceEqual(pools))
            {
                _lastMeshPools = pools;
                _ = DrawMeshAsync(pools, ++_turn, animate: _speed > 0 && !_paused);
            }
        }

        return true;
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
            return;

        if (paused)
            Pause();
        else
            Resume();
    }

    public void Pause()
    {
        _paused = true;
        StopCompositionLayers();
    }

    public void Resume()
    {
        _paused = false;
        if (Visibility != Visibility.Visible || _speed <= 0 || _loaded is null)
            return;

        // A theme picked in Settings is built while paused, so it may have no animations yet.
        if (_activeKind is BackgroundKind.AnimatedOrbs or BackgroundKind.AnimatedGradient or BackgroundKind.AnimatedAurora or BackgroundKind.AnimatedParticles)
            Apply(_loaded, _lastMood);
    }

    public void Stop()
    {
        ++_turn;
        CancelPendingDraw();
        StopTimersAndAnimations();
    }

    private void Clear()
    {
        ++_turn;
        ResetLayers();
        (_bitmap, _bitmapKey) = (null, null);
        _activeKind = null;
        Background = null;
    }

    private void ResetLayers()
    {
        CancelPendingDraw();
        StopTimersAndAnimations();
        _compositionLayers.Clear();
        _lastMeshPools = null;
        _lastImageKey = null;
        _meshCurrent = null;
        _meshNext = null;
        _leaving = null;
        Children.Clear();
    }

    private void CancelPendingDraw()
    {
        if (_drawCts is not { } cts)
            return;
        _drawCts = null;
        cts.Cancel();
        cts.Dispose();
    }

    private void StopTimersAndAnimations() => StopCompositionLayers();

    private void StopCompositionLayers()
    {
        foreach (var layer in _compositionLayers)
        {
            var visual = ElementCompositionPreview.GetElementVisual(layer.Element);
            visual.StopAnimation(layer.PropertyName);
        }
    }

    private void BuildLinearGradient(BackgroundDefinition bg)
    {
        var brush = CreateLinearBrush(bg.Angle, bg.Stops, bg.Colour);
        Children.Add(new Rectangle { Fill = brush });
    }

    private void BuildRadialGradient(BackgroundDefinition bg)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(bg.CenterX, bg.CenterY),
            GradientOrigin = new Point(bg.CenterX, bg.CenterY),
            RadiusX = 0.78,
            RadiusY = 0.78,
        };
        AddStops(brush.GradientStops, bg.Stops, bg.Colour);
        Children.Add(new Rectangle { Fill = brush });
    }

    private void BuildImage(LoadedTheme loaded, BackgroundDefinition bg, Mood mood)
    {
        var fullPath = ResolveImagePath(loaded, bg, mood);
        _lastImageKey = fullPath;
        if (fullPath is null || !File.Exists(fullPath))
            return;

        try
        {
            // The same photo at another time of day is not read again.
            var key = (fullPath, File.GetLastWriteTimeUtc(fullPath));
            var bitmap = _bitmap;
            if (bitmap is null || _bitmapKey != key)
            {
                // Load into memory so Windows never keeps a file lock on theme images.
                var bytes = File.ReadAllBytes(fullPath);
                using var stream = new MemoryStream(bytes);
                bitmap = new BitmapImage
                {
                    DecodePixelWidth = ImageDecodeWidth,
                    DecodePixelType = DecodePixelType.Physical,
                    CreateOptions = BitmapCreateOptions.IgnoreImageCache,
                };
                bitmap.SetSource(stream.AsRandomAccessStream());
                (_bitmap, _bitmapKey) = (bitmap, key);
            }
            var image = new Image
            {
                Source = bitmap,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Stretch = bg.ImageStretch switch
                {
                    ImageStretchMode.Fill => Stretch.Fill,
                    ImageStretchMode.Uniform => Stretch.Uniform,
                    _ => Stretch.UniformToFill,
                },
            };
            Children.Add(image);
        }
        catch (Exception)
        {
            // Keep solid fallback Colour if image cannot be read or decoded.
        }
    }

    private void BuildAnimatedOrbs(ResolvedTheme theme, BackgroundDefinition bg)
    {
        var orbs = bg.Orbs.Count > 0 ? bg.Orbs :
        [
            new OrbSpec(theme.Colours.Accent, 960, 0.2, 0.25, 180, 120, 32, 0.35),
            new OrbSpec(bg.Colour, 1080, 0.75, 0.72, -160, -110, 42, 0.65),
        ];

        var canvas = new Canvas { IsHitTestVisible = false };
        Children.Add(canvas);

        foreach (var spec in orbs.Take(ThemeResolver.MaxOrbs))
        {
            var brush = new RadialGradientBrush();
            var c = spec.Colour;
            var alpha = (byte)Math.Clamp(Math.Round(spec.Opacity * 255.0), 0, 255);
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, c.R, c.G, c.B), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, c.R, c.G, c.B), Offset = 1 });

            var ellipse = new Ellipse
            {
                Width = spec.Size,
                Height = spec.Size,
                Fill = brush,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(ellipse, spec.X * MeshWidth - spec.Size / 2.0);
            Canvas.SetTop(ellipse, spec.Y * MeshHeight - spec.Size / 2.0);
            canvas.Children.Add(ellipse);

            if (_speed <= 0 || _paused)
                continue;

            var visual = ElementCompositionPreview.GetElementVisual(ellipse);
            ElementCompositionPreview.SetIsTranslationEnabled(ellipse, true);
            var compositor = visual.Compositor;
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0), new Vector2(0.55f, 1));
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0.0f, Vector3.Zero);
            move.InsertKeyFrame(0.5f, new Vector3((float)spec.MoveX, (float)spec.MoveY, 0), ease);
            move.InsertKeyFrame(1.0f, Vector3.Zero, ease);
            move.Duration = TimeSpan.FromSeconds(Math.Max(4.0, spec.Seconds / Math.Max(0.1, _speed)));
            move.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Translation", move);
            _compositionLayers.Add(new AnimatedLayer(ellipse, "Translation"));
        }
    }

    private void BuildAnimatedGradient(BackgroundDefinition bg)
    {
        var frames = bg.Keyframes;
        if (frames.Count == 0)
            return;

        // First frame stays fully opaque underneath so crossfades never dip to black.
        var baseLayer = CreateGradientFrame(frames[0], bg.Angle);
        Children.Add(baseLayer);

        if (frames.Count < 2 || _speed <= 0 || _paused)
            return;

        var cycle = Math.Max(4.0, bg.CycleSeconds / Math.Max(0.1, _speed));
        var count = frames.Count;
        var step = 1.0f / count;

        for (var i = 1; i < count; i++)
        {
            var layer = CreateGradientFrame(frames[i], bg.Angle);
            var visual = ElementCompositionPreview.GetElementVisual(layer);
            visual.Opacity = 0f;
            Children.Add(layer);

            var anim = visual.Compositor.CreateScalarKeyFrameAnimation();
            var start = i * step;
            var peak = Math.Min(1.0f, start + step * 0.5f);
            var end = Math.Min(1.0f, start + step);

            anim.InsertKeyFrame(0.0f, 0.0f);
            if (start > 0.01f) anim.InsertKeyFrame(start, 0.0f);
            anim.InsertKeyFrame(peak, 1.0f, visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.2f, 1)));
            if (end < 0.99f) anim.InsertKeyFrame(end, 0.0f);
            anim.InsertKeyFrame(1.0f, 0.0f);
            anim.Duration = TimeSpan.FromSeconds(cycle);
            anim.IterationBehavior = AnimationIterationBehavior.Forever;

            visual.StartAnimation("Opacity", anim);
            _compositionLayers.Add(new AnimatedLayer(layer, "Opacity"));
        }
    }

    private void BuildAnimatedAurora(BackgroundDefinition bg)
    {
        var palette = bg.Keyframes.Count > 0
            ? bg.Keyframes[0]
            : [bg.Colour, new ThemeRgba(0xFF, 0x1C, 0x8F, 0x82), new ThemeRgba(0xFF, 0x4E, 0x3A, 0x99)];

        var bandCount = Math.Clamp(palette.Count, 2, 4);
        var canvas = new Canvas { IsHitTestVisible = false };
        Children.Add(canvas);

        var cycle = Math.Max(4.0, bg.CycleSeconds / Math.Max(0.1, _speed));

        for (var i = 0; i < bandCount; i++)
        {
            var colour = palette[i % palette.Count];
            var second = bg.Keyframes.Count > 1
                ? bg.Keyframes[1][i % bg.Keyframes[1].Count]
                : colour;

            var brush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.55,
                RadiusY = 0.45,
            };
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x88, colour.R, colour.G, colour.B), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x40, second.R, second.G, second.B), Offset = 0.45 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0x00, second.R, second.G, second.B), Offset = 1 });

            var width = 920 + i * 160;
            var height = 420 + (i % 2) * 140;
            var band = new Ellipse
            {
                Width = width,
                Height = height,
                Fill = brush,
                Opacity = 0.72,
                IsHitTestVisible = false,
            };
            var left = i switch { 0 => -120.0, 1 => 340.0, 2 => 80.0, _ => 460.0 };
            var top = i switch { 0 => -110.0, 1 => 60.0, 2 => 300.0, _ => 240.0 };
            Canvas.SetLeft(band, left);
            Canvas.SetTop(band, top);
            canvas.Children.Add(band);

            if (_speed <= 0 || _paused)
                continue;

            var visual = ElementCompositionPreview.GetElementVisual(band);
            ElementCompositionPreview.SetIsTranslationEnabled(band, true);
            var compositor = visual.Compositor;
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0), new Vector2(0.55f, 1));

            var moveX = (i % 2 == 0 ? 1f : -1f) * (140f + i * 35f);
            var moveY = (i % 2 == 0 ? 1f : -1f) * (50f + i * 20f);
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0.0f, Vector3.Zero);
            move.InsertKeyFrame(0.5f, new Vector3(moveX, moveY, 0), ease);
            move.InsertKeyFrame(1.0f, Vector3.Zero, ease);
            move.Duration = TimeSpan.FromSeconds(cycle * (0.85 + i * 0.18));
            move.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Translation", move);
            _compositionLayers.Add(new AnimatedLayer(band, "Translation"));

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0.0f, 0.45f);
            fade.InsertKeyFrame(0.5f, 0.88f, ease);
            fade.InsertKeyFrame(1.0f, 0.45f, ease);
            fade.Duration = TimeSpan.FromSeconds(cycle * (0.95 + i * 0.15));
            fade.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", fade);
            _compositionLayers.Add(new AnimatedLayer(band, "Opacity"));
        }
    }

    private void BuildAnimatedParticles(BackgroundDefinition bg)
    {
        var count = Math.Clamp(bg.ParticleCount, 4, 24);
        var canvas = new Canvas { IsHitTestVisible = false };
        Children.Add(canvas);

        var colour = ThemeResourceApplier.ToColor(bg.ParticleColour);
        var sharedBrush = new SolidColorBrush(colour);
        for (var i = 0; i < count; i++)
        {
            // Deterministic layout so switching themes never flickers randomly.
            var seedX = ((i * 197 + 43) % 1000) / 1000.0;
            var seedY = ((i * 389 + 91) % 1000) / 1000.0;
            var size = 6.0 + (i % 5) * 3.5;

            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = sharedBrush,
                Opacity = 0.35 + (i % 4) * 0.15,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(dot, seedX * MeshWidth);
            Canvas.SetTop(dot, seedY * MeshHeight);
            canvas.Children.Add(dot);

            if (_speed <= 0 || _paused)
                continue;

            var driftX = (float)(((i % 2 == 0) ? 1 : -1) * (18.0 + (i % 5) * 8.0));
            var driftY = (float)(-12.0 - (i % 4) * 10.0);
            var seconds = Math.Max(4.0, (18.0 + (i % 6) * 6.0) / Math.Max(0.1, _speed));

            var visual = ElementCompositionPreview.GetElementVisual(dot);
            ElementCompositionPreview.SetIsTranslationEnabled(dot, true);
            var compositor = visual.Compositor;
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0), new Vector2(0.55f, 1));
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0.0f, new Vector3(-driftX * 0.5f, driftY * 0.5f, 0));
            move.InsertKeyFrame(0.5f, new Vector3(driftX * 0.5f, -driftY * 0.5f, 0), ease);
            move.InsertKeyFrame(1.0f, new Vector3(-driftX * 0.5f, driftY * 0.5f, 0), ease);
            move.Duration = TimeSpan.FromSeconds(seconds);
            move.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Translation", move);
            _compositionLayers.Add(new AnimatedLayer(dot, "Translation"));
        }
    }

    private async Task DrawMeshAsync(int[] pools, int turn, bool animate)
    {
        if (turn != _turn) return;
        CancelPendingDraw();
        var cts = _drawCts = new CancellationTokenSource();
        var token = cts.Token;

        byte[] pixels;
        try
        {
            pixels = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return Backdrop.Draw(MeshWidth, MeshHeight, pools);
            }, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (turn != _turn || token.IsCancellationRequested) return;

        var picture = new WriteableBitmap(MeshWidth, MeshHeight);
        pixels.CopyTo(0, picture.PixelBuffer, 0, pixels.Length);
        picture.Invalidate();

        if (_meshCurrent is null || _meshNext is null)
        {
            _meshCurrent = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            _meshNext = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            Children.Insert(0, _meshCurrent);
            Children.Insert(1, _meshNext);
        }

        if (!animate)
        {
            _meshCurrent.Source = picture;
            _meshNext.Source = null;
            ElementCompositionPreview.GetElementVisual(_meshNext).Opacity = 0;
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(_meshNext);
        visual.Opacity = 0;
        _meshNext.Source = picture;

        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1);
        fade.Duration = TimeSpan.FromSeconds(2);
        var batch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", fade);
        batch.Completed += (_, _) =>
        {
            if (turn == _turn && _meshCurrent is not null)
                _meshCurrent.Source = picture;
        };
        batch.End();
    }

    private static Rectangle CreateGradientFrame(IReadOnlyList<ThemeRgba> colours, double angle)
    {
        var stops = new List<GradientStopSpec>(colours.Count);
        for (var i = 0; i < colours.Count; i++)
        {
            var offset = colours.Count == 1 ? 0.0 : (double)i / (colours.Count - 1);
            stops.Add(new GradientStopSpec(colours[i], offset));
        }
        return new Rectangle
        {
            Fill = CreateLinearBrush(angle, stops, colours[0]),
            IsHitTestVisible = false,
        };
    }

    private static LinearGradientBrush CreateLinearBrush(double angle, IReadOnlyList<GradientStopSpec> stops, ThemeRgba fallback)
    {
        var rad = (angle - 90.0) * Math.PI / 180.0;
        var dx = Math.Cos(rad) * 0.5;
        var dy = Math.Sin(rad) * 0.5;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5 - dx, 0.5 - dy),
            EndPoint = new Point(0.5 + dx, 0.5 + dy),
        };
        AddStops(brush.GradientStops, stops, fallback);
        return brush;
    }

    private static void AddStops(IList<GradientStop> target, IReadOnlyList<GradientStopSpec> stops, ThemeRgba fallback)
    {
        if (stops.Count == 0)
        {
            var c = ThemeResourceApplier.ToColor(fallback);
            target.Add(new GradientStop { Color = c, Offset = 0 });
            target.Add(new GradientStop { Color = c, Offset = 1 });
            return;
        }

        foreach (var stop in stops.OrderBy(s => s.Offset))
            target.Add(new GradientStop { Color = ThemeResourceApplier.ToColor(stop.Colour), Offset = stop.Offset });
    }

    private static int[]? FindWeatherPools(BackgroundDefinition bg, Mood mood)
    {
        if (bg.WeatherPalettes.Count == 0)
            return null;

        string[] candidates =
        [
            $"{mood.Time}-{mood.Sky}",
            $"{mood.Sky}-{mood.Time}",
            mood.Sky.ToString(),
            mood.Time.ToString(),
            "default",
        ];

        foreach (var key in candidates)
        {
            if (bg.WeatherPalettes.TryGetValue(key, out var list) && list.Count > 0)
                return list.Select(ToRgbInt).ToArray();
        }

        return null;
    }

    private static LinearGradientBrush CreateImageVignetteScrim(ThemeRgba scrim)
    {
        var topAlpha = (byte)Math.Clamp(Math.Round(scrim.A * 1.65), 0, 210);
        var upperMidAlpha = (byte)Math.Clamp(Math.Round(scrim.A * 0.48), 0, 180);
        var lowerMidAlpha = (byte)Math.Clamp(Math.Round(scrim.A * 0.42), 0, 180);
        var bottomAlpha = (byte)Math.Clamp(Math.Round(scrim.A * 1.35), 0, 200);

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
        };
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(topAlpha, scrim.R, scrim.G, scrim.B), Offset = 0.0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(upperMidAlpha, scrim.R, scrim.G, scrim.B), Offset = 0.28 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(lowerMidAlpha, scrim.R, scrim.G, scrim.B), Offset = 0.72 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(bottomAlpha, scrim.R, scrim.G, scrim.B), Offset = 1.0 });
        return brush;
    }

    private static string? ResolveImagePath(LoadedTheme loaded, BackgroundDefinition bg, Mood mood)
    {
        var timeKey = mood.Time switch
        {
            DayTime.Dawn => "dawn",
            DayTime.Day => "day",
            DayTime.Sunset => "sunset",
            _ => "night",
        };

        if (bg.TimeImages.TryGetValue(timeKey, out var timePath))
        {
            var resolved = ResolveAssetWithBuiltInFallback(loaded, timePath);
            if (resolved is not null)
                return resolved;
        }

        return ResolveAssetWithBuiltInFallback(loaded, bg.Image);
    }

    private static string? ResolveAssetWithBuiltInFallback(LoadedTheme loaded, string? relativePath)
    {
        var resolved = loaded.ResolveAssetPath(relativePath);
        if (resolved is not null || loaded.Theme.IsBuiltIn || string.IsNullOrWhiteSpace(loaded.Theme.BaseId))
            return resolved;

        if (BuiltInThemes.Find(loaded.Theme.BaseId) is { } baseTheme)
            return new LoadedTheme(baseTheme, null, []).ResolveAssetPath(relativePath);

        return null;
    }

    private static int ToRgbInt(ThemeRgba c) => (c.R << 16) | (c.G << 8) | c.B;
}
