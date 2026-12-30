using Lumen.Presentation.Lights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>What a press and hold opens, inside a native Flyout.</summary>
public sealed partial class LightPanel : UserControl
{
    private TileViewModel? _tile;

    public LightPanel() => InitializeComponent();

    public event EventHandler? CloseRequested;

    public TileViewModel? Tile
    {
        get => _tile;
        set
        {
            _tile = null;
            PartsBar.Items.Clear();
            _tile = value;
            PartsArea.Visibility = Ui.Show(value is { IsGroup: true });
            if (value is { IsGroup: true })
            {
                foreach (var part in value.Parts) PartsBar.Items.Add(new SelectorBarItem { Text = part.Name });
                PartsBar.SelectedItem = PartsBar.Items[0];
                PartsArea.ChangeView(0, null, null, true);
            }
            Colours.Controls = value?.Part.Controls;
            Bindings.Update();
        }
    }

    private void OnPart(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_tile is not { IsGroup: true } || sender.SelectedItem is null) return;
        var index = sender.Items.IndexOf(sender.SelectedItem);
        if (index < 0) return;
        _tile.Part = _tile.Parts[index];
        Colours.Controls = _tile.Part.Controls;
        sender.SelectedItem.StartBringIntoView();
    }

    private void OnPower(object sender, RoutedEventArgs e) => _tile?.Part.Controls.TogglePower();
    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
