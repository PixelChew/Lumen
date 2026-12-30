using System.ComponentModel;
using Lumen.Presentation.Lights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>Colour or White, and five of each. Used by the room controls and the press and hold panel.</summary>
public sealed partial class ColourPicker : UserControl
{
    private LightControls? _controls;
    private bool _isRoom;

    public ColourPicker()
    {
        InitializeComponent();
        Arrange();
        Loaded += (_, _) => Listen(_controls);
        Unloaded += (_, _) => Listen(null);
    }

    public LightControls? Controls
    {
        get => _controls;
        set
        {
            Listen(null);
            _controls = value;
            Bindings.Update();
            Listen(value);
        }
    }

    /// <summary>The room shows rows of three, with the edit button. The panel shows one row.</summary>
    public bool IsRoom
    {
        get => _isRoom;
        set
        {
            _isRoom = value;
            Arrange();
        }
    }

    private void Arrange()
    {
        Cells.MinItemHeight = _isRoom ? 56 : 52;
        Area.Height = _isRoom ? 112 : 52;
        Area.Margin = new Thickness(0, _isRoom ? 22 : 9, 0, 0);
        ShowMode();
    }

    private void Listen(LightControls? controls)
    {
        if (_controls is not null) _controls.PropertyChanged -= OnControlsChanged;
        if (controls is null) return;
        controls.PropertyChanged += OnControlsChanged;
        ShowMode();
    }

    private void OnControlsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LightControls.ModeIndex)) ShowMode();
    }

    private void ShowMode()
    {
        var isWhite = _controls?.ModeIndex == 1;
        Modes.SelectedItem = isWhite ? WhiteMode : ColourMode;
        More.Visibility = Ui.Show(_isRoom && !isWhite);
        // The room has a spare sixth place for Daylight. The panel's one row gets a little tighter.
        // Without Daylight there are five whites, which fit where the colours do.
        var isTight = isWhite && _controls?.HasDaylight == true;
        var (across, width) = _isRoom ? (3, 64) : isTight ? (6, 48) : (5, 52);
        Cells.MaximumRowsOrColumns = across;
        Cells.MinItemWidth = width;
        Area.Width = across * width;
        var template = (DataTemplate)Resources[_isRoom ? "RoomSwatch" : isTight ? "PanelWhiteSwatch" : "PanelSwatch"];
        if (!ReferenceEquals(Items.ItemTemplate, template)) Items.ItemTemplate = template;
    }

    private void OnMode(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var index = sender.SelectedItem == WhiteMode ? 1 : 0;
        if (_controls is not null && sender.SelectedItem is not null && _controls.ModeIndex != index) _controls.ModeIndex = index;
    }

    private void OnMore(object sender, RoutedEventArgs e) => Shell.Current?.Model.OpenColours();

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Swatch swatch) _controls?.Pick(swatch);
    }
}
