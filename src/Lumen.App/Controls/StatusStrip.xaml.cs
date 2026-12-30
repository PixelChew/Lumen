using Lumen.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>The strip along the top with Wi-Fi, battery and the way to System.</summary>
public sealed partial class StatusStrip : UserControl
{
    private StatusViewModel? _status;

    public StatusStrip() => InitializeComponent();

    public event EventHandler? SystemRequested;
    public event EventHandler? NewsRequested;
    public event EventHandler? SuggestRequested;

    public void ShowNews(bool hasNews) => News.Visibility = Ui.Show(hasNews);

    public StatusViewModel? Status
    {
        get => _status;
        set
        {
            _status = value;
            Bindings.Update();
        }
    }

    private void OnSuggest(object sender, RoutedEventArgs e) => SuggestRequested?.Invoke(this, EventArgs.Empty);
    private void OnNews(object sender, RoutedEventArgs e) => NewsRequested?.Invoke(this, EventArgs.Empty);
    private void OnSystem(object sender, RoutedEventArgs e) => SystemRequested?.Invoke(this, EventArgs.Empty);
}
