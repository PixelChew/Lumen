using System.Collections.Concurrent;
using System.Text.Json;
using Lumen.Core;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class BulbServiceTests
{
    [Fact]
    public async Task SetsStateAndReportsWhatTheDeviceSays()
    {
        var client = new FakeClient();
        await using var service = MakeService(client);
        var reports = new ConcurrentQueue<BulbStatus>();
        service.BulbChanged += (_, b) => reports.Enqueue(b);
        var result = Assert.Single(await service.ApplyAsync(["test-bulb"], new LightChange { IsOn = false }));
        Assert.True(result.Succeeded);
        Assert.False((await service.GetStatusAsync("test-bulb")).State!.IsOn);
        Assert.Contains(reports, b => b.State is { IsOn: false });
        Assert.Single(client.Commands);
    }

    [Fact]
    public async Task RejectsAChangedIpDeviceBeforeAnyWrite()
    {
        var client = new FakeClient { Id = "different-device" };
        await using var service = MakeService(client);
        var result = Assert.Single(await service.ApplyAsync(["test-bulb"], new LightChange { IsOn = false }));
        Assert.False(result.Succeeded);
        Assert.Empty(client.Commands);
        Assert.False((await service.GetStatusAsync("test-bulb")).IsReachable);
    }

    [Fact]
    public async Task IdentifiesAndRestoresPower()
    {
        var client = new FakeClient();
        await using var service = MakeService(client);
        await service.IdentifyAsync("test-bulb");
        Assert.Equal(new[] { false, true }, client.Commands.ToArray());
        Assert.True((await service.GetStatusAsync("test-bulb")).State!.IsOn);
    }

    [Fact]
    public async Task CanRejectRequestWithoutDroppingSavedBulb()
    {
        var client = new FakeClient { Fail = true };
        await using var service = MakeService(client);
        Assert.False((await service.GetStatusAsync("test-bulb")).IsReachable);
        Assert.Equal("test-bulb", Assert.Single(await service.GetBulbsAsync()).Id);
        Assert.False(Assert.Single(await service.ApplyAsync(["test-bulb"], new LightChange { IsOn = true })).Succeeded);
        client.Fail = false;
        Assert.True((await service.GetStatusAsync("test-bulb")).IsReachable);
    }

    private static TapoBulbService MakeService(FakeClient client) =>
        new([new TapoBulbService.Device(new Bulb("test-bulb", "Kitchen", "L530E", ""), client)], TimeSpan.FromHours(1));

    private sealed class FakeClient : ITapoClient
    {
        public string Id { get; init; } = "test-bulb";
        public bool Fail { get; set; }
        private bool _on = true;
        public ConcurrentQueue<bool> Commands { get; } = new();
        public Task<JsonElement> CallAsync(string method, Action<Utf8JsonWriter>? parameters, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Fail) throw new HttpRequestException();
            if (method == "get_device_info")
            {
                var response = LightTests.Fixture.Replace("test-bulb", Id, StringComparison.Ordinal);
                if (!_on) response = response.Replace("\"device_on\":true", "\"device_on\":false", StringComparison.Ordinal);
                return Task.FromResult(LightTests.Parse(response));
            }
            Assert.Equal("set_device_info", method);
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output))
            {
                writer.WriteStartObject();
                parameters!(writer);
                writer.WriteEndObject();
            }
            using var doc = JsonDocument.Parse(output.ToArray());
            _on = doc.RootElement.GetProperty("device_on").GetBoolean();
            Commands.Enqueue(_on);
            return Task.FromResult(default(JsonElement));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
