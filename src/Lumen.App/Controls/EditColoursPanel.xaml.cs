using System.ComponentModel;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Color = Windows.UI.Color;

namespace Lumen.App.Controls;

/// <summary>Along the bottom of the screen: your five colours, presets to drag or tap, and a colour wheel.</summary>
public sealed partial class EditColoursPanel : UserControl
{
    private EditColoursViewModel? _edit;
    private Rgb? _dragged;
    private int _over = -1;
    private bool _isShowing;

    public EditColoursPanel()
    {
        InitializeComponent();
        for (var i = 0; i < EditColoursViewModel.More.Count; i++) Presets.Items.Add(Swatch(EditColoursViewModel.More[i], i, 48, 20, $"Preset {i + 1}"));
    }

    public EditColoursViewModel? Edit
    {
        get => _edit;
        set
        {
            if (_edit is not null) _edit.PropertyChanged -= OnEdit;
            _edit = value;
            Bindings.Update();
            if (value is null) return;
            value.PropertyChanged += OnEdit;
            ShowAll();
        }
    }

    private static Grid Swatch(Rgb colour, int index, double size, double space, string name)
    {
        var swatch = new Grid { Width = size + space, Height = size + space, Tag = index, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(swatch, name);
        swatch.Children.Add(new Ellipse { Width = size, Height = size, Fill = Ui.Brush(colour) });
        return swatch;
    }

    private void OnEdit(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditColoursViewModel.Colours) or nameof(EditColoursViewModel.Selected)) ShowAll();
    }

    private void ShowAll()
    {
        if (_edit is null) return;
        ShowYours();
        var c = _edit.Current;
        Now.Fill = Ui.Brush(c);
        Code.Text = c.Hex;
        var now = Color.FromArgb(255, c.R, c.G, c.B);
        if (Wheel.Color == now) return;
        _isShowing = true;
        Wheel.Color = now;
        Shade.Value = Math.Round(c.Value * 100);
        _isShowing = false;
    }

    private void ShowYours()
    {
        // Changed in place, so a drag over them is not interrupted.
        while (Yours.Items.Count < _edit!.Colours.Count)
        {
            var place = Swatch(default, Yours.Items.Count, 48, 13, $"Colour {Yours.Items.Count + 1}");
            place.AllowDrop = true;
            place.DragOver += OnOver;
            place.DragLeave += OnLeave;
            place.Drop += OnDrop;
            place.Children.Add(new Ellipse { Width = 56, Height = 56, Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 2 });
            place.Children.Add(new FontIcon { Glyph = "\uE73E", FontSize = 16 });
            Yours.Items.Add(place);
        }
        for (var i = 0; i < _edit.Colours.Count; i++)
        {
            var place = (Grid)Yours.Items[i];
            var (disc, ring, tick) = ((Ellipse)place.Children[0], (Ellipse)place.Children[1], (FontIcon)place.Children[2]);
            var isOver = i == _over;
            disc.Fill = Ui.Brush(_edit.Colours[i]);
            disc.Opacity = isOver ? 0.4 : 1;
            ring.Visibility = Ui.Show(isOver || (i == _edit.Selected && _over < 0));
            ring.StrokeDashArray = isOver ? [2, 2] : null;
            tick.Visibility = Ui.Show(i == _edit.Selected && _over < 0);
            tick.Foreground = Ui.Glyph(_edit.Colours[i]);
        }
    }

    private void OnYours(object sender, ItemClickEventArgs e) => _edit?.Select((int)((Grid)e.ClickedItem).Tag);
    private void OnPreset(object sender, ItemClickEventArgs e) => _edit?.Pick(EditColoursViewModel.More[(int)((Grid)e.ClickedItem).Tag]);

    private void OnDrag(object sender, DragItemsStartingEventArgs e)
    {
        _dragged = EditColoursViewModel.More[(int)((Grid)e.Items[0]).Tag];
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.Data.SetText(_dragged.Value.Hex);
        Hint.Text = "Drop to replace";
    }

    private void OnDragDone(ListViewBase sender, DragItemsCompletedEventArgs e)
    {
        (_dragged, _over) = (null, -1);
        Hint.Text = "Tap a colour to edit, or drag a preset";
        if (_edit is not null) ShowYours();
    }

    private void OnOver(object sender, DragEventArgs e)
    {
        if (_dragged is null) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.IsCaptionVisible = e.DragUIOverride.IsGlyphVisible = false;
        var index = (int)((Grid)sender).Tag;
        if (index == _over) return;
        _over = index;
        ShowYours();
    }

    private void OnLeave(object sender, DragEventArgs e)
    {
        _over = -1;
        ShowYours();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        _over = -1;
        if (_dragged is { } colour) _edit?.Replace((int)((Grid)sender).Tag, colour);
        ShowYours();
    }

    private void OnWheel(ColorSpectrum sender, ColorChangedEventArgs args) => Mix();
    private void OnShade(object sender, RangeBaseValueChangedEventArgs e) => Mix();

    private void Mix()
    {
        if (_isShowing || _edit is null) return;
        var place = Wheel.HsvColor;
        _edit.Mix(Rgb.FromHsv(place.X, place.Y, Shade.Value / 100));
    }

    private void OnDone(object sender, RoutedEventArgs e) => Shell.Current?.Model.CloseColours();
}
