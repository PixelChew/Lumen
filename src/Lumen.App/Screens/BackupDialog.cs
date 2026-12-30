using Lumen.Core;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Lumen.App.Screens;

/// <summary>
/// Saves and restores Lumen's setup from a portable .lumenbackup file.
/// Passwords, tokens and API keys are never included.
/// </summary>
public sealed partial class BackupDialog : ContentDialog
{
    private readonly AppViewModel _app;
    private readonly Button _saveButton;
    private readonly Button _restoreButton;
    private readonly ProgressRing _busy = new() { Width = 24, Height = 24, IsActive = false, Visibility = Visibility.Collapsed };
    private readonly InfoBar _status = new() { IsOpen = false, IsClosable = false };
    private readonly StackPanel _confirmPanel;
    private readonly TextBlock _confirmText;
    private readonly Button _confirmRestoreButton;
    private readonly Button _cancelRestoreButton;
    private string? _pendingRestorePath;
    private bool _isBusy;

    public BackupDialog(AppViewModel app)
    {
        _app = app;
        Title = "Backup & restore";
        CloseButtonText = "Close";
        DefaultButton = ContentDialogButton.Close;
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];

        var description = new TextBlock
        {
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["QuietTextBrush"],
            Text = "Includes lights, groups, routines, colours, themes, weather, streaming services, speaker and page order. Passwords, keys and sign-ins are not included.",
        };

        _saveButton = new Button
        {
            Height = 48,
            Padding = new Thickness(20, 0, 20, 0),
            FontSize = 16,
            Content = "Export backup",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _saveButton.Click += OnSaveBackup;

        _restoreButton = new Button
        {
            Height = 48,
            Padding = new Thickness(20, 0, 20, 0),
            FontSize = 16,
            Content = "Restore backup",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _restoreButton.Click += OnPickRestore;

        var buttons = new Grid { ColumnSpacing = 12 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.Children.Add(_saveButton);
        Grid.SetColumn(_restoreButton, 1);
        buttons.Children.Add(_restoreButton);

        _confirmText = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap };
        _confirmRestoreButton = new Button
        {
            Height = 44,
            Padding = new Thickness(20, 0, 20, 0),
            FontSize = 16,
            Content = "Restore",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        _confirmRestoreButton.Click += OnConfirmRestore;

        _cancelRestoreButton = new Button
        {
            Height = 44,
            Padding = new Thickness(20, 0, 20, 0),
            FontSize = 16,
            Content = "Cancel",
        };
        _cancelRestoreButton.Click += (_, _) => ClearPendingRestore();

        _confirmPanel = new StackPanel
        {
            Spacing = 12,
            Padding = new Thickness(16),
            Visibility = Visibility.Collapsed,
            Children =
            {
                _confirmText,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children = { _confirmRestoreButton, _cancelRestoreButton },
                },
            },
        };

        var confirmCard = new Border
        {
            Background = Shell.DialogCard("CardBrush"),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = _confirmPanel,
        };

        Content = new StackPanel
        {
            Width = 460,
            Spacing = 16,
            Children = { description, buttons, _busy, confirmCard, _status },
        };
        DialogUi.ForTouch(this);
    }

    private async void OnSaveBackup(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        ClearPendingRestore();
        SetBusy(true);
        try
        {
            // WinRT FileSavePicker requires the main window handle.
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"Lumen-backup-{DateTime.Now:yyyy-MM-dd}",
            };
            picker.FileTypeChoices.Add("Lumen backup", [".lumenbackup"]);
            if (!InitializePicker(picker))
            {
                ShowStatus(InfoBarSeverity.Error, "Couldn't open file picker");
                return;
            }

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var result = await _app.ExportBackupAsync(file.Path, AppInfo.Version);
            ShowStatus(result.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Error, result.Message);
        }
        catch (Exception ex)
        {
            Log.Warning("Backup", "Could not save backup", ex);
            ShowStatus(InfoBarSeverity.Error, "Couldn't save backup");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnPickRestore(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        ClearPendingRestore();
        SetBusy(true);
        try
        {
            if (await PickBackupAsync() is not { } path) return;

            var (preview, error) = await _app.InspectBackupAsync(path);
            if (error is not null || preview is null)
            {
                ShowStatus(InfoBarSeverity.Error, error ?? "Couldn't read backup");
                return;
            }

            _pendingRestorePath = path;
            _confirmText.Text = preview.ThemeCount > 0
                ? $"{preview.Summary}. This will replace your current settings and any matching themes."
                : $"{preview.Summary}. This will replace your current settings.";
            _confirmPanel.Visibility = Visibility.Visible;
            _status.IsOpen = false;
        }
        catch (Exception ex)
        {
            Log.Warning("Backup", "Could not open backup", ex);
            ShowStatus(InfoBarSeverity.Error, "Couldn't open backup");
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Null when nothing was picked.</summary>
    internal static async Task<string?> PickBackupAsync()
    {
        // WinRT FileOpenPicker requires the main window handle.
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };
        picker.FileTypeFilter.Add(".lumenbackup");
        if (!InitializePicker(picker)) return null;
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async void OnConfirmRestore(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _pendingRestorePath is not { } path) return;
        SetBusy(true);
        try
        {
            var result = await _app.RestoreBackupAsync(path);
            ClearPendingRestore();
            ShowStatus(result.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Error, result.Message);
        }
        catch (Exception ex)
        {
            Log.Warning("Backup", "Could not restore backup", ex);
            ShowStatus(InfoBarSeverity.Error, "Couldn't restore backup");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ClearPendingRestore()
    {
        _pendingRestorePath = null;
        _confirmPanel.Visibility = Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        _saveButton.IsEnabled = !busy;
        _restoreButton.IsEnabled = !busy;
        _confirmRestoreButton.IsEnabled = !busy;
        _cancelRestoreButton.IsEnabled = !busy;
        _busy.IsActive = busy;
        _busy.Visibility = Ui.Show(busy);
    }

    private void ShowStatus(InfoBarSeverity severity, string message)
    {
        _status.Severity = severity;
        _status.Message = message;
        _status.IsOpen = true;
    }

    private static bool InitializePicker(object picker)
    {
        if (App.MainWindow is not { } window) return false;
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        return true;
    }
}
