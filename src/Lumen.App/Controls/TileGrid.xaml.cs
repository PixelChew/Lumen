using System.Collections.Specialized;
using System.ComponentModel;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Lumen.App.Controls;

/// <summary>
/// Up to six tiles in a native GridView. It gives taps, ticks for Select mode, dragging to reorder in Edit mode,
/// and otherwise dragging one light onto another to copy its look.
/// The tiles always fill the space, so the grid itself never scrolls.
/// </summary>
public sealed partial class TileGrid : UserControl
{
    /// <summary>Windows waits about twice as long before it calls a touch a press and hold.</summary>
    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(350);
    private const double HoldWobble = 12;

    private AppViewModel? _model;
    private TilesScreenViewModel? _screen;
    private bool _isListening;
    private bool _isTicking;
    private readonly DispatcherQueueTimer _hold;
    private GridViewItem? _pressed;
    private Point _pressedAt;
    private bool _wasHeld;
    /// <summary>Which light in a group was touched, or null for the tile itself.</summary>
    private int? _pressedDisc;
    /// <summary>The light being dragged onto another, outside Edit mode.</summary>
    private TileViewModel? _dragged;

    public TileGrid()
    {
        InitializeComponent();
        Loaded += (_, _) => Listen();
        Unloaded += (_, _) => { _hold!.Stop(); StopListening(); };
        _hold = DispatcherQueue.CreateTimer();
        (_hold.Interval, _hold.IsRepeating) = (HoldTime, false);
        _hold.Tick += (_, _) => { if (_pressed is { } tile) Open(tile); };
        // The tiles mark these as handled, so they are asked for anyway.
        List.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        List.AddHandler(PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        List.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => _hold.Stop()), true);
        List.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => _hold.Stop()), true);
        List.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => _hold.Stop()), true);
    }

    public TilesScreenViewModel? Screen => _screen;

    public void Show(AppViewModel model, TilesScreenViewModel screen)
    {
        StopListening();
        (_model, _screen) = (model, screen);
        if (screen is LightsViewModel) List.ItemsPanel = (ItemsPanelTemplate)Resources["MixedWidths"];
        Bindings.Update();
        Listen();
    }

    private void Listen()
    {
        if (_isListening || _model is null || _screen is null) return;
        _isListening = true;
        _model.PropertyChanged += OnModel;
        _screen.PropertyChanged += OnScreen;
        _screen.Tiles.CollectionChanged += OnTiles;
        UseMode();
        Fit();
    }

    private void StopListening()
    {
        if (!_isListening) return;
        _isListening = false;
        _model!.PropertyChanged -= OnModel;
        _screen!.PropertyChanged -= OnScreen;
        _screen.Tiles.CollectionChanged -= OnTiles;
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppViewModel.IsSelecting) or nameof(AppViewModel.IsEditing)) UseMode();
    }

    private void OnScreen(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TilesScreenViewModel.Columns) or nameof(TilesScreenViewModel.Rows)) Fit();
    }

    private void UseMode()
    {
        var isSelecting = _model!.IsSelecting;
        var isEditing = _model.IsEditing && _screen is HomeViewModel;
        _isTicking = true;
        List.IsItemClickEnabled = !isSelecting && !isEditing;
        List.SelectionMode = isSelecting ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
        List.CanDragItems = !isSelecting;
        List.CanReorderItems = List.AllowDrop = isEditing;
        if (isSelecting)
        {
            // Ticks made before swiping away and back again.
            foreach (var tile in _screen!.Tiles)
            {
                if (tile.IsSelected && !List.SelectedItems.Contains(tile)) List.SelectedItems.Add(tile);
            }
        }
        _isTicking = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Fit();
    private void OnSize(object sender, SizeChangedEventArgs e) => Fit();

    private void OnContainer(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        Span(args.ItemContainer, args.ItemIndex);
        // Each tile takes drops itself. Containers are reused, so the handlers are only added once.
        var tile = args.ItemContainer;
        tile.AllowDrop = true;
        tile.DragOver -= OnOver;
        tile.DragLeave -= OnLeave;
        tile.Drop -= OnDrop;
        tile.DragOver += OnOver;
        tile.DragLeave += OnLeave;
        tile.Drop += OnDrop;
        if (List.ItemsPanelRoot is VariableSizedWrapGrid) DispatcherQueue.TryEnqueue(Fit);
    }

    // Queued, so the grid has made its containers first.
    private void OnTiles(object? sender, NotifyCollectionChangedEventArgs e) => DispatcherQueue.TryEnqueue(Fit);

    private void Span(DependencyObject? container, int index)
    {
        if (container is FrameworkElement tile && _screen is not null) VariableSizedWrapGrid.SetColumnSpan(tile, _screen.SpanAt(index));
    }

    private void Fit()
    {
        if (_screen is null || List.ActualWidth <= 0 || List.ActualHeight <= 0) return;
        // Whole numbers, so rounding can never push the last tile onto a new row.
        var width = Math.Floor(List.ActualWidth / _screen.Columns);
        var height = Math.Floor(List.ActualHeight / _screen.Rows);
        switch (List.ItemsPanelRoot)
        {
            case ItemsWrapGrid panel:
                (panel.MaximumRowsOrColumns, panel.ItemWidth, panel.ItemHeight) = (_screen.Columns, width, height);
                break;
            case VariableSizedWrapGrid panel:
                (panel.MaximumRowsOrColumns, panel.ItemWidth, panel.ItemHeight) = (_screen.Columns, width, height);
                for (var i = 0; i < _screen.Tiles.Count; i++)
                {
                    if (List.ContainerFromIndex(i) is not GridViewItem tile) continue;
                    Span(tile, i);
                    // This panel keeps the old size for tiles it thinks have not changed, so each one is told.
                    (tile.Width, tile.Height) = (Math.Max(0, width * _screen.SpanAt(i) - tile.Margin.Right), Math.Max(0, height - tile.Margin.Bottom));
                    tile.InvalidateMeasure();
                }
                panel.InvalidateMeasure();
                panel.InvalidateArrange();
                break;
        }
    }

    private void OnTap(object sender, ItemClickEventArgs e)
    {
        // Lifting the finger after a press and hold is not a tap.
        var disc = _pressedDisc;
        _pressedDisc = null;
        if (!_wasHeld && e.ClickedItem is TileViewModel tile) _model?.Tap(tile, disc);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        _hold.Stop();
        _wasHeld = false;
        _pressed = TileFrom(e.OriginalSource);
        _pressedDisc = DiscFrom(e.OriginalSource);
        if (_pressed is null) return;
        _pressedAt = e.GetCurrentPoint(List).Position;
        _hold.Start();
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_hold.IsRunning) return;
        var at = e.GetCurrentPoint(List).Position;
        // A swipe or a drag, not a hold.
        if (Math.Abs(at.X - _pressedAt.X) > HoldWobble || Math.Abs(at.Y - _pressedAt.Y) > HoldWobble) _hold.Stop();
    }

    /// <summary>A right click or the menu key. Windows also raises it for its own, slower press and hold.</summary>
    private void OnHold(UIElement sender, ContextRequestedEventArgs e)
    {
        _hold.Stop();
        if (_wasHeld) e.Handled = true;
        else if (TileFrom(e.OriginalSource) is { } item) e.Handled = Open(item);
    }

    private bool Open(GridViewItem item)
    {
        if (_model is not { OpenLight: null } || List.ItemFromContainer(item) is not TileViewModel tile) return false;
        Shell.Current?.OpenLight(tile, item);
        return _wasHeld = _model.OpenLight is not null;
    }

    /// <summary>The tile under a touch. None for a brightness slider, which can be held still.</summary>
    private static GridViewItem? TileFrom(object source)
    {
        var at = source as DependencyObject;
        while (at is not null and not GridViewItem)
        {
            if (at is Slider or Thumb) return null;
            at = VisualTreeHelper.GetParent(at);
        }
        return at as GridViewItem;
    }

    private static int? DiscFrom(object source)
    {
        for (var at = source as DependencyObject; at is not null and not GridViewItem; at = VisualTreeHelper.GetParent(at))
            if (at is Grid { Tag: int index }) return index;
        return null;
    }

    private void OnTicked(object sender, SelectionChangedEventArgs e)
    {
        if (!_isTicking) _model?.SetSelected(e.AddedItems.OfType<TileViewModel>(), e.RemovedItems.OfType<TileViewModel>());
    }

    private void OnDragging(object sender, DragItemsStartingEventArgs e)
    {
        _hold.Stop();
        _dragged = null;
        // Edit mode reorders, which the grid does by itself.
        if (_model is not { IsEditing: false }) return;
        // Nothing was pressed when the touch began on a brightness slider.
        if (_pressed is null || e.Items is not [TileViewModel tile] || !_model.CanCopyFrom(tile))
        {
            e.Cancel = true;
            return;
        }
        // Moving after a press and hold puts the panel away and carries the light instead.
        _model.CloseLight();
        _dragged = tile;
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.Data.SetText(tile.Name);
    }

    /// <summary>The light under a drag that would take the dragged light's look, if any.</summary>
    private TileViewModel? TargetOf(object sender) =>
        _dragged is { } from && List.ItemFromContainer((DependencyObject)sender) is TileViewModel to && _model!.CanCopy(from, to) ? to : null;

    private void OnOver(object sender, DragEventArgs e)
    {
        if (TargetOf(sender) is not { } to) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.IsCaptionVisible = e.DragUIOverride.IsGlyphVisible = false;
        to.IsDropTarget = true;
        e.Handled = true;
    }

    private void OnLeave(object sender, DragEventArgs e)
    {
        if (List.ItemFromContainer((DependencyObject)sender) is TileViewModel tile) tile.IsDropTarget = false;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (TargetOf(sender) is not { } to) return;
        to.IsDropTarget = false;
        e.Handled = true;
        _model!.Copy(_dragged!, to);
    }

    private void OnDragged(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        _dragged = null;
        if (_screen is null) return;
        foreach (var tile in _screen.Tiles) tile.IsDropTarget = false;
        if (_model is { IsEditing: true }) _model.KeepOrder();
    }
}
