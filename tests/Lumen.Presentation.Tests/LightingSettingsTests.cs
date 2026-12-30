using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public sealed class LightingSettingsTests
{
    [Fact]
    public async Task MerossOnlyKeepsTheExistingAccountAndLightSelection()
    {
        await using var test = await TestApp.WithLightsAsync(1);
        var provider = Assert.Single(test.App.LightingProviders);
        Assert.Equal("Meross", provider.Name);
        Assert.Equal("Connected", provider.StatusText);
        test.App.ChangeLights();
        await test.Ui.UntilAsync(() => test.App.Setup!.Bulbs.Count == 1);
        Assert.Equal("", test.App.Setup!.Bulbs[0].ProviderName);
    }

    [Fact]
    public async Task MixedProvidersShowIndependentHealthAndNamesWithoutChangingGroups()
    {
        var test = new TestApp();
        test.Bulbs.Add("same");
        var tapo = new FakeBulbs();
        tapo.Add("same");
        await using var composite = new CompositeBulbService(test.Bulbs, ("tapo", tapo));
        test.LightingBulbs = composite;
        var setup = new FakeLocalSetup { LightCount = 1 };
        test.TapoSetup = setup;
        test.Settings = new FakeSettings(new Settings { Lights = [new Light("mixed", "Mixed", ["same", "tapo:same"])] });
        await using var _ = await test.StartAsync();
        Assert.Equal(new[] { "Meross", "Tapo" }, test.App.LightingProviders.Select(p => p.Name));
        Assert.Equal("1 configured bulb", test.App.LightingProviders[1].Detail);
        tapo.Connection(ConnectionStatus.Offline);
        Assert.Equal("Connected", test.App.LightingProviders[0].StatusText);
        Assert.Equal("Offline", test.App.LightingProviders[1].StatusText);
        Assert.Equal("2 lights · 1 group", test.App.LightsText);
        tapo.Connection(ConnectionStatus.Connected);
        test.App.ChangeLights();
        await test.Ui.UntilAsync(() => test.App.Setup!.Bulbs.Count == 2);
        Assert.Equal(new[] { "Meross", "Tapo" }, test.App.Setup!.Bulbs.Select(b => b.ProviderName));
        Assert.EndsWith(", Tapo", test.App.Setup!.Bulbs[1].SelectionLabel);
    }

    [Fact]
    public async Task UnconfiguredTapoOffersConnectRatherThanClaimingSupportIsActive()
    {
        var test = new TestApp { TapoSetup = new FakeLocalSetup() };
        await using var _ = await test.StartAsync();
        var tapo = test.App.LightingProviders[1];
        Assert.Equal("Not connected", tapo.StatusText);
        Assert.Equal("Connect", tapo.ManageText);
        Assert.False(tapo.IsConfigured);
    }

    [Fact]
    public async Task AdditionalBrandsAppearInTheSameSettingsListWithoutFakeConnectionStatus()
    {
        var test = new TestApp { LanSetups = [new FakeLanSetup("surplife", "Surplife"), new FakeLanSetup("yeelight", "Yeelight")] };
        await using var _ = await test.StartAsync();
        Assert.Equal(new[] { "meross", "surplife", "yeelight" }, test.App.LightingProviders.Select(p => p.Id));
        Assert.All(test.App.LightingProviders.Skip(1), p => { Assert.False(p.IsConfigured); Assert.Equal("Connect", p.ManageText); });
        Assert.Equal("Surplife", LightingProviderSummary.NameForBulb("surplife:0001"));
        Assert.Equal("Yeelight", LightingProviderSummary.NameForBulb("yeelight:0001"));
        Assert.NotNull(test.App.LanSetup("surplife"));
    }

    private sealed class FakeLanSetup(string id,string name) : ILanBulbSetup
    {
        public string Id => id;
        public string Name => name;
        public string Instructions => "Fake";
        public int LightCount => 0;
        public Task<string?> ConfigureAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public void Forget() { }
    }

    private sealed class FakeLocalSetup : ILocalBulbSetup
    {
        public int LightCount { get; set; }
        public bool UsesCloud { get; set; }
        public Task<string?> ConfigureAsync(string username, string password, TapoConnectionMode mode = TapoConnectionMode.Local, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public void Forget() => LightCount = 0;
    }
}
