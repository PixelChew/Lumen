using Lumen.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Shows how updates are going, and turns automatic updates on and off.</summary>
public sealed partial class UpdatesDialog : ContentDialog
{
    private readonly IUpdates _updates;

    public UpdatesDialog(IUpdates updates)
    {
        _updates = updates;
        InitializeComponent();
        Opened += (_, _) => _updates.Changed += OnChanged;
        Closed += (_, _) => _updates.Changed -= OnChanged;
        ShowNow();
        Automatic.IsOn = updates.IsAutomatic;
        ShowWhen();
    }

    /// <summary>True when the user tapped What's new and wants to open the update notes.</summary>
    public bool WantsNews { get; private set; }

    private void OnChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowNow);

    private void ShowNow()
    {
        var progress = _updates.Progress;
        // The screen that covers everything has to be seen.
        if (progress is { IsClosing: true })
        {
            Hide();
            return;
        }
        Status.Text = _updates.Status;
        Check.Visibility = Ui.Show(progress is null);
        Building.Visibility = Ui.Show(progress is not null);
        // Once opened from the megaphone or first launch, What's new lives here.
        WhatsNew.Visibility = Ui.Show(!_updates.HasNews);
        if (progress is null) return;
        (Bar.Value, Step.Text) = (progress.Percent, progress.Step);
    }

    private void OnAutomatic(object sender, RoutedEventArgs e)
    {
        _updates.IsAutomatic = Automatic.IsOn;
        ShowWhen();
    }

    private void ShowWhen() => When.Text = _updates.IsAutomatic
        ? "New releases install automatically from 2 to 5 AM."
        : "Lumen only updates when you tap Check now. It then installs the newest release and restarts.";

    private void OnCheck(object sender, RoutedEventArgs e) => _updates.CheckNow();

    private void OnWhatsNew(object sender, RoutedEventArgs e)
    {
        WantsNews = true;
        Hide();
    }
}
