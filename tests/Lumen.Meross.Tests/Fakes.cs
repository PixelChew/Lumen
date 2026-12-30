using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lumen.Core;

namespace Lumen.Meross.Tests;

internal sealed class FakeSecrets : ISecretStore
{
    public ConcurrentDictionary<string, string> Items { get; } = new();
    public string? Read(string name) => Items.GetValueOrDefault(name);
    public void Write(string name, string value) => Items[name] = value;
    public void Delete(string name) => Items.TryRemove(name, out _);
}

/// <summary>Stands in for Meross's web service. All values are made up.</summary>
internal sealed class FakeWeb : HttpMessageHandler
{
    public const string Token = "made-up-token";
    public const string Key = "made-up-key";
    public const string UserId = "1001";

    public ConcurrentQueue<Uri> Requests { get; } = new();
    public bool Offline { get; set; }
    public bool Expired { get; set; }
    public string[] BulbIds { get; set; } = [];

    /// <summary>Answers a sign in. Given the address and the decoded details.</summary>
    public Func<Uri, JsonNode, string> SignIn { get; set; } = (_, _) => SignedIn("https://iotx-ap.meross.com");

    public static string SignedIn(string domain) => $$$"""
        {"apiStatus":0,"data":{"token":"{{{Token}}}","key":"{{{Key}}}","userid":"{{{UserId}}}","email":"","domain":"{{{domain}}}","mqttDomain":"mqtt-ap.meross.com"}}
        """;

    public static string Status(int code) => $$$"""{"apiStatus":{{{code}}},"data":{}}""";

    public int Count(string path) => Requests.Count(r => r.AbsolutePath == path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        Requests.Enqueue(uri);
        if (Offline) throw new HttpRequestException("offline");

        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
        var encoded = body["params"]!.GetValue<string>();
        var expected = MerossSigning.SignHttp((long)body["timestamp"]!, body["nonce"]!.GetValue<string>(), encoded);
        Assert.Equal(expected, body["sign"]!.GetValue<string>());

        var reply = uri.AbsolutePath == "/v1/Auth/signIn"
            ? SignIn(uri, JsonNode.Parse(Convert.FromBase64String(encoded))!)
            : Expired ? Status(1200)
            : uri.AbsolutePath == "/v1/Device/devList" ? DeviceList()
            : Status(0);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply) };
    }

    private string DeviceList()
    {
        var devices = BulbIds.Select(id =>
            $$"""{"uuid":"{{id}}","onlineStatus":1,"devName":"Bulb {{id}}","deviceType":"msl120da","fmwareVersion":"7.2.8","domain":"mqtt-ap.meross.com"}""");
        return $$"""{"apiStatus":0,"data":[{{string.Join(',', devices)}}]}""";
    }
}

internal sealed class FakeBulb
{
    public bool Silent { get; set; }
    public int OnOff { get; set; } = 1;
    public int Capacity { get; set; } = 6;
    public int Luminance { get; set; } = 40;
    public int Rgb { get; set; } = 0x102030;
    public int Temperature { get; set; } = 20;
    public int Reads;

    public (int, int, int, int, int) Look => (OnOff, Capacity, Luminance, Rgb, Temperature);
}

/// <summary>Stands in for the message server and every bulb behind it.</summary>
internal sealed class FakeCloud
{
    private volatile FakeLink? _link;

    public ConcurrentDictionary<string, FakeBulb> Bulbs { get; } = new();
    public ConcurrentQueue<(string BulbId, string Type, JsonNode Payload)> Sets { get; } = new();
    public ConcurrentQueue<LinkResult> NextConnects { get; } = new();
    public int Connects;

    public IMqttLink NewLink() => new FakeLink(this);

    public void Drop() => _link?.Abort();

    public void Push(string bulbId, string type, string payload) =>
        _link?.Deliver(Signed("PUSH", type, MerossSigning.NewMessageId(), $"/appliance/{bulbId}/publish", payload));

    public static byte[] Signed(string method, string type, string id, string from, string payload, string key = FakeWeb.Key)
    {
        const long time = 1700000000;
        var sign = MerossSigning.SignMessage(id, key, time);
        return Encoding.UTF8.GetBytes(
            $$$"""{"header":{"from":"{{{from}}}","messageId":"{{{id}}}","method":"{{{method}}}","namespace":"{{{type}}}","payloadVersion":1,"sign":"{{{sign}}}","timestamp":{{{time}}}},"payload":{{{payload}}}}""");
    }

    public void DeliverRaw(byte[] bytes) => _link?.Deliver(bytes);

    private void Handle(FakeLink link, string topic, byte[] bytes)
    {
        var message = JsonNode.Parse(bytes)!;
        var header = message["header"]!;
        var bulbId = topic.Split('/')[2];
        var type = header["namespace"]!.GetValue<string>();
        var id = header["messageId"]!.GetValue<string>();
        Assert.Equal(MerossSigning.SignMessage(id, FakeWeb.Key, (long)header["timestamp"]!), header["sign"]!.GetValue<string>());
        if (!Bulbs.TryGetValue(bulbId, out var bulb) || bulb.Silent) return;

        var from = $"/appliance/{bulbId}/publish";
        if (header["method"]!.GetValue<string>() == "GET")
        {
            Interlocked.Increment(ref bulb.Reads);
            var look = $$"""{"capacity":{{bulb.Capacity}},"channel":0,"rgb":{{bulb.Rgb}},"temperature":{{bulb.Temperature}},"luminance":{{bulb.Luminance}}}""";
            var all = """{"all":{"system":{"online":{"status":1}},"digest":{"togglex":[{"channel":0,"onoff":"""
                + bulb.OnOff + """}],"light":""" + look + "}}}";
            link.Deliver(Signed("GETACK", type, id, from, all));
            return;
        }

        var payload = message["payload"]!;
        Sets.Enqueue((bulbId, type, payload));
        if (payload["togglex"] is { } toggle) bulb.OnOff = (int)toggle["onoff"]!;
        if (payload["light"] is { } light)
        {
            bulb.OnOff = 1;
            bulb.Capacity = (int)light["capacity"]!;
            bulb.Luminance = (int?)light["luminance"] ?? bulb.Luminance;
            bulb.Rgb = (int?)light["rgb"] ?? bulb.Rgb;
            bulb.Temperature = (int?)light["temperature"] ?? bulb.Temperature;
        }
        link.Deliver(Signed("SETACK", type, id, from, "{}"));
    }

    private sealed class FakeLink(FakeCloud cloud) : IMqttLink
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event Action<ReadOnlyMemory<byte>>? Received;
        public Task Closed => _closed.Task;

        public Task<LinkResult> ConnectAsync(LinkSettings settings, CancellationToken ct)
        {
            Interlocked.Increment(ref cloud.Connects);
            if (cloud.NextConnects.TryDequeue(out var result) && result != LinkResult.Connected) return Task.FromResult(result);
            cloud._link = this;
            return Task.FromResult(LinkResult.Connected);
        }

        public Task PublishAsync(string topic, byte[] payload, CancellationToken ct)
        {
            if (_closed.Task.IsCompleted) throw new InvalidOperationException("closed");
            cloud.Handle(this, topic, payload);
            return Task.CompletedTask;
        }

        public Task PingAsync(CancellationToken ct) => Task.CompletedTask;
        public void Abort() => _closed.TrySetResult();
        public void Deliver(byte[] bytes) => Received?.Invoke(bytes);

        public ValueTask DisposeAsync()
        {
            Abort();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A signed in service wired to the fakes, with short waits.</summary>
internal sealed class Setup : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public Setup(params string[] bulbIds)
    {
        Web.BulbIds = bulbIds;
        foreach (var id in bulbIds) Cloud.Bulbs[id] = new FakeBulb();
        Account = new MerossAccount(new MerossHttpApi(new HttpClient(Web)), Secrets);
        Service = new MerossBulbService(Account, Cloud.NewLink, new MerossOptions
        {
            CommandTimeout = TimeSpan.FromSeconds(1),
            GroupGrace = TimeSpan.FromMilliseconds(100),
            FirstRetry = TimeSpan.FromMilliseconds(10),
            LongestRetry = TimeSpan.FromMilliseconds(50),
            NetworkSettle = TimeSpan.FromMilliseconds(1),
            IdentifyPause = TimeSpan.FromMilliseconds(1),
        });
        Service.BulbChanged += (_, status) => Seen[status.BulbId] = status;
    }

    /// <summary>The last change raised for each bulb.</summary>
    public ConcurrentDictionary<string, BulbStatus> Seen { get; } = new();

    public FakeWeb Web { get; } = new();
    public FakeCloud Cloud { get; } = new();
    public FakeSecrets Secrets { get; } = new();
    public MerossAccount Account { get; }
    public MerossBulbService Service { get; }

    /// <summary>Signs in and waits until every bulb has been read once.</summary>
    public async Task ReadyAsync()
    {
        Assert.Equal(SignInResult.Success, await Account.SignInAsync("someone@example.com", "not-a-real-password"));
        await UntilAsync(() => Service.Status == ConnectionStatus.Connected);
        // Watches events rather than asking, because asking about an unread bulb would read it again.
        await UntilAsync(() => Web.BulbIds.All(id => Seen.TryGetValue(id, out var s) && s.State is not null));
    }

    public Task UntilStateAsync(string id, Func<BulbStatus, bool> test) =>
        UntilAsync(async () => test(await Service.GetStatusAsync(id)));

    public static Task UntilAsync(Func<bool> test) => UntilAsync(() => Task.FromResult(test()));

    public static async Task UntilAsync(Func<Task<bool>> test)
    {
        using var limit = new CancellationTokenSource(Limit);
        while (!await test()) await Task.Delay(5, limit.Token);
    }

    public async ValueTask DisposeAsync() => await Service.DisposeAsync();
}
