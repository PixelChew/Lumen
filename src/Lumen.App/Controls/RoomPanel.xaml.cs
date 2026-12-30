using System.ComponentModel;
using Lumen.App.Theming;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>The controls on the left of every screen but System.</summary>
public sealed partial class RoomPanel : UserControl
{
    private AppViewModel? _model;

    private Brush? _on, _onText, _off, _offText;
    private ButtonPaint? _paint;

    public RoomPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Listen(_model);
            Shell.Current?.StyleNewCard(this);
        };
        Unloaded += (_, _) => Listen(null);
        ActualThemeChanged += (_, _) => ShowPower();
    }

    public AppViewModel? Model
    {
        get => _model;
        set
        {
            Listen(null);
            _model = value;
            Listen(value);
            Colours.Controls = value?.Room;
            Bindings.Update();
        }
    }

    /// <summary>A theme's colours for the power button. Each one left out stays as normal.</summary>
    public void SetButtonStyle(Brush? on, Brush? onText, Brush? off, Brush? offText)
    {
        (_on, _onText, _off, _offText) = (on, onText, off, offText);
        ShowPower();
    }

    private void Listen(AppViewModel? model)
    {
        if (_model is not null) _model.Room.PropertyChanged -= OnRoom;
        if (model is null) return;
        model.Room.PropertyChanged += OnRoom;
        ShowPower();
    }

    private void OnRoom(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LightControls.IsOn)) ShowPower();
    }

    private void ShowPower()
    {
        if (_model is not { } model) return;
        PowerButtonLook.Show(Power, PowerIcon, ref _paint, model.Room.IsOn, ActualTheme, _on, _onText, _off, _offText);
    }

    private void OnPower(object sender, RoutedEventArgs e) => _model?.Room.TogglePower();
}
