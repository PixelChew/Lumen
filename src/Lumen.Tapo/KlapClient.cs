using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Lumen.Tapo;

internal interface ITapoClient : IAsyncDisposable
{
    Task<JsonElement> CallAsync(string method, Action<Utf8JsonWriter>? parameters, CancellationToken ct);
}

/// <summary>One explicitly configured local IP, one isolated session. No internet calls, redirects,
/// credential fallbacks or plaintext passwords. Commands are serialized by the owning bulb service.</summary>
internal sealed class KlapClient : ITapoClient
{
    private readonly HttpClient _http;
    private readonly byte[] _auth;
    private readonly string _terminal = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
    private KlapSession? _session;
    private DateTimeOffset _expires;

    public KlapClient(IPAddress host, byte[] auth, HttpMessageHandler? handler = null)
    {
        if (!TapoAddress.IsPrivate(host)) throw new ArgumentException("Use a private IPv4 device address.", nameof(host));
        if (auth.Length != 32) throw new ArgumentException("Invalid Tapo credential.", nameof(auth));
        _auth = (byte[])auth.Clone();
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = true,
            CookieContainer = new CookieContainer()
        })
        {
            BaseAddress = new Uri($"http://{host}/app/"),
            Timeout = TimeSpan.FromSeconds(5),
            MaxResponseContentBufferSize = 65536,
            DefaultRequestVersion = HttpVersion.Version11
        };
    }

    private async Task<byte[]> PostAsync(string path, byte[] bytes, CancellationToken ct)
    {
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await _http.PostAsync(path, content, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private async Task AuthenticateAsync(CancellationToken ct)
    {
        var local = RandomNumberGenerator.GetBytes(16);
        var challenge = await PostAsync("handshake1", local, ct).ConfigureAwait(false);
        if (challenge.Length != 48) throw new InvalidOperationException("Unsupported Tapo handshake");
        var remote = challenge[..16];
        if (!CryptographicOperations.FixedTimeEquals(challenge.AsSpan(16), KlapSession.Challenge(local, remote, _auth)))
            throw new InvalidOperationException("Tapo authentication failed");
        await PostAsync("handshake2", KlapSession.Challenge(remote, local, _auth), ct).ConfigureAwait(false);
        _session = new KlapSession(local, remote, _auth);
        _expires = DateTimeOffset.UtcNow.AddHours(1); // Reauthenticate well before the usual cookie expiry.
    }

    public async Task<JsonElement> CallAsync(string method, Action<Utf8JsonWriter>? parameters, CancellationToken ct)
    {
        if (_session is null || DateTimeOffset.UtcNow >= _expires) await AuthenticateAsync(ct).ConfigureAwait(false);
        try
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("method", method);
                writer.WriteNumber("request_time_milis", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                writer.WriteString("terminal_uuid", _terminal);
                if (parameters is not null)
                {
                    writer.WriteStartObject("params");
                    parameters(writer);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            var session = _session!;
            var (frame, seq) = session.Encrypt(stream.ToArray());
            var encrypted = await PostAsync("request?seq=" + seq.ToString(CultureInfo.InvariantCulture), frame, ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(session.Decrypt(encrypted, seq));
            var root = document.RootElement;
            if (!root.TryGetProperty("error_code", out var error) || error.GetInt32() != 0)
                throw new InvalidOperationException("Tapo rejected the request");
            return root.TryGetProperty("result", out var result) ? result.Clone() : default;
        }
        catch
        {
            // Never replay a command automatically: the bulb may already have acted. Next read reauthenticates.
            _session = null;
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        CryptographicOperations.ZeroMemory(_auth);
        _session = null;
        return ValueTask.CompletedTask;
    }
}

internal static class TapoAddress
{
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }
}
