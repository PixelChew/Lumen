using Lumen.Core;
using Lumen.Services.Undo;

namespace Lumen.Services.Tests.Undo;

public sealed class UndoHistoryTests
{
    [Fact]
    public void EmptyHistory_CannotUndoOrRedo()
    {
        var history = new UndoHistory();

        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        Assert.Null(history.Undo());
        Assert.Null(history.Redo());
    }

    [Fact]
    public void Record_ThenUndoAndRedo_ReturnsBeforeAndAfter()
    {
        var history = new UndoHistory();
        var entry = Entry("bulb-1", on: false, afterOn: true);

        history.Record(entry);

        Assert.True(history.CanUndo);
        Assert.False(history.CanRedo);

        var undone = history.Undo();
        Assert.NotNull(undone);
        Assert.False(undone.Before["bulb-1"].IsOn);
        Assert.True(undone.After["bulb-1"].IsOn);
        Assert.False(history.CanUndo);
        Assert.True(history.CanRedo);

        var redone = history.Redo();
        Assert.NotNull(redone);
        Assert.False(redone.Before["bulb-1"].IsOn);
        Assert.True(redone.After["bulb-1"].IsOn);
        Assert.True(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Record_HoldsEveryAffectedBulb()
    {
        var history = new UndoHistory();
        var before = new Dictionary<string, LightState>
        {
            ["a"] = State(true, 40),
            ["b"] = State(false, 10),
        };
        var after = new Dictionary<string, LightState>
        {
            ["a"] = State(true, 80),
            ["b"] = State(true, 80),
        };

        history.Record(new UndoEntry(before, after));
        var undone = history.Undo();

        Assert.NotNull(undone);
        Assert.Equal(2, undone.Before.Count);
        Assert.Equal(40, undone.Before["a"].Brightness);
        Assert.Equal(10, undone.Before["b"].Brightness);
        Assert.Equal(80, undone.After["a"].Brightness);
        Assert.Equal(80, undone.After["b"].Brightness);
    }

    [Fact]
    public void NewChange_ClearsRedo()
    {
        var history = new UndoHistory();
        history.Record(Entry("bulb-1", on: false, afterOn: true));
        history.Undo();
        Assert.True(history.CanRedo);

        history.Record(Entry("bulb-1", on: false, afterOn: false));

        Assert.False(history.CanRedo);
        Assert.Null(history.Redo());
        Assert.True(history.CanUndo);
    }

    [Fact]
    public void KeepsOnlyTheLastFifty()
    {
        var history = new UndoHistory();
        for (var i = 0; i < UndoHistory.Capacity + 1; i++)
            history.Record(Entry("bulb-1", on: false, afterOn: true, brightness: i + 1));

        Assert.Equal(UndoHistory.Capacity, history.UndoCount);

        UndoEntry? last = null;
        for (var i = 0; i < UndoHistory.Capacity; i++)
            last = history.Undo();

        Assert.NotNull(last);
        Assert.Equal(2, last.After["bulb-1"].Brightness);
        Assert.Null(history.Undo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void UndoThenRedo_DoesNotDropCapacityEntries()
    {
        var history = new UndoHistory();
        for (var i = 0; i < UndoHistory.Capacity; i++)
            history.Record(Entry("bulb-1", on: false, afterOn: true, brightness: i + 1));

        history.Undo();
        history.Redo();

        Assert.Equal(UndoHistory.Capacity, history.UndoCount);
    }

    [Fact]
    public void Record_CopiesDictionariesSoLaterEditsDoNotChangeHistory()
    {
        var before = new Dictionary<string, LightState> { ["bulb-1"] = State(false, 20) };
        var after = new Dictionary<string, LightState> { ["bulb-1"] = State(true, 20) };
        var history = new UndoHistory();
        history.Record(new UndoEntry(before, after));

        before["bulb-1"] = State(true, 90);
        after["bulb-1"] = State(false, 90);

        var undone = history.Undo();
        Assert.NotNull(undone);
        Assert.False(undone.Before["bulb-1"].IsOn);
        Assert.Equal(20, undone.Before["bulb-1"].Brightness);
        Assert.True(undone.After["bulb-1"].IsOn);
    }

    [Fact]
    public void Record_RejectsNull()
    {
        var history = new UndoHistory();
        Assert.Throws<ArgumentNullException>(() => history.Record(null!));
    }

    private static UndoEntry Entry(string bulbId, bool on, bool afterOn, int brightness = 50) =>
        new(
            new Dictionary<string, LightState> { [bulbId] = State(on, brightness) },
            new Dictionary<string, LightState> { [bulbId] = State(afterOn, brightness) });

    private static LightState State(bool isOn, int brightness) =>
        new(isOn, brightness, LightMode.White, 255, 200, 150, 40);
}
