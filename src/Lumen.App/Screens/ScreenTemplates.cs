using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Picks the layout for each screen.</summary>
public sealed partial class ScreenTemplates : DataTemplateSelector
{
    public DataTemplate? Home { get; set; }
    public DataTemplate? Lights { get; set; }
    public DataTemplate? Routines { get; set; }
    public DataTemplate? Weather { get; set; }
    public DataTemplate? Music { get; set; }
    public DataTemplate? Movies { get; set; }
    public DataTemplate? System { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        HomeViewModel => Home,
        LightsViewModel => Lights,
        RoutinesViewModel => Routines,
        SystemScreenViewModel => System,
        MusicScreenViewModel => Music,
        MoviesScreenViewModel => Movies,
        _ => Weather,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
