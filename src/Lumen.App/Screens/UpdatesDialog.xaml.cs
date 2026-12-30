using Lumen.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Shows how updates are going, and takes the key for suggestions. The key is never shown again.</summary>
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
        if (!updates.HasKey) return;
        SecondaryButtonText = "Remove key";
        Key.PlaceholderText = "Key saved (enter new key to replace)";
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

    private void OnCheck(object sender, RoutedEventArgs e) => _updates.CheckNow();

    private void OnWhatsNew(object sender, RoutedEventArgs e)
    {
        WantsNews = true;
        Hide();
    }

    private void OnKeyChanged(object sender, RoutedEventArgs e) => IsPrimaryButtonEnabled = Key.Password.Trim().Length > 0;

    private async void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Stays open until GitHub has accepted the key.
        var wait = args.GetDeferral();
        IsPrimaryButtonEnabled = false;
        string? problem;
        try { problem = await _updates.UseKeyAsync(Key.Password); }
        catch (Exception) { problem = "Couldn't reach GitHub"; }
        args.Cancel = problem is not null;
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        IsPrimaryButtonEnabled = true;
        wait.Complete();
    }

    private void OnRemove(ContentDialog sender, ContentDialogButtonClickEventArgs args) => _updates.RemoveKey();
}
