using System.Net;
using System.Net.Sockets;
using Lumen.Core;

namespace Lumen.LanLights.Tests;

public sealed class ConnectionTests
{
    private static readonly Bulb Desk = new("device","Desk","test","1");
    private static readonly LightState State = new(true,50,LightMode.Colour,255,0,0,50);
    private static FoundLight At(string address, string id = "device") => new(IPAddress.Parse(address), Desk with { Id = id });

    [Fact]
    public async Task SetupFindsLightsAndSavesThemByIdentityWithoutAnAddress()
    {
        var store = new Store(); var wire = new Protocol();
        await using var connection = new LanConnection(store,wire,"test","Test","Instructions","None found");
        Assert.Equal(ConnectionStatus.SignedOut,connection.Bulbs.Status);
        Assert.Equal("None found",await connection.ConfigureAsync()); Assert.Null(store.Value);
        wire.Found = [At("192.168.1.42")];
        Assert.Null(await connection.ConfigureAsync()); Assert.Equal(1,connection.LightCount);
        Assert.DoesNotContain("192.168",store.Value!);
        wire.Found = [At("192.168.1.43","second")];
        Assert.Null(await connection.ConfigureAsync()); Assert.Equal(2,connection.LightCount);
        connection.Forget(); Assert.Null(store.Value);
    }
    [Fact]
    public async Task OneIdentityAtTwoAddressesIsNotUsed()
    {
        var wire = new Protocol { Found = [At("192.168.1.42"),At("192.168.1.43")] };
        await using var connection = new LanConnection(new Store(),wire,"test","Test","Instructions","None found");
        Assert.Equal("None found",await connection.ConfigureAsync());
    }
    [Fact]
    public async Task FindsALightAgainAtItsNewAddress()
    {
        var clock = new Clock(); var wire = new Protocol { Found = [At("192.168.1.42")] };
        await using var service = new LanBulbService(wire,[Desk],TimeSpan.FromHours(1),clock);
        Assert.True((await service.GetStatusAsync("device")).IsReachable);
        wire.Gone = wire.Found[0].Address; wire.Found = [At("192.168.1.43")];
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(Assert.Single(await service.ApplyAsync(["device"],new LightChange { IsOn = false })).Succeeded);
        Assert.Equal("192.168.1.43",wire.CommandedAt?.ToString()); Assert.Equal(1,wire.Commands);
    }
    [Fact]
    public async Task IdentityMismatchDoesNotSendCommands()
    {
        var wire = new Protocol { Found = [At("192.168.1.42","different")] };
        await using var service = new LanBulbService(wire,[Desk]);
        var result = await service.ApplyAsync(["device"],new LightChange { IsOn = false });
        Assert.False(Assert.Single(result).Succeeded); Assert.Equal(0,wire.Commands);
        Assert.False((await service.GetStatusAsync("device")).IsReachable);
    }
    [Fact]
    public async Task KnownLightIsRoutedAndReportsChange()
    {
        var wire = new Protocol { Found = [At("192.168.1.42")] };
        await using var service = new LanBulbService(wire,[Desk]);
        Assert.True((await service.GetStatusAsync("device")).IsReachable);
        Assert.True(Assert.Single(await service.ApplyAsync(["device"],new LightChange { IsOn = false })).Succeeded);
        Assert.Equal(1,wire.Commands);
        Assert.Equal("device",Assert.Single(await service.GetBulbsAsync()).Id);
    }
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026,1,1,0,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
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
        public IPAddress? Gone, CommandedAt;
        public int Commands;
        public Task<IReadOnlyList<FoundLight>> DiscoverAsync(CancellationToken ct) => Task.FromResult(Found);
        public Task<LightState> ReadAsync(FoundLight d,CancellationToken ct) =>
            d.Address.Equals(Gone) ? Task.FromException<LightState>(new SocketException()) : Task.FromResult(State);
        public Task<LightState> ApplyAsync(FoundLight d,LightChange change,CancellationToken ct)
        {
            if (d.Address.Equals(Gone)) return Task.FromException<LightState>(new SocketException());
            Interlocked.Increment(ref Commands); CommandedAt = d.Address;
            return Task.FromResult(State with { IsOn = change.IsOn ?? State.IsOn });
        }
    }
}
