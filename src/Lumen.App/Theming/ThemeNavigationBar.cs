using System.Collections.Specialized;
using System.ComponentModel;
using Lumen.Core.Theming;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: native WinUI SelectorBar and ToggleButton dock synced with AppViewModel.Screens and ScreenIndex.
/// </summary>
public sealed partial class ThemeNavigationBar : UserControl
{
    private readonly AppViewModel _model;
    private readonly Border _frame;
    private readonly StackPanel _container = new() { Spacing = 8 };
    private readonly SelectorBar _selectorBar = new();
    private readonly StackPanel _dockPanel = new() { Spacing = 8 };
    private readonly List<ToggleButton> _dockButtons = [];
    private NavigationMode _mode = NavigationMode.FlipHorizontal;
    private UIElement? _drawerSlot;
    private bool _syncing;
    private bool _listening;

    public ThemeNavigationBar(AppViewModel model)
    {
        _model = model;
        _frame = new Border
        {
            Padding = new Thickness(12, 6, 12, 6),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            Background = (Brush)Application.Current.Resources["ChipBackgroundBrush"],
            CornerRadius = (CornerRadius)Application.Current.Resources["PillCornerRadius"],
            Child = _container,
        };
        Content = _frame;

        _selectorBar.SelectionChanged += OnSelectorChanged;
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => Detach();
    }

    public void ApplyMode(NavigationMode mode, UIElement? drawerButton = null)
    {
        _mode = mode;
        _drawerSlot = drawerButton;
        _container.Children.Clear();

        switch (mode)
        {
            case NavigationMode.TabBarTop:
            case NavigationMode.TabBarBottom:
                _container.Orientation = Orientation.Horizontal;
                if (_drawerSlot is not null) _container.Children.Add(_drawerSlot);
                _container.Children.Add(_selectorBar);
                HorizontalAlignment = HorizontalAlignment.Center;
                VerticalAlignment = mode == NavigationMode.TabBarTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                Visibility = Visibility.Visible;
                break;

            case NavigationMode.DockBottom:
                _container.Orientation = Orientation.Horizontal;
                _dockPanel.Orientation = Orientation.Horizontal;
                if (_drawerSlot is not null) _container.Children.Add(_drawerSlot);
                _container.Children.Add(_dockPanel);
                HorizontalAlignment = HorizontalAlignment.Center;
                VerticalAlignment = VerticalAlignment.Bottom;
                Visibility = Visibility.Visible;
                break;

            case NavigationMode.DockLeft:
                _container.Orientation = Orientation.Vertical;
                _dockPanel.Orientation = Orientation.Vertical;
                _container.Children.Add(_dockPanel);
                if (_drawerSlot is not null) _container.Children.Add(_drawerSlot);
                HorizontalAlignment = HorizontalAlignment.Left;
                VerticalAlignment = VerticalAlignment.Center;
                Visibility = Visibility.Visible;
                break;

            default:
                Visibility = Visibility.Collapsed;
                return;
        }

        _frame.BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"];
        _frame.Background = (Brush)Application.Current.Resources["ChipBackgroundBrush"];
        _frame.CornerRadius = (CornerRadius)Application.Current.Resources["PillCornerRadius"];
        RebuildItems();
        SyncSelection();
    }

    public void Detach()
    {
        if (!_listening) return;
        _listening = false;
        _model.PropertyChanged -= OnModelChanged;
        _model.Screens.CollectionChanged -= OnScreensChanged;
    }

    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        _model.PropertyChanged += OnModelChanged;
        _model.Screens.CollectionChanged += OnScreensChanged;
        if (_mode != NavigationMode.FlipHorizontal)
        {
            RebuildItems();
            SyncSelection();
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppViewModel.ScreenIndex))
            SyncSelection();
    }

    private void OnScreensChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_mode == NavigationMode.FlipHorizontal) return;
        RebuildItems();
        SyncSelection();
    }

    private void RebuildItems()
    {
        _syncing = true;
        try
        {
            if (_mode is NavigationMode.TabBarTop or NavigationMode.TabBarBottom)
            {
                _selectorBar.Items.Clear();
                for (var i = 0; i < _model.Screens.Count; i++)
                {
                    var screen = _model.Screens[i];
                    var item = new SelectorBarItem
                    {
                        Text = LabelFor(screen, i),
                        Icon = new FontIcon { Glyph = GlyphFor(screen), FontSize = 14 },
                        MinHeight = 44,
                        Tag = i,
                    };
                    _selectorBar.Items.Add(item);
                }
            }
            else if (_mode is NavigationMode.DockBottom or NavigationMode.DockLeft)
            {
                _dockPanel.Children.Clear();
                _dockButtons.Clear();
                var isVertical = _mode == NavigationMode.DockLeft;
                for (var i = 0; i < _model.Screens.Count; i++)
                {
                    var screen = _model.Screens[i];
                    var index = i;
                    var content = new StackPanel
                    {
                        Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal,
                        Spacing = isVertical ? 2 : 8,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    };
                    content.Children.Add(new FontIcon { Glyph = GlyphFor(screen), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center });
                    content.Children.Add(new TextBlock
                    {
                        Text = LabelFor(screen, i),
                        FontSize = isVertical ? 11 : 14,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    });

                    var button = new ToggleButton
                    {
                        MinWidth = isVertical ? 60 : 48,
                        MinHeight = 44,
                        Padding = new Thickness(isVertical ? 6 : 14, 6, isVertical ? 6 : 14, 6),
                        Content = content,
                        CornerRadius = (CornerRadius)Application.Current.Resources["SmallCornerRadius"],
                        Tag = index,
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, LabelFor(screen, i));
                    button.Click += OnDockClick;
                    _dockButtons.Add(button);
                    _dockPanel.Children.Add(button);
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncSelection()
    {
        _syncing = true;
        try
        {
            var index = _model.ScreenIndex;
            if (_mode is NavigationMode.TabBarTop or NavigationMode.TabBarBottom)
            {
                if (index >= 0 && index < _selectorBar.Items.Count)
                    _selectorBar.SelectedItem = _selectorBar.Items[index];
            }
            else if (_mode is NavigationMode.DockBottom or NavigationMode.DockLeft)
            {
                for (var i = 0; i < _dockButtons.Count; i++)
                    _dockButtons[i].IsChecked = i == index;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnSelectorChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncing || sender.SelectedItem is not { Tag: int index }) return;
        if (index != _model.ScreenIndex)
            _model.ScreenIndex = index;
    }

    private void OnDockClick(object sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not ToggleButton { Tag: int index }) return;
        _model.ScreenIndex = index;
        SyncSelection();
    }

    private string LabelFor(ScreenViewModel screen, int index)
    {
        if (screen is LightsViewModel)
        {
            var number = _model.Screens.Take(index + 1).Count(s => s is LightsViewModel);
            var total = _model.Screens.Count(s => s is LightsViewModel);
            return total > 1 ? $"Lights {number}" : "Lights";
        }
        return screen.Title;
    }

    private static string GlyphFor(ScreenViewModel screen) => screen switch
    {
        HomeViewModel => "\uE80F",
        LightsViewModel => "\uEA80",
        WeatherScreenViewModel => "\uE753",
        MusicScreenViewModel => "\uEC4F",
        SystemScreenViewModel => "\uE713",
        _ => "\uE700",
    };
}
