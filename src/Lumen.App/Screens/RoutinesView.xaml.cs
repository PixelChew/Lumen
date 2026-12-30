using System.Numerics;
using Lumen.Core;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

/// <summary>A tap runs a routine. Its pencil, or a press and hold, changes it.</summary>
public sealed partial class RoutinesView : UserControl
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page), typeof(RoutinesViewModel),
        typeof(RoutinesView), new PropertyMetadata(null, static (sender, _) => ((RoutinesView)sender).Bindings.Update()));

    private bool _wasHeld;
    private bool _isOpen;

    public RoutinesView()
    {
        InitializeComponent();
        // The buttons mark these as handled, so they are asked for anyway.
        List.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _wasHeld = false), true);
    }

    public RoutinesViewModel Page
    {
        get => (RoutinesViewModel)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public string Hint(bool isEmpty) => isEmpty
        ? "Save your current lights as a routine"
        : "";

    private void OnLoaded(object sender, RoutedEventArgs e) => Fit();
    private void OnSize(object sender, SizeChangedEventArgs e) => Fit();

    /// <summary>Three across and two down fill the space.</summary>
    private void Fit()
    {
        if (List.ItemsPanelRoot is not ItemsWrapGrid panel || List.ActualWidth <= 0 || List.ActualHeight <= 0) return;
        (panel.ItemWidth, panel.ItemHeight) = (Math.Floor(List.ActualWidth / 3), Math.Floor(List.ActualHeight / 2));
    }

    private void OnTap(object sender, ItemClickEventArgs e)
    {
        // Lifting the finger after a press and hold is not a tap.
        if (_wasHeld || e.ClickedItem is not RoutineViewModel button || Shell.Current is not { } shell) return;
        if (!button.IsNew)
        {
            Pulse(button);
            shell.Model.RunRoutine(button);
        }
        else if (!button.HasProblem) _ = EditAsync(button);
    }

    private void Pulse(RoutineViewModel button)
    {
        if (List.ContainerFromItem(button) is not FrameworkElement container) return;
        var visual = ElementCompositionPreview.GetElementVisual(container);
        visual.CenterPoint = new Vector3((float)(container.ActualWidth / 2), (float)(container.ActualHeight / 2), 0);
        var scale = visual.Compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0f, Vector3.One);
        scale.InsertKeyFrame(0.45f, new Vector3(0.96f, 0.96f, 1f));
        scale.InsertKeyFrame(1f, Vector3.One);
        scale.Duration = TimeSpan.FromMilliseconds(220);
        visual.StartAnimation("Scale", scale);
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is RoutineViewModel button) _ = EditAsync(button);
    }

    private void OnHold(UIElement sender, ContextRequestedEventArgs e)
    {
        var at = e.OriginalSource as DependencyObject;
        while (at is not null and not GridViewItem) at = VisualTreeHelper.GetParent(at);
        if (at is not GridViewItem item || List.ItemFromContainer(item) is not RoutineViewModel { IsNew: false } button) return;
        e.Handled = _wasHeld = true;
        _ = EditAsync(button);
    }

    private async Task EditAsync(RoutineViewModel button)
    {
        if (_isOpen || Shell.Current is not { } shell) return;
        _isOpen = true;
        try
        {
            var editor = shell.Model.EditRoutine(button);
            var dialog = new RoutineDialog(editor) { XamlRoot = XamlRoot, RequestedTheme = ElementTheme.Dark };
            var result = await dialog.ShowAsync();
            if (dialog.IsDeleted && button.Routine is { } routine) shell.Model.DeleteRoutine(routine.Id);
            else if (result == ContentDialogResult.Primary) shell.Model.SaveRoutine(editor);
        }
        catch (Exception e) { Log.Warning("App", "Could not show the routine", e); }
        finally { _isOpen = false; }
    }
}
