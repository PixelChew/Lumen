using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>A Tapo light returned by TP-Link Cloud.</summary>
internal sealed record TapoCloudDevice(Bulb Bulb, string ServerUrl);

/// <summary>TP-Link Cloud API helper for Tapo login, device listing, and passthrough device control.
/// Uses UTF-8 JSON writers and JsonDocument for full Native AOT compatibility.</summary>
internal sealed class TapoCloudApi : IDisposable
{
    internal const string DefaultServerUrl = "https://wap.tplinkcloud.com";
    private const string AppType = "TP-Link_Tapo_Android";

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public TapoCloudApi(HttpClient? http = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<(string Token, string? Error)> LoginAsync(string username, string password, string terminalUuid, CancellationToken ct)
    {
        var body = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("method", "login");
            w.WriteStartObject("params");
            w.WriteString("appType", AppType);
            w.WriteString("cloudUserName", username);
            w.WriteString("cloudPassword", password);
            w.WriteString("terminalUUID", terminalUuid);
            w.WriteEndObject();
            w.WriteEndObject();
        });

        using var doc = await PostAsync(DefaultServerUrl, null, body, ct).ConfigureAwait(false);
        var code = ErrorCode(doc.RootElement);
        if (code != 0)
        {
            var message = code switch
            {
                -20601 or -20600 or -20602 => "Couldn't sign in to TP-Link Cloud. Check your Tapo email and password.",
                -20675 or -20681 => "TP-Link Cloud requires two-step verification on this account. Turn off two-step verification or use Local Wi-Fi instead.",
                _ => "Couldn't sign in to TP-Link Cloud. Check your account details and try again.",
            };
            return ("", message);
        }

        if (!doc.RootElement.TryGetProperty("result", out var result)
            || !result.TryGetProperty("token", out var tokenProp)
            || tokenProp.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(tokenProp.GetString()))
            return ("", "TP-Link Cloud returned an unexpected sign-in response.");

        return (tokenProp.GetString()!, null);
    }

    public async Task<IReadOnlyList<TapoCloudDevice>> GetLightsAsync(string token, CancellationToken ct)
    {
        var body = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("method", "getDeviceList");
            w.WriteEndObject();
        });

        using var doc = await PostAsync(DefaultServerUrl, token, body, ct).ConfigureAwait(false);
        if (ErrorCode(doc.RootElement) != 0)
            throw new InvalidOperationException("TP-Link Cloud rejected device list request");

        if (!doc.RootElement.TryGetProperty("result", out var result)
            || !result.TryGetProperty("deviceList", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return [];

        var devices = new List<TapoCloudDevice>();
        foreach (var item in list.EnumerateArray())
        {
            var id = Text(item, "deviceId");
            var type = Text(item, "deviceType");
            var model = Text(item, "deviceModel");
            if (id.Length == 0 || model.Length == 0) continue;
            var isLight = (string.Equals(type, "SMART.TAPOBULB", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(type, "SMART.TAPOLIGHT", StringComparison.OrdinalIgnoreCase))
                && model.StartsWith("L", StringComparison.OrdinalIgnoreCase);
            if (!isLight) continue;

            var server = Text(item, "appServerUrl");
            if (!IsTrustedCloudUrl(server)) server = DefaultServerUrl;

            var name = DecodeName(Text(item, "alias"), model);
            var firmware = Text(item, "fwVer");
            devices.Add(new TapoCloudDevice(new Bulb(id, name, model, firmware), server));
        }
        return devices;
    }

    public async Task<JsonElement> PassthroughAsync(string serverUrl, string token, string deviceId,
        string method, Action<Utf8JsonWriter>? writeParams, CancellationToken ct)
    {
        var url = IsTrustedCloudUrl(serverUrl) ? serverUrl : DefaultServerUrl;
        var innerRequest = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("method", method);
            if (writeParams is not null)
            {
                w.WriteStartObject("params");
                writeParams(w);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        });

        var envelope = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("method", "passthrough");
            w.WriteStartObject("params");
            w.WriteString("deviceId", deviceId);
            w.WriteString("requestData", innerRequest);
            w.WriteEndObject();
            w.WriteEndObject();
        });

        using var doc = await PostAsync(url, token, envelope, ct).ConfigureAwait(false);
        if (ErrorCode(doc.RootElement) != 0)
            throw new InvalidOperationException("TP-Link Cloud passthrough failed");

        if (!doc.RootElement.TryGetProperty("result", out var result)
            || !result.TryGetProperty("responseData", out var data))
            throw new InvalidOperationException("TP-Link Cloud response was incomplete");

        JsonElement inner;
        if (data.ValueKind == JsonValueKind.String)
        {
            using var innerDoc = JsonDocument.Parse(data.GetString()!);
            inner = innerDoc.RootElement.Clone();
        }
        else
        {
            inner = data.Clone();
        }

        if (ErrorCode(inner) != 0)
            throw new InvalidOperationException("Tapo device rejected cloud command");

        return inner.TryGetProperty("result", out var innerResult) ? innerResult.Clone() : default;
    }

    internal static bool IsTrustedCloudUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        return uri.Host.Equals("tplinkcloud.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".tplinkcloud.com", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<JsonDocument> PostAsync(string baseUrl, string? token, string jsonBody, CancellationToken ct)
    {
        var url = string.IsNullOrEmpty(token) ? baseUrl : $"{baseUrl.TrimEnd('/')}?token={Uri.EscapeDataString(token)}";
        using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    private static int ErrorCode(JsonElement root) =>
        root.TryGetProperty("error_code", out var code) && code.TryGetInt32(out var value) ? value : -1;

    private static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static string DecodeName(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            return string.IsNullOrWhiteSpace(decoded) ? fallback : decoded;
        }
        catch (FormatException)
        {
            return raw;
        }
    }

    private static string WriteJson(Action<Utf8JsonWriter> write)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output)) write(writer);
        return Encoding.UTF8.GetString(output.ToArray());
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}

/// <summary>Per-bulb ITapoClient backed by TP-Link Cloud passthrough.</summary>
internal sealed class TapoCloudClient(TapoCloudApi api, string serverUrl, string token, string deviceId) : ITapoClient
{
    public Task<JsonElement> CallAsync(string method, Action<Utf8JsonWriter>? writeParams, CancellationToken ct) =>
        api.PassthroughAsync(serverUrl, token, deviceId, method, writeParams, ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
