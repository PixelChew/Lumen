using Lumen.Core;

namespace Lumen.App;

/// <summary>Setup helpers called straight from compiled bindings.</summary>
public static class SetupUi
{
    public static Microsoft.UI.Xaml.Visibility HasText(string text) => Ui.Show(text.Length > 0);
    public static bool? Tick(bool value) => value;
    public static List<Place> Places(IReadOnlyList<Place> items) => new(items);
}
