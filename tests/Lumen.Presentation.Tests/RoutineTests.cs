using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class RoutineTests
{
    private static LightState White(bool isOn, int brightness) => new(isOn, brightness, LightMode.White, 255, 255, 255, 25);

    private static async Task<TestApp> WithRoutineAsync(params (string Bulb, LightState Look)[] looks)
    {
        var test = new TestApp();
        for (var i = 0; i < 3; i++) test.Bulbs.Add($"b{i}");
        test.Settings = new FakeSettings(new Settings
        {
            Lights = [.. Enumerable.Range(0, 3).Select(i => new Light($"l{i}", $"Light {i}", [$"b{i}"]))],
            Routines = [new Routine("r", "Movie", "Movie", looks.ToDictionary(l => l.Bulb, l => l.Look))],
        });
        return await test.StartAsync();
    }

    private static RoutineViewModel Movie(TestApp t) => t.App.Routines.Items[0];

    [Fact]
    public async Task OneTapSetsEveryLightInTheRoutineAndLeavesTheRest()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)), ("b1", White(false, 80)));
        t.App.RunRoutine(Movie(t));
        await t.SettledAsync(2);
        var sent = t.Bulbs.Sent.ToDictionary(s => s.Id, s => s.Change);
        Assert.Equal(["b0", "b1"], sent.Keys.Order());
        Assert.Equal(new LightChange { IsOn = true, Brightness = 30, Warmth = 25 }, sent["b0"]);
        // A light turned off is told nothing else, so nothing wakes it.
        Assert.Equal(new LightChange { IsOn = false }, sent["b1"]);
    }

    [Fact]
    public async Task BrightnessGoesInStepsOfTen()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 65)), ("b1", White(true, 1)));
        t.App.RunRoutine(Movie(t));
        await t.SettledAsync(2);
        Assert.Equal([10, 70], t.Bulbs.Sent.Select(s => s.Change.Brightness!.Value).Order());
    }

    [Fact]
    public async Task OneUndoPutsEveryLightBack()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)), ("b1", White(false, 80)));
        t.App.RunRoutine(Movie(t));
        await t.Ui.UntilAsync(() => t.Tile("l0").Status == "30%" && t.Tile("l1").Status == "Off");
        t.App.Undo();
        await t.Ui.UntilAsync(() => t.Tile("l0").Status == "50%" && t.Tile("l1").Status == "50%");
        Assert.False(t.App.CanUndo);
    }

    [Fact]
    public async Task ABulbThatIsAwayDoesNotHoldUpTheRest()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)), ("b1", White(true, 40)), ("gone", White(true, 40)));
        t.Bulbs.Report(new BulbStatus("b0", false, null));
        t.Ui.Run();
        t.App.RunRoutine(Movie(t));
        await t.Ui.UntilAsync(() => t.Tile("l1").Status == "40%");
        // A bulb that is no longer set up is never sent to.
        Assert.DoesNotContain(t.Bulbs.Sent, s => s.Id == "gone");
        Assert.False(Movie(t).HasProblem);
    }

    [Fact]
    public async Task ANewRoutineKeepsHowTheLightsLookNow()
    {
        await using var t = await TestApp.WithLightsAsync(3);
        var page = t.App.Routines;
        Assert.True(page.IsEmpty);
        var editor = t.App.EditRoutine(Assert.Single(page.Items));
        Assert.False(editor.CanSave);
        editor.Name = "  Reading ";
        editor.Icon = RoutineIcon.Named("Reading");
        editor.Lights[2].IsIncluded = false;
        Assert.True(editor.CanSave);
        t.App.SaveRoutine(editor);
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);

        var saved = Assert.Single(t.Settings.Saved.Routines);
        Assert.Equal(("Reading", "Reading"), (saved.Name, saved.Icon));
        Assert.Equal(["b00", "b01"], saved.Bulbs.Keys.Order());
        Assert.Equal(["Reading", "New routine"], page.Items.Select(i => i.Name));
        Assert.Equal("2 lights", page.Items[0].Status);
        Assert.False(page.IsEmpty);
    }

    [Fact]
    public async Task ARoutineCanBeChanged()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)));
        var editor = t.App.EditRoutine(Movie(t));
        Assert.Equal([true, false, false], editor.Lights.Select(l => l.IsIncluded));
        Assert.Equal("30%", editor.Lights[0].Text);
        editor.Lights[1].IsIncluded = true;
        editor.Name = "Film";
        t.App.SaveRoutine(editor);
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);

        var saved = Assert.Single(t.Settings.Saved.Routines);
        Assert.Equal("Film", saved.Name);
        // What was saved stays, and a light just added takes how it looks now.
        Assert.Equal((30, 50), (saved.Bulbs["b0"].Brightness, saved.Bulbs["b1"].Brightness));
    }

    [Fact]
    public async Task ColourWhiteAndBrightnessAreSavedAndSent()
    {
        await using var t = await TestApp.WithLightsAsync(3);
        var editor = t.App.EditRoutine(t.App.Routines.Items[0]);
        editor.Name = "Evening";
        var (first, second, third) = (editor.Lights[0].Controls, editor.Lights[1].Controls, editor.Lights[2].Controls);
        first.ModeIndex = 0;
        first.Pick(first.Swatches[4]);
        first.Level = 34;
        second.ModeIndex = 1;
        // A routine keeps a fixed white, so Daylight is not there.
        Assert.Equal(5, second.Swatches.Count);
        second.Pick(second.Swatches[1]);
        second.Level = 80;
        third.TogglePower();
        Assert.Equal(["30%", "80%", "Off"], editor.Lights.Select(l => l.Text));
        Assert.True(first.Swatches[4].IsSelected);
        Assert.Empty(t.Bulbs.Sent);

        t.App.SaveRoutine(editor);
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);
        Assert.Empty(t.Bulbs.Sent);
        t.App.RunRoutine(t.App.Routines.Items[0]);
        await t.SettledAsync(3);
        var sent = t.Bulbs.Sent.ToDictionary(s => s.Id, s => s.Change);
        Assert.Equal(new LightChange { IsOn = true, Brightness = 30, Colour = (0x2B, 0x55, 0xFF) }, sent["b00"]);
        Assert.Equal(new LightChange { IsOn = true, Brightness = 80, Warmth = 25 }, sent["b01"]);
        Assert.Equal(new LightChange { IsOn = false }, sent["b02"]);
    }

    [Fact]
    public async Task TheEditorCanTakeHowTheLightsLookNow()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)));
        var editor = t.App.EditRoutine(Movie(t));
        editor.Lights[0].Controls.Level = 90;
        editor.UseNow();
        Assert.Equal("50%", editor.Lights[0].Text);
        Assert.Equal(50, editor.Lights[0].Controls.Level);
    }

    [Fact]
    public async Task ChangingALightPutsItInTheRoutineAndCancelChangesNothing()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)));
        var editor = t.App.EditRoutine(Movie(t));
        editor.Lights[2].Controls.Level = 70;
        editor.Lights[0].Controls.Level = 0;
        Assert.True(editor.Lights[2].IsIncluded);
        Assert.Equal(White(true, 30), Movie(t).Routine!.Bulbs["b0"]);
        Assert.Equal("30%", t.App.EditRoutine(Movie(t)).Lights[0].Text);
        Assert.Empty(t.Bulbs.Sent);
    }

    [Fact]
    public async Task ALightSavedWithNoColourTurnsOnWhite()
    {
        await using var t = await WithRoutineAsync(("b0", new LightState(false, 50, LightMode.Colour, 0, 0, 0, 0)));
        var editor = t.App.EditRoutine(Movie(t));
        editor.Lights[0].Controls.TogglePower();
        Assert.Equal("50%", editor.Lights[0].Text);
        t.App.SaveRoutine(editor);
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);
        Assert.Equal(LightMode.White, Movie(t).Routine!.Bulbs["b0"].Mode);
    }

    [Fact]
    public async Task ARoutineCanBeDeleted()
    {
        await using var t = await WithRoutineAsync(("b0", White(true, 30)));
        t.App.DeleteRoutine("r");
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);
        Assert.Empty(t.Settings.Saved.Routines);
        Assert.True(Assert.Single(t.App.Routines.Items).IsNew);
    }

    [Fact]
    public void ASavedPageOrderGetsRoutinesAfterHome() =>
        Assert.Equal([AppPage.Weather, AppPage.Home, AppPage.Routines, AppPage.System, AppPage.Music, AppPage.Movies],
            PageOrder.From(["Weather", "Home", "System", "Music"]));
}
