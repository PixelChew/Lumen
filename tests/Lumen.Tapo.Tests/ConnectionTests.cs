using Lumen.Core;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class ConnectionTests
{
    [Fact]
    public async Task SignsInToFoundBulbsAndSavesNoAddressOrPassword()
    {
        var store = new Store();
        IReadOnlyList<TapoFound> found = [BulbServiceTests.Found("192.168.1.42")];
        await using var connection = Make(store, () => found);
        Assert.Null(await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        Assert.Equal(1, connection.LightCount);
        Assert.DoesNotContain("192.168", store.Value!);
        Assert.DoesNotContain("fixture-password", store.Value!);

        // After a restart it is found by identity, wherever it now is.
        found = [BulbServiceTests.Found("192.168.1.77")];
        await using var restarted = Make(store, () => found);
        Assert.Equal(1, restarted.LightCount);
        Assert.True((await restarted.Bulbs.GetStatusAsync("test-bulb")).IsReachable);

        // Searching again while it is switched off keeps it.
        found = [BulbServiceTests.Found("192.168.1.43", "second")];
        Assert.Null(await restarted.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        Assert.Equal(2, restarted.LightCount);
    }

    [Fact]
    public async Task SaysWhatToDoWhenNothingCanBeConnected()
    {
        var store = new Store();
        IReadOnlyList<TapoFound> found = [];
        var client = new BulbServiceTests.FakeClient { Fail = true };
        await using var connection = new TapoConnection(store, _ => Task.FromResult(found), (_, _) => client);
        Assert.Contains("same Wi-Fi", await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        found = [BulbServiceTests.Found("192.168.1.42", scheme: "TPAP")];
        Assert.Contains("Third-Party Compatibility", await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        found = [BulbServiceTests.Found("192.168.1.42")];
        Assert.Contains("email and password", await connection.ConfigureAsync("fixture@example.invalid", "wrong"));
        Assert.Null(store.Value);
    }

    [Fact]
    public async Task ConnectsThroughTpLinkCloudSavesNoPasswordAndControlsBulbs()
    {
        var store = new Store();
        var handler = new FakeCloudHandler();
        using var api = new TapoCloudApi(new HttpClient(handler));
        await using var connection = new TapoConnection(store, _ => Task.FromResult<IReadOnlyList<TapoFound>>([]),
            (_, _) => throw new InvalidOperationException("Local client should not be used"), api);

        Assert.Null(await connection.ConfigureAsync("fixture@example.invalid", "fixture-password", TapoConnectionMode.Cloud));
        Assert.True(connection.UsesCloud);
        Assert.Equal(1, connection.LightCount);
        Assert.DoesNotContain("fixture-password", store.Value!);
        Assert.Contains("\"mode\":\"cloud\"", store.Value!);

        using var api2 = new TapoCloudApi(new HttpClient(handler));
        await using var restarted = new TapoConnection(store, _ => Task.FromResult<IReadOnlyList<TapoFound>>([]),
            (_, _) => throw new InvalidOperationException("Local client should not be used"), api2);
        Assert.True(restarted.UsesCloud);
        Assert.Equal(1, restarted.LightCount);
        var status = await restarted.Bulbs.GetStatusAsync("cloud-bulb-1");
        Assert.True(status.IsReachable);
        Assert.Equal(64, status.State!.Brightness);

        var applied = await restarted.Bulbs.ApplyAsync(["cloud-bulb-1"], new LightChange { IsOn = false });
        Assert.Single(applied);
        Assert.True(applied[0].Succeeded);
        Assert.True(handler.SawSetDeviceInfo);
    }

    [Fact]
    public async Task CloudReportsTwoStepVerificationCleanlyAndValidatesServerUrls()
    {
        var store = new Store();
        using var api = new TapoCloudApi(new HttpClient(new FakeCloudHandler { LoginErrorCode = -20675 }));
        await using var connection = new TapoConnection(store, _ => Task.FromResult<IReadOnlyList<TapoFound>>([]),
            (_, _) => throw new InvalidOperationException(), api);
        var error = await connection.ConfigureAsync("fixture@example.invalid", "fixture-password", TapoConnectionMode.Cloud);
        Assert.Contains("two-step verification", error);
        Assert.Null(store.Value);

        Assert.True(TapoCloudApi.IsTrustedCloudUrl("https://aps1-wap.tplinkcloud.com"));
        Assert.False(TapoCloudApi.IsTrustedCloudUrl("http://wap.tplinkcloud.com"));
        Assert.False(TapoCloudApi.IsTrustedCloudUrl("https://evil.example.com"));
    }

    private static TapoConnection Make(Store store, Func<IReadOnlyList<TapoFound>> found) =>
        new(store, _ => Task.FromResult(found()),
            (light, _) => new BulbServiceTests.FakeClient { Id = light.Id == "seen" ? "test-bulb" : "second-bulb" });

    private sealed class FakeCloudHandler : HttpMessageHandler
    {
        public int LoginErrorCode;
        public bool SawSetDeviceInfo;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            string json;
            if (body.Contains("\"method\":\"login\"", StringComparison.Ordinal))
            {
                json = LoginErrorCode != 0
                    ? $$"""{"error_code":{{LoginErrorCode}}}"""
                    : """{"error_code":0,"result":{"token":"fake-cloud-token"}}""";
            }
            else if (body.Contains("\"method\":\"getDeviceList\"", StringComparison.Ordinal))
            {
                json = """
                    {"error_code":0,"result":{"deviceList":[
                      {"deviceId":"cloud-bulb-1","deviceType":"SMART.TAPOBULB","deviceModel":"L530E(EU)","alias":"S2l0Y2hlbg==","fwVer":"1.1.0","appServerUrl":"https://aps1-wap.tplinkcloud.com"},
                      {"deviceId":"plug-1","deviceType":"SMART.TAPOPLUG","deviceModel":"P100(EU)","alias":"UGx1Zw==","fwVer":"1.0.0","appServerUrl":"https://aps1-wap.tplinkcloud.com"}
                    ]}}
                    """;
            }
            else if (body.Contains("set_device_info", StringComparison.Ordinal))
            {
                SawSetDeviceInfo = true;
                json = """{"error_code":0,"result":{"responseData":"{\"error_code\":0,\"result\":{}}"}}""";
            }
            else
            {
                json = """{"error_code":0,"result":{"responseData":"{\"error_code\":0,\"result\":{\"device_id\":\"cloud-bulb-1\",\"model\":\"L530E\",\"nickname\":\"S2l0Y2hlbg==\",\"fw_ver\":\"1.1.0\",\"device_on\":true,\"brightness\":64,\"color_temp\":0,\"hue\":120,\"saturation\":100,\"color_temp_range\":[2500,6500]}}"}}""";
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Store : ISecretStore
    {
        public string? Value;
        public string? Read(string name) => Value;
        public void Write(string name, string value) => Value = value;
        public void Delete(string name) => Value = null;
    }
}
