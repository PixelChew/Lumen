using System.Text;
using Lumen.Core;

namespace Lumen.Meross.Tests;

public class BulbTests
{
    [Fact]
    public async Task ReadsWhiteAndColourFromTheBulbsOwnRecord()
    {
        await using var setup = new Setup("white", "colour");
        setup.Cloud.Bulbs["colour"].Capacity = 5;
        await setup.ReadyAsync();

        Assert.Equal(new LightState(true, 40, LightMode.White, 0x10, 0x20, 0x30, 20), (await setup.Service.GetStatusAsync("white")).State);
        Assert.Equal(LightMode.Colour, (await setup.Service.GetStatusAsync("colour")).State!.Mode);
    }

    [Fact]
    public async Task OneSilentBulbDoesNotDelayOrFailTheOthers()
    {
        await using var setup = new Setup("a", "b", "c");
        await setup.ReadyAsync();
        setup.Cloud.Bulbs["b"].Silent = true;
        var change = new LightChange { Colour = (0, 0, 255), Brightness = 80 };

        var results = await setup.Service.ApplyAsync(["a", "b", "c"], change);
        Assert.Equal(new[] { true, false, true }, results.Select(r => r.Succeeded));
        Assert.Equal((1, 5, 80, 0x0000FF, 20), setup.Cloud.Bulbs["a"].Look);
        Assert.False((await setup.Service.GetStatusAsync("b")).IsReachable);

        // When it answers again it is usable again.
        setup.Cloud.Bulbs["b"].Silent = false;
        await setup.Service.ApplyAsync(["b"], change);
        Assert.True((await setup.Service.GetStatusAsync("b")).IsReachable);
    }

    [Fact]
    public async Task BrightnessAloneKeepsTheMode()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        await setup.Service.ApplyAsync(["a"], new LightChange { Brightness = 70 });
        Assert.Equal((1, 6, 70, 0x102030, 20), setup.Cloud.Bulbs["a"].Look);
    }

    [Fact]
    public async Task ChangingTheLookOfABulbThatIsOffLeavesItOff()
    {
        await using var setup = new Setup("a");
        setup.Cloud.Bulbs["a"].OnOff = 0;
        await setup.ReadyAsync();
        await setup.Service.ApplyAsync(["a"], new LightChange { Warmth = 90 });
        Assert.Equal((0, 6, 40, 0x102030, 90), setup.Cloud.Bulbs["a"].Look);
    }

    [Fact]
    public async Task PushedChangesAreRaised()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        var seen = new TaskCompletionSource<BulbStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Service.BulbChanged += (_, status) => seen.TrySetResult(status);

        setup.Cloud.Push("a", "Appliance.Control.ToggleX", """{"togglex":[{"channel":0,"onoff":0}]}""");
        Assert.False((await seen.Task.WaitAsync(TimeSpan.FromSeconds(10))).State!.IsOn);

        setup.Cloud.Push("a", "Appliance.Control.Light", """{"light":{"capacity":5,"channel":0,"rgb":255,"temperature":20,"luminance":15}}""");
        await setup.UntilStateAsync("a", s => s.State is { Mode: LightMode.Colour, B: 255, R: 0, Brightness: 15 });

        setup.Cloud.Push("a", "Appliance.System.Online", """{"online":{"status":2}}""");
        await setup.UntilStateAsync("a", s => !s.IsReachable);
    }

    [Fact]
    public async Task ForgedOrBrokenMessagesAreIgnored()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        setup.Cloud.DeliverRaw(FakeCloud.Signed("PUSH", "Appliance.Control.ToggleX", "id", "/appliance/a/publish",
            """{"togglex":{"channel":0,"onoff":0}}""", key: "wrong-key"));
        setup.Cloud.DeliverRaw(Encoding.UTF8.GetBytes("not json"));
        Assert.True((await setup.Service.GetStatusAsync("a")).State!.IsOn);
    }

    [Fact]
    public async Task ReconnectsAndReadsEveryBulbOnce()
    {
        await using var setup = new Setup("a", "b");
        await setup.ReadyAsync();
        Assert.All(setup.Cloud.Bulbs.Values, b => Assert.Equal(1, b.Reads));

        setup.Cloud.Bulbs["a"].Luminance = 99;
        setup.Cloud.NextConnects.Enqueue(LinkResult.Failed);
        setup.Cloud.NextConnects.Enqueue(LinkResult.Failed);
        setup.Cloud.Drop();

        await setup.UntilStateAsync("a", s => s.State!.Brightness == 99);
        await Setup.UntilAsync(() => setup.Cloud.Bulbs.Values.All(b => b.Reads == 2));
        Assert.Equal(ConnectionStatus.Connected, setup.Service.Status);
        Assert.Equal(4, setup.Cloud.Connects);
    }

    [Fact]
    public void RetryWaitsGrowUpToALimit()
    {
        var timer = new RetryTimer(new MerossOptions());
        var waits = Enumerable.Range(0, 20).Select(_ => timer.NextDelay()).ToArray();
        Assert.True(waits[0] <= TimeSpan.FromSeconds(1));
        Assert.True(waits[4] >= TimeSpan.FromSeconds(12));
        Assert.InRange(waits[19], TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
    }

    [Theory]
    [InlineData(6, 1)] // White, on.
    [InlineData(6, 0)] // White, off.
    [InlineData(5, 1)] // Colour, on.
    [InlineData(5, 0)] // Colour, off.
    public async Task IdentifyPutsTheBulbBack(int capacity, int onoff)
    {
        await using var setup = new Setup("a");
        var bulb = setup.Cloud.Bulbs["a"];
        (bulb.Capacity, bulb.OnOff) = (capacity, onoff);
        await setup.ReadyAsync();
        var before = bulb.Look;

        await setup.Service.IdentifyAsync("a");

        Assert.Equal(before, bulb.Look);
        Assert.True(setup.Cloud.Sets.Count > 2);
    }

    [Fact]
    public async Task CancelledIdentifyStillPutsTheBulbBack()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        var before = setup.Cloud.Bulbs["a"].Look;
        using var cancel = new CancellationTokenSource();

        var identify = setup.Service.IdentifyAsync("a", cancel.Token);
        await Setup.UntilAsync(() => !setup.Cloud.Sets.IsEmpty);
        await cancel.CancelAsync();
        try { await identify; }
        catch (OperationCanceledException) { }

        Assert.Equal(before, setup.Cloud.Bulbs["a"].Look);
    }

    [Fact]
    public async Task IdentifyChangesNothingIfTheBulbCannotBeRead()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        setup.Cloud.Bulbs["a"].Silent = true;
        await Assert.ThrowsAsync<MerossException>(() => setup.Service.IdentifyAsync("a"));
        Assert.Empty(setup.Cloud.Sets);
    }
}
