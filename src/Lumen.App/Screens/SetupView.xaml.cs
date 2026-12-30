using System.ComponentModel;
using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace Lumen.App.Screens;

/// <summary>First-time setup, and the same pages again when settings needs one.</summary>
public sealed partial class SetupView : UserControl
{
    private bool _isFilling;

    public SetupView(SetupViewModel setup)
    {
        Setup = setup;
        InitializeComponent();
        Rgb[] five = [new(0xFF, 0xA7, 0x57), new(0xFF, 0x8A, 0x2A), new(0xFF, 0xD6, 0xAE), new(0x12, 0xC9, 0xA8), new(0x2B, 0x55, 0xFF)];
        foreach (var colour in five)
        {
            var disc = new Grid { Width = 64, Height = 64 };
            disc.Children.Add(new Ellipse { Fill = Ui.Brush(colour) });
            disc.Children.Add(new FontIcon { Glyph = "\uEA80", FontSize = 27, Foreground = Ui.Glyph(colour) });
            Bulbs5.Children.Add(disc);
        }
        ShowTown();
        setup.PropertyChanged += OnSetup;
        Unloaded += (_, _) => setup.PropertyChanged -= OnSetup;
    }

    public SetupViewModel Setup { get; }

    public Visibility Is(SetupStep step, string name) => Ui.Show(step.ToString() == name);
    public Visibility IsNot(SetupStep step, string name) => Ui.Show(step.ToString() != name);
    public Visibility HasText(string text) => Ui.Show(text.Length > 0);

    private void OnSetup(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SetupViewModel.PlaceText) or nameof(SetupViewModel.PlaceNote) && Setup.PlaceNote.Length > 0) ShowTown();
        // The password is not kept on screen once it has been used.
        if (e.PropertyName == nameof(SetupViewModel.Step) && Setup.Step != SetupStep.SignIn) (Password.Password, Code.Text) = ("", "");
    }

    private void ShowTown()
    {
        _isFilling = true;
        Town.Text = Setup.PlaceText;
        _isFilling = false;
    }

    private void OnSignIn(object sender, RoutedEventArgs e) => _ = Setup.SignInAsync(Email.Text, Password.Password, Code.Text);

    private void OnSignInKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _ = Setup.SignInAsync(Email.Text, Password.Password, Code.Text);
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await BackupDialog.PickBackupAsync() is { } path) await Setup.RestoreBackupAsync(path);
        }
        catch (Exception ex)
        {
            Log.Warning("Backup", "Could not open backup", ex);
        }
    }

    private void OnOtherAccount(object sender, RoutedEventArgs e) => _ = Setup.UseAnotherAccountAsync();
    private void OnFindMe(object sender, RoutedEventArgs e) => _ = Setup.FindMeAsync();

    private void OnTown(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!_isFilling && args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) _ = Setup.SearchAsync(sender.Text);
    }

    private void OnTownChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is not Place place) return;
        Setup.Choose(place);
        ShowTown();
    }

    private void OnWeatherDone(object sender, RoutedEventArgs e) => Setup.FinishWeather(Town.Text);
}
