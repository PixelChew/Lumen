using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class SetupTests
{
    private const string Email = "name@example.com";
    private const string Password = "not-a-password";

    private static async Task<TestApp> NewAsync(int bulbs, bool signedIn = true)
    {
        var t = new TestApp();
        t.Bulbs.SignedIn = signedIn;
        for (var i = 0; i < bulbs; i++) t.Bulbs.Add($"b{i:00}");
        await t.StartAsync();
        return t;
    }

    private static async Task<SetupViewModel> ChooseAsync(TestApp t)
    {
        var setup = t.App.Setup!;
        setup.Begin();
        await t.Ui.UntilAsync(() => setup.Step == SetupStep.Choose);
        return setup;
    }

    private static async Task<SetupViewModel> GroupStepAsync(TestApp t)
    {
        var setup = await ChooseAsync(t);
        setup.Next();
        return setup;
    }

    private static void GroupUp(SetupViewModel setup, params int[] at)
    {
        foreach (var i in at) setup.Groups[i].IsTicked = true;
        setup.Group();
    }

    [Fact]
    public async Task WithNoSavedLightsItOpensOnWelcome()
    {
        await using var t = await NewAsync(2);
        Assert.Equal((SetupReason.First, SetupStep.Welcome), (t.App.Setup!.Reason, t.App.Setup.Step));
        Assert.False(t.App.IsMainShown);
        await using var signedOut = await NewAsync(2, signedIn: false);
        Assert.Equal(SetupStep.Welcome, signedOut.App.Setup!.Step);
        signedOut.App.Setup.Begin();
        Assert.Equal(SetupStep.SignIn, signedOut.App.Setup.Step);
    }

    [Fact]
    public async Task SavedLightsButSignedOutOpensOnSignIn()
    {
        var t = new TestApp();
        t.Bulbs.SignedIn = false;
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Light", ["b00"])] });
        await using var _ = await t.StartAsync();
        Assert.Equal((SetupReason.SignInAgain, SetupStep.SignIn), (t.App.Setup!.Reason, t.App.Setup.Step));
    }

    [Fact]
    public async Task SavedLightsAndSignedInNeedsNoSetup()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        Assert.Null(t.App.Setup);
        Assert.True(t.App.IsMainShown);
    }

    [Theory]
    [InlineData("", Password)]
    [InlineData("   ", Password)]
    [InlineData(Email, "")]
    public async Task EmptyDetailsAreRefusedWithoutCallingTheAccount(string email, string password)
    {
        await using var t = await NewAsync(1, signedIn: false);
        t.App.Setup!.Begin();
        await t.App.Setup.SignInAsync(email, password, "");
        t.Ui.Run();
        Assert.Equal("Enter your email and password", t.App.Setup.Problem);
        Assert.Empty(t.Bulbs.SignIns);
        Assert.False(t.App.Setup.IsBusy);
    }

    [Theory]
    [InlineData(SignInResult.WrongDetails, "That email or password did not work", false)]
    [InlineData(SignInResult.CodeNeeded, "Enter the code from your sign-in app", true)]
    [InlineData(SignInResult.WrongCode, "That code did not work", true)]
    [InlineData(SignInResult.NoConnection, "Could not connect. Try again in a few minutes", false)]
    public async Task EachSignInResultSaysWhatHappened(SignInResult answer, string problem, bool needsCode)
    {
        await using var t = await NewAsync(1, signedIn: false);
        var setup = t.App.Setup!;
        setup.Begin();
        t.Bulbs.Answer = answer;
        await setup.SignInAsync(Email, Password, "");
        t.Ui.Run();
        Assert.Equal((SetupStep.SignIn, problem, needsCode, false), (setup.Step, setup.Problem, setup.NeedsCode, setup.IsBusy));
    }

    [Fact]
    public async Task ACodeIsAskedForThenSent()
    {
        await using var t = await NewAsync(1, signedIn: false);
        var setup = t.App.Setup!;
        setup.Begin();
        t.Bulbs.Answer = SignInResult.CodeNeeded;
        await setup.SignInAsync($" {Email} ", Password, "");
        t.Ui.Run();
        await setup.SignInAsync(Email, Password, " ");
        Assert.Single(t.Bulbs.SignIns);
        t.Bulbs.Answer = SignInResult.Success;
        await setup.SignInAsync(Email, Password, " 000000 ");
        await t.Ui.UntilAsync(() => setup.Step == SetupStep.Choose);
        Assert.Equal([(Email, null), (Email, "000000")], t.Bulbs.SignIns);
        Assert.False(setup.NeedsCode);
    }

    [Fact]
    public async Task NoBulbsShowsNoLightsUntilOneAppears()
    {
        await using var t = await NewAsync(0);
        var setup = t.App.Setup!;
        setup.Begin();
        await t.Ui.UntilAsync(() => setup.Step == SetupStep.NoLights);
        setup.TryAgain();
        t.Ui.Run();
        Assert.Equal(SetupStep.NoLights, setup.Step);
        t.Bulbs.Add("b00");
        setup.TryAgain();
        await t.Ui.UntilAsync(() => setup.Step == SetupStep.Choose);
        Assert.Equal(["b00"], setup.Bulbs.Select(b => b.Id));
    }

    [Fact]
    public async Task ChoosingNeedsAtLeastOneTick()
    {
        await using var t = await NewAsync(2);
        var setup = await ChooseAsync(t);
        Assert.All(setup.Bulbs, b => Assert.True(b.IsChosen));
        foreach (var bulb in setup.Bulbs) bulb.IsChosen = false;
        Assert.False(setup.CanGoNext);
        setup.Next();
        Assert.Equal(SetupStep.Choose, setup.Step);
        setup.Bulbs[1].IsChosen = true;
        Assert.True(setup.CanGoNext);
        setup.Next();
        Assert.Equal(["b01"], setup.Groups.SelectMany(g => g.BulbIds));
    }

    [Fact]
    public async Task GroupingJoinsInTheFirstOnesPlaceAndUngroupingSplits()
    {
        await using var t = await NewAsync(4);
        var setup = await GroupStepAsync(t);
        setup.Groups[1].IsTicked = true;
        Assert.False(setup.CanGroup);
        setup.Group();
        Assert.Equal(4, setup.Groups.Count);
        setup.Groups[3].IsTicked = true;
        Assert.Equal((true, "Group (2)"), (setup.CanGroup, setup.GroupText));
        setup.Group();
        Assert.Equal(["Bulb b00", "Group 1", "Bulb b02"], setup.Groups.Select(g => g.Name));
        Assert.Equal(["b01", "b03"], setup.Groups[1].BulbIds);
        Assert.Equal("2 lights", setup.Groups[1].CountText);
        Assert.False(setup.CanGroup);
        setup.Groups[1].Ungroup();
        Assert.Equal(["b00", "b01", "b03", "b02"], setup.Groups.SelectMany(g => g.BulbIds));
        Assert.All(setup.Groups, g => Assert.False(g.IsGroup));
    }

    [Fact]
    public async Task NamesAndGroupsSurviveBackAndNext()
    {
        await using var t = await NewAsync(3);
        var setup = await ChooseAsync(t);
        setup.Bulbs[0].Name = "Desk";
        setup.Next();
        GroupUp(setup, 1, 2);
        setup.Groups[1].Name = "Ceiling";
        setup.Back();
        Assert.Equal("Desk", setup.Bulbs[0].Name);
        setup.Next();
        Assert.Equal(["Desk", "Ceiling"], setup.Groups.Select(g => g.Name));
        Assert.Equal(["b01", "b02"], setup.Groups[1].BulbIds);
    }

    [Fact]
    public async Task ALightRenamedOnGroupBulbsSurvivesBackAndNext()
    {
        await using var t = await NewAsync(2);
        var setup = await GroupStepAsync(t);
        setup.Groups[0].Name = "Reading lamp";
        setup.Back();
        setup.Next();
        Assert.Equal("Reading lamp", setup.Groups[0].Name);
    }

    [Fact]
    public async Task NothingIsSavedUntilTheLastStepThenTheTourStarts()
    {
        await using var t = await NewAsync(3);
        var setup = await ChooseAsync(t);
        setup.Bulbs[0].Name = "Desk";
        setup.Next();
        GroupUp(setup, 1, 2);
        setup.Next();
        Assert.Equal(SetupStep.Weather, setup.Step);
        setup.Choose(new Place("Newcastle", "Australia", -32.9, 151.8));
        Assert.Equal(0, t.Settings.Saves);
        setup.FinishWeather(setup.PlaceText);
        var saved = t.Settings.Saved;
        Assert.Equal(["Desk", "Group 1"], saved.Lights.Select(l => l.Name));
        Assert.Equal(["b01", "b02"], saved.Lights[1].BulbIds);
        Assert.Equal(["b00", "b01", "b02"], saved.BulbNames.Keys.Order());
        Assert.Equal("Desk", saved.BulbNames["b00"]);
        Assert.Equal(("Newcastle", -32.9, 151.8), (saved.PlaceName, saved.Latitude, saved.Longitude));
        Assert.Null(t.App.Setup);
        Assert.Equal((1, "Home"), (t.App.Tour!.Number, t.App.Screen.Title));
        Assert.Equal(2, t.Tiles.Count());
    }

    [Fact]
    public async Task ThereIsNoLimitOnLightsOrGroupSize()
    {
        await using var t = await NewAsync(60);
        var setup = await GroupStepAsync(t);
        GroupUp(setup, [.. Enumerable.Range(0, 40)]);
        Assert.Equal(21, setup.Groups.Count);
        setup.Next();
        setup.FinishWeather("");
        Assert.Equal(40, t.Settings.Saved.Lights[0].BulbIds.Count);
        Assert.Equal(21, t.Tiles.Count());
    }

    [Fact]
    public async Task ATownTypedButNotPickedUsesTheBestMatch()
    {
        await using var t = await NewAsync(1);
        var setup = await GroupStepAsync(t);
        setup.Next();
        setup.FinishWeather("Newc");
        Assert.Equal("Pick a town from the list", setup.Problem);
        await setup.SearchAsync("Newc");
        await t.Ui.UntilAsync(() => setup.Places.Count == 1);
        setup.FinishWeather("Newc");
        Assert.Equal("Newcastle", t.Settings.Saved.PlaceName);
    }

    [Fact]
    public async Task TheBoxReportingTheChosenTownDoesNotUndoTheChoice()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.ChangePlace();
        var setup = t.App.Setup!;
        setup.Choose(new Place("London", "Ontario, Canada", 42.98, -81.25));
        Assert.Equal("Using London, Ontario, Canada", setup.PlaceNote);
        await setup.SearchAsync("London");
        setup.FinishWeather("London");
        Assert.Equal(42.98, t.Settings.Saved.Latitude);
    }

    [Fact]
    public async Task ThisDevicesPlaceIsSaidAndNotTypedIntoTheTownBox()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.ChangePlace();
        var setup = t.App.Setup!;
        t.Places.Here = new Place(SetupViewModel.MyLocation, "", -42.9, 147.3);
        await setup.FindMeAsync();
        t.Ui.Run();
        Assert.Equal(("", "Using this device's location. Its name could not be found"), (setup.PlaceText, setup.PlaceNote));
        setup.FinishWeather("");
        Assert.Equal(-42.9, t.Settings.Saved.Latitude);
    }

    [Fact]
    public async Task FindMeUsesTheDevicesPlaceOrSaysWhyNot()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.ChangePlace();
        var setup = t.App.Setup!;
        await setup.FindMeAsync();
        t.Ui.Run();
        Assert.Equal("Windows did not give a location. Type a town", setup.Problem);
        t.Places.Here = new Place("Hobart", "Australia", -42.9, 147.3);
        await setup.FindMeAsync();
        t.Ui.Run();
        Assert.Equal(("Hobart", ""), (setup.PlaceText, setup.Problem));
        setup.FinishWeather(setup.PlaceText);
        Assert.Equal("Hobart", t.App.PlaceText);
        Assert.Null(t.App.Tour);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BackOnTheFirstPageFromSettingsChangesNothing(bool lights)
    {
        await using var t = await TestApp.WithLightsAsync(2);
        t.App.OpenSettings();
        var before = t.Settings.Saved;
        if (lights) t.App.ChangeLights();
        else t.App.ChangePlace();
        var setup = t.App.Setup!;
        t.Ui.Run();
        setup.Back();
        Assert.Null(t.App.Setup);
        Assert.True(t.App.IsSettingsOpen);
        Assert.Equal(0, t.Settings.Saves);
        Assert.Same(before, t.Settings.Saved);
        Assert.Null(t.App.Tour);
    }

    [Fact]
    public async Task ChangingLightsFromSettingsKeepsNamesAndGroups()
    {
        var t = new TestApp();
        foreach (var id in new[] { "a", "b", "c" }) t.Bulbs.Add(id);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("g", "Ceiling", ["a", "b"])] });
        await using var _ = await t.StartAsync();
        t.App.ChangeLights();
        var setup = t.App.Setup!;
        await t.Ui.UntilAsync(() => setup.Bulbs.Count == 3);
        Assert.Equal(["a", "b"], setup.Bulbs.Where(x => x.IsChosen).Select(x => x.Id));
        setup.Next();
        Assert.Equal("Done", setup.NextText);
        setup.Next();
        Assert.Null(t.App.Setup);
        Assert.Equal("Ceiling", Assert.Single(t.Settings.Saved.Lights).Name);
    }

    [Fact]
    public async Task SigningInToTheSameAccountGoesStraightBack()
    {
        var t = new TestApp();
        t.Bulbs.SignedIn = false;
        t.Bulbs.Add("b00");
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Light", ["b00"])] });
        await using var _ = await t.StartAsync();
        await t.App.Setup!.SignInAsync(Email, Password, "");
        await t.Ui.UntilAsync(() => t.App.Setup is null);
        Assert.Equal(AppState.Ready, t.App.State);
        Assert.Equal(0, t.Settings.Saves);
        Assert.Null(t.App.Tour);
    }

    [Fact]
    public async Task ADifferentAccountGoesToChooseLights()
    {
        var t = new TestApp();
        t.Bulbs.SignedIn = false;
        t.Bulbs.Add("new");
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Light", ["old"])] });
        await using var _ = await t.StartAsync();
        var setup = t.App.Setup!;
        await setup.SignInAsync(Email, Password, "");
        await t.Ui.UntilAsync(() => setup.Step == SetupStep.Choose);
        Assert.True(Assert.Single(setup.Bulbs).IsChosen);
        setup.Next();
        setup.Next();
        setup.FinishWeather("");
        Assert.Equal(["new"], t.Settings.Saved.Lights.SelectMany(l => l.BulbIds));
    }
}
