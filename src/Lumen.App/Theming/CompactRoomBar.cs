using System.ComponentModel;
using Lumen.App.Controls;
using Lumen.Core.Theming;
using Lumen.Presentation.Screens;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: WinUI 3 horizontal room-control bar and flyout drawer trigger used when a theme moves or hides the vertical RoomPanel.
/// </summary>
public sealed partial class CompactRoomBar : UserControl
{
    private readonly AppViewModel _model;
    private readonly Border _frame;
    private readonly Button _powerButton;
    private readonly FontIcon _powerIcon;
    private readonly TextBlock _powerText;
    private readonly TextBlock _levelText;
    private readonly Slider _slider;
    private readonly Button _colourButton;
    private readonly Flyout _colourFlyout;
    private bool _syncingSlider;
    private bool _listening;
    private readonly Border _pickerHost;
    private Brush? _on, _onText, _off, _offText;
    private ButtonPaint? _paint;

    public CompactRoomBar(AppViewModel model)
    {
        _model = model;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("ms-appx:///Themes/BrightnessSlider.xaml"),
        });

        _frame = new Border
        {
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)Application.Current.Resources["CardCornerRadius"],
            Padding = new Thickness(16, 0, 16, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        _powerIcon = new FontIcon { FontSize = 18, Glyph = "\uE7E8" };
        _powerText = new TextBlock { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var powerContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        powerContent.Children.Add(_powerIcon);
        powerContent.Children.Add(_powerText);
        _powerButton = new Button
        {
            MinWidth = 148,
            MinHeight = 44,
            Height = 48,
            Padding = new Thickness(16, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)Application.Current.Resources["CardBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            Content = powerContent,
        };
        _powerButton.Click += (_, _) => _model.Room.TogglePower();

        _levelText = new TextBlock
        {
            Width = 58,
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
        };
        _slider = new Slider
        {
            Style = (Style)Resources["BrightnessSliderStyle"],
            Orientation = Orientation.Horizontal,
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 10,
            SmallChange = 10,
            LargeChange = 10,
            Height = 44,
            MinWidth = 140,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            IsThumbToolTipEnabled = false,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_slider, "Room brightness");
        _slider.ValueChanged += OnSliderChanged;

        var picker = new ColourPicker { IsRoom = true, Controls = _model.Room };
        _pickerHost = new Border
        {
            Padding = new Thickness(16),
            Background = (Brush)Application.Current.Resources["PanelBackgroundBrush"],
            BorderBrush = (Brush)Application.Current.Resources["PanelStrokeBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)Application.Current.Resources["CardCornerRadius"],
            Child = picker,
        };
        _colourFlyout = new Flyout
        {
            Content = _pickerHost,
            LightDismissOverlayMode = LightDismissOverlayMode.Auto,
            FlyoutPresenterStyle = CreateBareFlyoutStyle(),
        };

        var colourContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        colourContent.Children.Add(new FontIcon { FontSize = 16, Glyph = "\uE790" });
        colourContent.Children.Add(new TextBlock { FontSize = 16, Text = "Colours", VerticalAlignment = VerticalAlignment.Center });
        _colourButton = new Button
        {
            MinWidth = 112,
            MinHeight = 44,
            Height = 48,
            Padding = new Thickness(14, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = colourContent,
            Flyout = _colourFlyout,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_colourButton, "Room colours");

        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var sunIcon = new FontIcon { FontSize = 18, Glyph = "\uE706", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_powerButton, 0);
        Grid.SetColumn(sunIcon, 1);
        Grid.SetColumn(_slider, 2);
        Grid.SetColumn(_levelText, 3);
        Grid.SetColumn(_colourButton, 4);

        grid.Children.Add(_powerButton);
        grid.Children.Add(sunIcon);
        grid.Children.Add(_slider);
        grid.Children.Add(_levelText);
        grid.Children.Add(_colourButton);
        _frame.Child = grid;
        Content = _frame;

        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => Detach();
        ActualThemeChanged += (_, _) => ShowPower();
        Refresh();
    }

    public void SetSurface(Brush background, double borderThickness)
    {
        _frame.Background = background;
        _frame.BorderThickness = new Thickness(borderThickness);
        _frame.BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"];
        _frame.CornerRadius = (CornerRadius)Application.Current.Resources["CardCornerRadius"];
        _powerButton.Background = (Brush)Application.Current.Resources["CardBrush"];
        _powerButton.BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"];
    }

    /// <summary>A theme's colours for the power button. Each one left out stays as normal.</summary>
    public void SetButtonStyle(Brush? on, Brush? onText, Brush? off, Brush? offText)
    {
        (_on, _onText, _off, _offText) = (on, onText, off, offText);
        ShowPower();
    }

    /// <summary>The colours open on a panel, which stays light or dark with the page when the bar does not.</summary>
    public void SetPanelTheme(ElementTheme theme) => _pickerHost.RequestedTheme = theme;

    private void ShowPower() =>
        PowerButtonLook.Show(_powerButton, _powerIcon, ref _paint, _model.Room.IsOn, ActualTheme, _on, _onText, _off, _offText);

    public static Button CreateDrawerTrigger(
        AppViewModel model,
        LoadedTheme loaded,
        Brush roomBackground,
        double strokeThickness,
        bool compact = false)
    {
        var panel = new RoomPanel
        {
            Width = 280,
            Height = 560,
            Model = model,
        };
        ThemeResourceApplier.ApplyToElementResources(panel, loaded);
        if (panel.Content is Grid roomGrid)
        {
            roomGrid.Background = roomBackground;
            roomGrid.BorderThickness = new Thickness(strokeThickness);
        }

        var flyout = new Flyout
        {
            Content = panel,
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
            LightDismissOverlayMode = LightDismissOverlayMode.Off,
            FlyoutPresenterStyle = CreateBareFlyoutStyle(),
        };

        var content = new StackPanel
        {
            Orientation = compact ? Orientation.Vertical : Orientation.Horizontal,
            Spacing = compact ? 2 : 8,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        content.Children.Add(new FontIcon { FontSize = 16, Glyph = "\uEA80", HorizontalAlignment = HorizontalAlignment.Center });
        content.Children.Add(new TextBlock
        {
            FontSize = compact ? 11 : 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Text = "Room",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var button = new Button
        {
            MinWidth = compact ? 60 : 44,
            MinHeight = 44,
            Height = compact ? 52 : 44,
            Padding = new Thickness(compact ? 6 : 14, 0, compact ? 6 : 14, 0),
            Content = content,
            Flyout = flyout,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Room controls");
        return button;
    }

    public void Refresh()
    {
        var canUse = _model.CanUseRoom;
        _powerButton.IsEnabled = canUse;
        _slider.IsEnabled = canUse;
        _colourButton.IsEnabled = canUse;

        _powerText.Text = _model.RoomText;
        ShowPower();
        _levelText.Text = _model.Room.LevelText;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_powerButton, _model.RoomText);

        _syncingSlider = true;
        try
        {
            if (Math.Abs(_slider.Value - _model.Room.Level) >= 0.5)
                _slider.Value = _model.Room.Level;
        }
        finally
        {
            _syncingSlider = false;
        }
    }

    public void Detach()
    {
        if (!_listening) return;
        _listening = false;
        _model.PropertyChanged -= OnModelChanged;
        _model.Room.PropertyChanged -= OnRoomChanged;
    }

    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        _model.PropertyChanged += OnModelChanged;
        _model.Room.PropertyChanged += OnRoomChanged;
        Refresh();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppViewModel.RoomText) or nameof(AppViewModel.CanUseRoom))
            Refresh();
    }

    private void OnRoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Lumen.Presentation.Lights.LightControls.IsOn)
            or nameof(Lumen.Presentation.Lights.LightControls.Level)
            or nameof(Lumen.Presentation.Lights.LightControls.LevelText))
        {
            Refresh();
        }
    }

    private void OnSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingSlider) return;
        _model.Room.Level = e.NewValue;
    }

    private static Style CreateBareFlyoutStyle()
    {
        var style = new Style(typeof(FlyoutPresenter))
        {
            BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"],
        };
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Colors.Transparent)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        style.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        return style;
    }
}
