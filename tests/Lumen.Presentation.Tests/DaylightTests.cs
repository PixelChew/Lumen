using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Tests;

public class DaylightTests
{
    // Sydney. The fake clock starts in UTC, so these set the offset themselves.
    private const double Latitude = -33.87, Longitude = 151.21;

    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 12, 29, hour, minute, 0, TimeSpan.FromHours(11));

    [Theory]
    [InlineData(3, 0, 0)]
    [InlineData(12, 0, 80)]
    [InlineData(17, 0, 80)]
    [InlineData(23, 0, 0)]
    public void ItIsCoolByDayAndWarmAtNight(int hour, int minute, int warmth) =>
        Assert.Equal(warmth, Daylight.Warmth(At(hour, minute), Latitude, Longitude));

    [Fact]
    public void TheSunIsWithinAFewMinutes()
    {
        var (rise, set) = Daylight.Sun(new DateTime(2026, 12, 29), Latitude, Longitude)!.Value;
        Assert.InRange((rise - At(5, 47)).TotalMinutes, -6, 6);
        Assert.InRange((set - At(20, 9)).TotalMinutes, -6, 6);
    }

    [Fact]
    public void ItChangesInTensAndOnlyAFewTimesADay()
    {
        var values = Enumerable.Range(0, 24 * 60).Select(m => Daylight.Warmth(At(0).AddMinutes(m), Latitude, Longitude)).ToList();
        Assert.All(values, v => Assert.Equal(0, v % 10));
        Assert.Equal(16, values.Zip(values.Skip(1)).Count(p => p.First != p.Second));
    }

    [Fact]
    public void WithNoPlaceItFollowsTheClock()
    {
        Assert.Equal(80, Daylight.Warmth(At(12), null, null));
        Assert.Equal(0, Daylight.Warmth(At(22), null, null));
    }

    [Fact]
    public void WhereTheSunDoesNotSetItFollowsTheClock() => Assert.Equal(0, Daylight.Warmth(At(23), 89, 0));

    // ---- Lights ----

    private static Swatch DaylightOf(LightControls controls)
    {
        controls.ModeIndex = 1;
        return controls.Swatches.Single(s => s.IsDaylight);
    }

    // The fake device is on UTC.
    private static Task<TestApp> NoonAsync(int count) => WithAsync(count, new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

    private static async Task<TestApp> WithAsync(int count, DateTimeOffset now)
    {
        var test = new TestApp();
        test.Time.Now = now.ToUniversalTime();
        for (var i = 0; i < count; i++) test.Bulbs.Add($"b{i:00}");
        test.Settings = new FakeSettings(new Settings { Lights = [.. Enumerable.Range(0, count).Select(i => new Light($"l{i:00}", $"Light {i}", [$"b{i:00}"]))] });
        return await test.StartAsync();
    }

    private static LightState State(TestApp t, string id) => t.Bulbs.Bulbs[id].State!;

    /// <summary>Moves the clock and lets everything that follows happen.</summary>
    private static async Task At(TestApp t, int hour)
    {
        t.Time.Now = new DateTimeOffset(2026, 12, 29, hour, 0, 0, TimeSpan.Zero);
        t.App.Tick();
        await Settle(t);
    }

    private static async Task Settle(TestApp t)
    {
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(20);
            t.Ui.Run();
        }
    }

    [Fact]
    public async Task NothingFollowsUntilDaylightIsPicked()
    {
        await using var t = await NoonAsync(2);
        await At(t, 23);
        Assert.Empty(t.Bulbs.Sent);
    }

    [Fact]
    public async Task PickingItSetsTheWhiteAndKeepsItUpToDate()
    {
        await using var t = await NoonAsync(2);
        // The fake place is the clock, in UTC: cool at noon and warm at night.
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        Assert.Equal((LightMode.White, 80), (State(t, "b00").Mode, State(t, "b00").Warmth));
        Assert.Equal(["b00", "b01"], t.Settings.Saved.Daylight);
        Assert.True(DaylightOf(t.App.Room).IsSelected);

        await At(t, 23);
        Assert.Equal(0, State(t, "b00").Warmth);
        Assert.Equal(0, State(t, "b01").Warmth);
        var sends = t.Bulbs.Sent.Count;
        await At(t, 23);
        Assert.Equal(sends, t.Bulbs.Sent.Count);
    }

    [Fact]
    public async Task AColourPickedByHandIsLeftAlone()
    {
        await using var t = await NoonAsync(2);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        var one = t.Tile("l00").Controls;
        one.ModeIndex = 0;
        one.Pick(one.Swatches[2]);
        await Settle(t);

        await At(t, 23);

        Assert.Equal(LightMode.Colour, State(t, "b00").Mode);
        Assert.Equal(0, State(t, "b01").Warmth);
        Assert.Equal(["b01"], t.Settings.Saved.Daylight);
    }

    [Fact]
    public async Task AWhiteSetInAnotherAppIsLeftAlone()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);

        t.Bulbs.Report(new BulbStatus("b00", true, State(t, "b00") with { Warmth = 30 }));
        await Settle(t);
        await At(t, 23);

        Assert.Equal(30, State(t, "b00").Warmth);
        Assert.Empty(t.Settings.Saved.Daylight);
    }

    [Fact]
    public async Task BrightnessAndPowerDoNotStopIt()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        var one = t.Tile("l00").Controls;
        one.Level = 30;
        await Settle(t);
        t.Bulbs.Report(new BulbStatus("b00", true, State(t, "b00") with { Brightness = 90 }));
        await Settle(t);

        await At(t, 23);

        Assert.Equal((0, 90), (State(t, "b00").Warmth, State(t, "b00").Brightness));
    }

    [Fact]
    public async Task ALightThatIsOffIsNotSentAnythingAndComesOnAtTheRightWhite()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        t.App.Tap(t.Tile("l00"));
        await Settle(t);
        var sends = t.Bulbs.Sent.Count;

        await At(t, 23);
        Assert.Equal(sends, t.Bulbs.Sent.Count);
        Assert.False(State(t, "b00").IsOn);

        t.App.Tap(t.Tile("l00"));
        await Settle(t);
        Assert.Equal(new LightChange { IsOn = true, Warmth = 0 }, t.Bulbs.Sent.Last().Change);
        Assert.Equal(sends + 1, t.Bulbs.Sent.Count);
    }

    [Fact]
    public async Task ALightTurnedOnElsewhereCatchesUp()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        t.Bulbs.Report(new BulbStatus("b00", true, State(t, "b00") with { IsOn = false }));
        await At(t, 23);
        Assert.False(State(t, "b00").IsOn);

        t.Bulbs.Report(new BulbStatus("b00", true, State(t, "b00") with { IsOn = true }));
        await Settle(t);

        Assert.Equal(0, State(t, "b00").Warmth);
    }

    [Fact]
    public async Task UndoingAHandPickGoesBackToDaylight()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        var one = t.Tile("l00").Controls;
        one.ModeIndex = 0;
        one.Pick(one.Swatches[2]);
        await Settle(t);

        t.App.Undo();
        await Settle(t);
        Assert.Equal((LightMode.White, 80), (State(t, "b00").Mode, State(t, "b00").Warmth));
        await At(t, 23);
        Assert.Equal(0, State(t, "b00").Warmth);

        t.App.Redo();
        await Settle(t);
        Assert.Equal(LightMode.Colour, State(t, "b00").Mode);
        Assert.Empty(t.Settings.Saved.Daylight);
    }

    [Fact]
    public async Task UndoingDaylightGivesTheOldColourBackAndStops()
    {
        await using var t = await NoonAsync(1);
        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);

        t.App.Undo();
        await Settle(t);
        await At(t, 23);

        Assert.Equal(LightMode.Colour, State(t, "b00").Mode);
        Assert.Empty(t.Settings.Saved.Daylight);
    }

    [Fact]
    public async Task TheChoiceIsStillThereAfterARestart()
    {
        var test = new TestApp();
        test.Time.Now = new DateTimeOffset(2026, 12, 29, 23, 0, 0, TimeSpan.Zero);
        test.Bulbs.Add("b00");
        test.Settings = new FakeSettings(new Settings { Lights = [new Light("l00", "Light", ["b00"])], Daylight = ["b00"] });
        await using var t = await test.StartAsync();
        await Settle(t);

        Assert.Equal((LightMode.White, 0), (State(t, "b00").Mode, State(t, "b00").Warmth));
    }

    [Fact]
    public async Task UndoingRoomDaylightAlsoDropsOffBulbs()
    {
        await using var t = await NoonAsync(2);
        // Turn the second light off while keeping its original colour.
        t.Tile("l01").Toggle();
        await Settle(t);
        Assert.False(State(t, "b01").IsOn);

        t.App.Room.Pick(DaylightOf(t.App.Room));
        await Settle(t);
        Assert.Equal(["b00", "b01"], t.Settings.Saved.Daylight);

        t.App.Undo();
        await Settle(t);
        Assert.Empty(t.Settings.Saved.Daylight);
        Assert.False(State(t, "b01").IsOn);

        // Turning the second light back on must not switch it to Daylight.
        t.Tile("l01").Toggle();
        await Settle(t);
        Assert.Equal(LightMode.Colour, State(t, "b01").Mode);
    }
}
