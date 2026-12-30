using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

/// <summary>Routines that run by themselves. The fake clock starts on Monday 28 December 2026 at 9:12:30 pm.</summary>
public class ScheduleTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 21, 12, 30, TimeSpan.Zero);
    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    private static RoutineSchedule At(int hour, int minute, DateTime? last = null, params DayOfWeek[] days) =>
        new(new TimeOnly(hour, minute), days.Length > 0 ? days : EveryDay, IsOn: true) { Last = last ?? Start.DateTime };

    private static TestApp Make(RoutineSchedule schedule, params string[] bulbs)
    {
        if (bulbs.Length == 0) bulbs = ["b0"];
        var test = new TestApp();
        foreach (var id in bulbs) test.Bulbs.Add(id);
        var looks = bulbs.ToDictionary(id => id, _ => new LightState(true, 30, LightMode.White, 0, 0, 0, 25));
        test.Settings = new FakeSettings(new Settings
        {
            Lights = [.. bulbs.Select(id => new Light(id, id, [id]))],
            Routines = [new Routine("r", "Night", "Night", looks) { Schedule = schedule }],
        });
        return test;
    }

    private static async Task GoAsync(TestApp t, DateTimeOffset now)
    {
        t.Time.Now = now;
        t.App.Tick();
        // Long enough for anything sent by mistake to show up.
        await Task.Delay(30);
        t.Ui.Run();
    }

    private static DateTimeOffset Today(int hour, int minute, int second = 0) => new(2026, 12, 28, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public async Task RunsOnceWhenTheTimeComes()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        await GoAsync(t, Today(21, 13));
        Assert.Empty(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 14));
        Assert.Equal(new LightChange { IsOn = true, Brightness = 30, Warmth = 25 }, Assert.Single(t.Bulbs.Sent).Change);
        await GoAsync(t, Today(21, 14, 1));
        await GoAsync(t, Today(21, 15));
        // The clock is put back past the time.
        await GoAsync(t, Today(21, 10));
        await GoAsync(t, Today(21, 14));
        Assert.Single(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 14).AddDays(1));
        Assert.Equal(2, t.Bulbs.Sent.Count);
    }

    [Fact]
    public async Task OnlyRunsOnItsDays()
    {
        await using var t = await Make(At(21, 14, null, DayOfWeek.Tuesday)).StartAsync();
        await GoAsync(t, Today(21, 14));
        Assert.Empty(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 14).AddDays(1));
        Assert.Single(t.Bulbs.Sent);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(6, 0)]
    public async Task AfterSleepOnlyAFewMinutesLateStillRuns(int minutesLate, int runs)
    {
        await using var t = await Make(At(21, 30)).StartAsync();
        t.Time.Now = Today(21, 30).AddMinutes(minutesLate);
        t.App.Wake();
        await Task.Delay(30);
        t.Ui.Run();
        Assert.Equal(runs, t.Bulbs.Sent.Count);
        await t.Ui.UntilAsync(() => t.Settings.Saves > 0);
        // Dealt with either way.
        Assert.Equal(Today(21, 30).DateTime, t.Settings.Saved.Routines[0].Schedule!.Last);
    }

    [Theory]
    [InlineData(21, 10, 1)]
    [InlineData(20, 0, 0)]
    public async Task OpeningLumenLateRunsOnlyWhatWasJustMissed(int hour, int minute, int runs)
    {
        await using var t = await Make(At(hour, minute, Today(12, 0).DateTime)).StartAsync();
        await Task.Delay(30);
        t.Ui.Run();
        Assert.Equal(runs, t.Bulbs.Sent.Count);
    }

    [Fact]
    public async Task OpeningLumenAgainDoesNotRunItAgain()
    {
        await using var first = await Make(At(21, 14)).StartAsync();
        await GoAsync(first, Today(21, 14));
        await first.Ui.UntilAsync(() => first.Settings.Saves > 0);

        var second = Make(At(21, 14));
        second.Settings = first.Settings;
        second.Time.Now = Today(21, 15);
        await second.StartAsync();
        await using var _ = second;
        await GoAsync(second, Today(21, 16));
        Assert.Empty(second.Bulbs.Sent);
    }

    [Fact]
    public async Task SavingATimeThatHasPassedWaitsForTheNextOne()
    {
        await using var t = await Make(At(23, 0)).StartAsync();
        var editor = t.App.EditRoutine(t.App.Routines.Items[0]);
        editor.Time = new TimeOnly(21, 12);
        t.App.SaveRoutine(editor);
        await GoAsync(t, Today(21, 13));
        Assert.Empty(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 12).AddDays(1));
        Assert.Single(t.Bulbs.Sent);
    }

    [Fact]
    public async Task ARoutineSwitchedOffDoesNotRun()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        var editor = t.App.EditRoutine(t.App.Routines.Items[0]);
        editor.IsScheduled = false;
        t.App.SaveRoutine(editor);
        await GoAsync(t, Today(21, 14));
        Assert.Empty(t.Bulbs.Sent);
        Assert.Equal("", t.App.Routines.Items[0].Schedule);
        // The time is still there when it is switched back on.
        Assert.Equal(new TimeOnly(21, 14), t.App.EditRoutine(t.App.Routines.Items[0]).Time);
    }

    [Fact]
    public async Task WaitsForTheLightsToConnect()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        t.Bulbs.Connection(ConnectionStatus.Offline);
        t.Ui.Run();
        await GoAsync(t, Today(21, 14));
        Assert.Empty(t.Bulbs.Sent);
        t.Time.Now = Today(21, 16);
        t.Bulbs.Connection(ConnectionStatus.Connected);
        await t.SettledAsync(1);
        await GoAsync(t, Today(21, 17));
        Assert.Single(t.Bulbs.Sent);
    }

    [Fact]
    public async Task GivesUpWhenTheLightsStayAway()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        t.Bulbs.Connection(ConnectionStatus.Offline);
        t.Ui.Run();
        await GoAsync(t, Today(21, 14));
        await GoAsync(t, Today(21, 20));
        t.Bulbs.Connection(ConnectionStatus.Connected);
        t.Ui.Run();
        await GoAsync(t, Today(21, 21));
        Assert.Empty(t.Bulbs.Sent);
    }

    [Fact]
    public async Task ABulbThatDidNotAnswerIsTriedAgainForAFewMinutes()
    {
        await using var t = await Make(At(21, 14), "b0", "b1").StartAsync();
        var b1 = t.Bulbs.Bulbs["b1"];
        t.Bulbs.Bulbs["b1"] = b1 with { IsReachable = false };
        await GoAsync(t, Today(21, 14));
        await GoAsync(t, Today(21, 15));
        Assert.Equal(["b0", "b1", "b1"], t.Bulbs.Sent.Select(s => s.Id).Order());
        t.Bulbs.Bulbs["b1"] = b1;
        await GoAsync(t, Today(21, 16));
        await GoAsync(t, Today(21, 17));
        // It worked, so that was the last try.
        Assert.Equal(4, t.Bulbs.Sent.Count);
        Assert.Equal(30, t.Bulbs.Bulbs["b1"].State!.Brightness);
    }

    [Fact]
    public async Task ABulbThatNeverAnswersIsLeftAlone()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        t.Bulbs.Refuse = true;
        await GoAsync(t, Today(21, 14));
        await GoAsync(t, Today(21, 20));
        t.Bulbs.Refuse = false;
        await GoAsync(t, Today(21, 21));
        Assert.Single(t.Bulbs.Sent);
    }

    [Fact]
    public async Task ANewTimeZoneDoesNotBringTheSameTimeRoundTwice()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        await GoAsync(t, Today(21, 14));
        t.Time.Zone = TimeZoneInfo.CreateCustomTimeZone("West", TimeSpan.FromHours(-3), "West", "West");
        await GoAsync(t, Today(21, 14).AddHours(3));
        Assert.Single(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 14).AddHours(27));
        Assert.Equal(2, t.Bulbs.Sent.Count);
    }

    [Fact]
    public void DaylightSavingRunsATimeOnce()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        var schedule = At(2, 30, new DateTime(2026, 1, 1));
        TimeSpan? Late(DateTime utc) => Schedules.Due(schedule, TimeZoneInfo.ConvertTime(new DateTimeOffset(utc, TimeSpan.Zero), zone), zone)?.Late;

        // 5 April 2026: 2:30 comes twice, first at 15:30 UTC the day before.
        schedule = schedule with { Last = new DateTime(2026, 4, 4, 12, 0, 0) };
        Assert.Null(Late(new DateTime(2026, 4, 4, 15, 29, 0)));
        Assert.Equal(TimeSpan.Zero, Late(new DateTime(2026, 4, 4, 15, 30, 0)));
        schedule = schedule with { Last = new DateTime(2026, 4, 5, 2, 30, 0) };
        Assert.Null(Late(new DateTime(2026, 4, 4, 16, 30, 0)));

        // 4 October 2026: the clock jumps from 2:00 to 3:00 at 16:00 UTC, so 2:30 runs at 3:30.
        schedule = schedule with { Last = new DateTime(2026, 10, 3, 12, 0, 0) };
        Assert.Null(Late(new DateTime(2026, 10, 3, 16, 29, 0)));
        Assert.Equal(TimeSpan.Zero, Late(new DateTime(2026, 10, 3, 16, 30, 0)));
    }

    [Fact]
    public void ATimeJustBeforeMidnightIsStillDueJustAfter()
    {
        var due = Schedules.Due(At(23, 58), Today(23, 58).AddMinutes(3), TimeZoneInfo.Utc);
        Assert.Equal((Today(23, 58).DateTime, TimeSpan.FromMinutes(3)), due);
    }

    [Fact]
    public async Task AScheduleNeverSeenBeforeStartsFromNow()
    {
        await using var t = await Make(At(21, 12) with { Last = null }).StartAsync();
        await GoAsync(t, Today(21, 13));
        Assert.Empty(t.Bulbs.Sent);
        await GoAsync(t, Today(21, 12).AddDays(1));
        Assert.Single(t.Bulbs.Sent);
    }

    [Fact]
    public async Task AScheduleNeedsADay()
    {
        await using var t = await Make(At(21, 14)).StartAsync();
        var editor = t.App.EditRoutine(t.App.Routines.Items[0]);
        foreach (var day in EveryDay) editor.SetDay(day, false);
        Assert.False(editor.CanSave);
        Assert.Equal("Choose a day", editor.ScheduleText);
        editor.SetDay(DayOfWeek.Friday, true);
        Assert.True(editor.CanSave);
        t.App.SaveRoutine(editor);
        Assert.Equal("9:14 pm, Fri", t.App.Routines.Items[0].Schedule);
    }

    [Theory]
    [InlineData("0123456", "7:00 am, every day")]
    [InlineData("12345", "7:00 am, weekdays")]
    [InlineData("123450", "7:00 am, every day but Sat")]
    [InlineData("06", "7:00 am, weekends")]
    [InlineData("031", "7:00 am, Mon, Wed, Sun")]
    public void TheScheduleReadsInWords(string days, string text) =>
        Assert.Equal(text, Schedules.Text(new TimeOnly(7, 0), [.. days.Select(d => (DayOfWeek)(d - '0'))]));

    [Fact]
    public async Task SampleModeShowsASchedule()
    {
        var ui = new FakeUi();
        await using var sample = new AppViewModel(Sample.SampleHome.Create(), ui, new StartTimes(TimeSpan.FromSeconds(5), TimeSpan.Zero));
        var starting = sample.StartAsync();
        await ui.UntilAsync(() => sample.State == AppState.Ready);
        await starting;
        Assert.Contains(sample.Routines.Items, r => r.Schedule == "7:00 am, weekdays");
    }
}
