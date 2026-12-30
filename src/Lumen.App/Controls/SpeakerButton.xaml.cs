using System.ComponentModel;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Lumen.App.Controls;

/// <summary>Shows the speaker in use and opens the list of them.</summary>
public sealed partial class SpeakerButton : UserControl
{
    public SpeakerButton() => InitializeComponent();

    public MusicViewModel Music { get; } = Shell.Current!.Model.Music;

    private void OnOpen(object sender, RoutedEventArgs e) => ShowSpeakers(Music, Open);

    /// <summary>A native menu that fills in as speakers are found.</summary>
    public static void ShowSpeakers(MusicViewModel music, FrameworkElement at)
    {
        music.LookForSpeakers();
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        Fill();
        music.PropertyChanged += OnMusic;
        menu.Closed += (_, _) => music.PropertyChanged -= OnMusic;
        menu.ShowAt(at);

        void OnMusic(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MusicViewModel.Speakers)) Fill();
        }

        void Fill()
        {
            menu.Items.Clear();
            menu.Items.Add(new MenuFlyoutItem { Text = music.Speakers.Count == 0 ? "Looking for speakers" : "Play on", IsEnabled = false, MinWidth = 320 });
            foreach (var speaker in music.Speakers)
            {
                var item = new ToggleMenuFlyoutItem
                {
                    Text = speaker.Name, IsChecked = speaker.IsChosen, MinHeight = 48, FontSize = 16,
                    Icon = new FontIcon { Glyph = speaker.IsGroup ? "\uE8F4" : "\uE7F5" },
                };
                item.Click += (_, _) => music.Choose(speaker.Id);
                menu.Items.Add(item);
            }
        }
    }
}
