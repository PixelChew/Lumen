using System.ComponentModel;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Lumen.App.Screens;

public sealed partial class RoutineDialog : ContentDialog
{
    private const double BodyHeight = 300;
    /// <summary>Everything but the lights or schedule while the keyboard is up: heading, name box, gaps and buttons.</summary>
    private const double Around = 272;

    public RoutineDialog(RoutineEditorViewModel editor)
    {
        Editor = editor;
        InitializeComponent();
        Icons.SelectedItem = editor.Icon;
        Parts.SelectedItem = LightsPart;
        // Filled here, because a row can only be chosen once the list has its rows, and bindings run later.
        LightsList.ItemsSource = Ui.RoutineLights(editor.Lights);
        LightsList.SelectedItem = editor.Lights.FirstOrDefault(l => l.IsIncluded) ?? editor.Lights.FirstOrDefault();
        TimeBox.Time = editor.Time.ToTimeSpan();
        TimeBox.TimeChanged += (_, e) =>
        {
            if (e.NewTime >= TimeSpan.Zero && e.NewTime < TimeSpan.FromDays(1)) editor.Time = TimeOnly.FromTimeSpan(e.NewTime);
        };
        foreach (var day in RoutineEditorViewModel.Week) Days.Children.Add(DayButton(editor, day));
        IsPrimaryButtonEnabled = editor.CanSave;
        PropertyChangedEventHandler changed = (_, e) =>
        {
            if (e.PropertyName == nameof(RoutineEditorViewModel.CanSave)) IsPrimaryButtonEnabled = editor.CanSave;
        };
        editor.PropertyChanged += changed;
        Closed += (_, _) => editor.PropertyChanged -= changed;
        DialogUi.ForTouch(this);
        _ = new KeyboardFit(this, [NameBox], Fit);
    }

    public RoutineEditorViewModel Editor { get; }
    public bool IsDeleted { get; private set; }

    /// <summary>With less room only the name and the lights or schedule stay.</summary>
    private void Fit(double? room)
    {
        Icons.Visibility = Foot.Visibility = Ui.Show(room is null);
        Body.Height = room is { } height ? Math.Clamp(height - Around, 0, BodyHeight) : BodyHeight;
    }

    private static ToggleButton DayButton(RoutineEditorViewModel editor, DayOfWeek day)
    {
        var button = new ToggleButton
        {
            Content = RoutineEditorViewModel.ShortName(day), IsChecked = editor.RunsOn(day), Width = 80, Height = 44, Padding = new Thickness(0),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, day.ToString());
        button.Click += (_, _) => editor.SetDay(day, button.IsChecked == true);
        return button;
    }

    private void OnPart(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var isSchedule = sender.SelectedItem == SchedulePart;
        LightsArea.Visibility = UseNow.Visibility = Ui.Hide(isSchedule);
        ScheduleArea.Visibility = Ui.Show(isSchedule);
    }

    private void OnLight(object sender, SelectionChangedEventArgs e)
    {
        if (LightsList.SelectedItem is RoutineLightChoice light) LightDetail.Light = light;
    }

    private void OnUseNow(object sender, RoutedEventArgs e) => Editor.UseNow();

    private void OnIcon(object sender, SelectionChangedEventArgs e)
    {
        if (Icons.SelectedItem is RoutineIcon icon) Editor.Icon = icon;
    }

    private void OnCheck(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (box.Tag is not RoutineLightChoice choice) return;
        choice.IsIncluded = box.IsChecked == true;
        LightsList.SelectedItem = choice;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        IsDeleted = true;
        Hide();
    }
}
