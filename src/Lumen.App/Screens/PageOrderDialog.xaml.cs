using System.Collections.ObjectModel;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>The pages in a native list that can be dragged into order.</summary>
public sealed partial class PageOrderDialog : ContentDialog
{
    public PageOrderDialog(IReadOnlyList<PageChoice> pages)
    {
        Pages = new(pages);
        InitializeComponent();
    }

    public ObservableCollection<PageChoice> Pages { get; }
}
