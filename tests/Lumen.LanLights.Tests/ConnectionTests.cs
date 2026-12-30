using System.Net;
using Lumen.Core;

namespace Lumen.LanLights.Tests;

public sealed class ConnectionTests
{
    private static readonly FoundLight Light = new(IPAddress.Parse("192.168.1.42"),new Bulb("device","Desk","test","1"));
    private static readonly LightState State = new(true,50,LightMode.Colour,255,0,0,50);
    [Fact]
    public async Task SetupIsOptInAndDoesNotReplaceExistingConfigurationOnFailure()
    {
        var store = new Store(); var wire = new Protocol { Found = [Light] };
        await using var connection = new LanConnection(store,wire,"test","Test","Instructions");
        Assert.Equal(ConnectionStatus.SignedOut,connection.Bulbs.Status);
        Assert.NotNull(await connection.ConfigureAsync("8.8.8.8")); Assert.Equal(0,wire.Discoveries);
        Assert.Null(await connection.ConfigureAsync("192.168.1.42"));
        var saved = store.Value; Assert.NotNull(saved);
        wire.Found = []; Assert.NotNull(await connection.ConfigureAsync("192.168.1.43")); Assert.Equal(saved,store.Value);
        Assert.Equal("192.168.1.42",connection.Addresses);
        connection.Forget(); Assert.Null(store.Value);
    }
    [Fact]
    public async Task IdentityMismatchDoesNotSendCommands()
    {
        var wire = new Protocol { Found = [Light with { Bulb = Light.Bulb with { Id = "different" } }] };
        await using var service = new LanBulbService(wire,[Light]);
        var result = await service.ApplyAsync(["device"],new LightChange { IsOn = false });
        Assert.False(Assert.Single(result).Succeeded); Assert.Equal(0,wire.Commands);
        Assert.False((await service.GetStatusAsync("device")).IsReachable);
    }
    [Fact]
    public async Task KnownLightIsRoutedAndReportsChange()
    {
        var wire = new Protocol { Found = [Light] };
        await using var service = new LanBulbService(wire,[Light]);
        Assert.True((await service.GetStatusAsync("device")).IsReachable);
        Assert.True(Assert.Single(await service.ApplyAsync(["device"],new LightChange { IsOn = false })).Succeeded);
        Assert.Equal(1,wire.Commands);
        Assert.Equal("device",Assert.Single(await service.GetBulbsAsync()).Id);
    }
    private sealed class Store : ISecretStore
    {
        public string? Value;
        public string? Read(string name) => Value;
        public void Write(string name,string value) => Value = value;
        public void Delete(string name) => Value = null;
    }
    private sealed class Protocol : ILanProtocol
    {
        public IReadOnlyList<FoundLight> Found = [];
        public int Discoveries,Commands;
        public Task<IReadOnlyList<FoundLight>> DiscoverAsync(CancellationToken ct) { Interlocked.Increment(ref Discoveries); return Task.FromResult(Found); }
        public Task<LightState> ReadAsync(FoundLight d,CancellationToken ct) => Task.FromResult(State);
        public Task<LightState> ApplyAsync(FoundLight d,LightChange change,CancellationToken ct) { Interlocked.Increment(ref Commands); return Task.FromResult(State with { IsOn = change.IsOn ?? State.IsOn }); }
    }
}
