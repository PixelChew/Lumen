using System.Collections.ObjectModel;
using System.Globalization;
using Lumen.Core;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Lumen.App.Screens;

/// <summary>One line of the activity log as it is shown.</summary>
public sealed class LogRow(string time, string area, string message, Brush brush)
{
    public string Time { get; } = time;
    public string Area { get; } = area;
    public string Message { get; } = message;
    public Brush Brush { get; } = brush;
}

/// <summary>The newest entries of the activity log, newest first.</summary>
public sealed partial class LogDialog : ContentDialog
{
    private const int Shown = 2000;
    private readonly ILogReader _log;
    private readonly DispatcherQueueTimer _refresh;
    private ObservableCollection<LogRow> _rows = [];
    private LogEntry? _newest;
    private int _asked;

    public LogDialog(ILogReader log)
    {
        _log = log;
        InitializeComponent();
        // New lines appear while the log is open.
        _refresh = DispatcherQueue.CreateTimer();
        _refresh.Interval = TimeSpan.FromSeconds(2);
        _refresh.Tick += async (_, _) => await AddNewAsync();
        Opened += (_, _) => _refresh.Start();
        Closed += (_, _) => _refresh.Stop();
    }

    /// <summary>Only adds what is new, so a list that was scrolled stays where it is.</summary>
    private async Task AddNewAsync()
    {
        var asked = _asked;
        var entries = await _log.ReadAsync(Shown, Filter.SelectedItem == Problems);
        if (asked != _asked || entries.Count == 0) return;
        var added = entries.TakeWhile(x => x != _newest).ToList();
        if (added.Count == 0) return;
        _newest = entries[0];
        for (var i = added.Count - 1; i >= 0; i--) _rows.Insert(0, Row(added[i]));
        while (_rows.Count > Shown) _rows.RemoveAt(_rows.Count - 1);
        Empty.Visibility = Visibility.Collapsed;
    }

    /// <summary>Also raised for the first choice as the dialog opens.</summary>
    private async void OnFilter(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => await ShowAsync(sender.SelectedItem == Problems);

    private async Task ShowAsync(bool problemsOnly)
    {
        var mine = ++_asked;
        var entries = await _log.ReadAsync(Shown, problemsOnly);
        // A later choice of filter wins.
        if (mine != _asked) return;
        _newest = entries.Count > 0 ? entries[0] : null;
        Rows.ItemsSource = _rows = new(entries.Select(Row));
        Empty.Text = problemsOnly ? "No problems" : "Nothing logged yet";
        Empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static LogRow Row(LogEntry x)
    {
        var plain = new SolidColorBrush(Colors.White);
        var warning = (Brush)Application.Current.Resources["WarningTextBrush"];
        var error = new SolidColorBrush(Color.FromArgb(255, 0xFF, 0x99, 0xA4));
        return new LogRow(
            x.Time.ToString(x.Time.Date == DateTime.Today ? "h:mm:ss tt" : "d MMM h:mm tt", CultureInfo.InvariantCulture).Replace("AM", "am", StringComparison.Ordinal).Replace("PM", "pm", StringComparison.Ordinal),
            x.Area, x.Message,
            x.Level switch { LogLevel.Error => error, LogLevel.Warning => warning, _ => plain });
    }

    /// <summary>Opens the folder in File Explorer and leaves the log open.</summary>
    private async void OnOpenFolder(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        try { await Windows.System.Launcher.LaunchFolderPathAsync(_log.Folder); }
        catch (Exception e) { Log.Warning("App", "Could not open the log folder", e); }
    }
}
