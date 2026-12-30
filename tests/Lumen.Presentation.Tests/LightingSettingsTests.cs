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
        var setup = new FakeLocalSetup { Addresses = "192.168.1.42" };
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

    private sealed class FakeLocalSetup : ILocalBulbSetup
    {
        public string Addresses { get; set; } = "";
        public Task<string?> ConfigureAsync(string addresses, string username, string password, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public void Forget() => Addresses = "";
    }
}
