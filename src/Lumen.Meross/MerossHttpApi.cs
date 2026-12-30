using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>Meross's web service: signing in and out, and listing the bulbs.</summary>
internal sealed class MerossHttpApi(HttpClient http)
{
    public const string FirstBase = "https://iotx-ap.meross.com";

    // The same client name and version that worked in the tests on the real account.
    private const string AppType = "MerossIOT";
    private const string AppVersion = "0.4.10.4";

    private readonly string _clientId = Guid.NewGuid().ToString("N");

    /// <summary>Signs in, following one move to another region if Meross asks for it.</summary>
    public async Task<(SignInResult Result, MerossSession? Session)> SignInAsync(
        string email, string password, string? code, CancellationToken ct)
    {
        var details = new SignInParams
        {
            Email = email.Trim(),
            Password = MerossSigning.Md5Hex(password),
            MobileInfo = new ClientInfo { Uuid = _clientId },
            MfaCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
        };

        var apiBase = FirstBase;
        for (var moved = false; ; moved = true)
        {
            HttpReply reply;
            try
            {
                reply = await PostAsync(apiBase, "/v1/Auth/signIn", details, MerossJson.Default.SignInParams, null, ct)
                    .ConfigureAwait(false);
            }
            catch (MerossException)
            {
                return (SignInResult.NoConnection, null);
            }

            switch (reply.ApiStatus)
            {
                case 0:
                    var session = ReadSession(reply.Data, apiBase);
                    return session is null ? (SignInResult.NoConnection, null) : (SignInResult.Success, session);
                case 1030 when !moved && MerossAddress.HttpBase(Read(reply.Data, MerossJson.Default.SignInData)?.Domain) is { } next:
                    apiBase = next;
                    continue;
                case 1000 or 1001 or 1002 or 1003 or 1004 or 1005 or 1006 or 1008:
                    return (SignInResult.WrongDetails, null);
                case 1033:
                    return (SignInResult.CodeNeeded, null);
                case 1032:
                    return (SignInResult.WrongCode, null);
                default:
                    // Includes "too many sign ins" and "too often". The shared contract has no result for those.
                    return (SignInResult.NoConnection, null);
            }
        }
    }

    /// <summary>Asks Meross whether the saved sign in still works. Throws if it has expired.</summary>
    public async Task CheckAsync(MerossSession session, CancellationToken ct) =>
        ThrowIfFailed(await PostAsync(session.ApiBase, "/v1/log/user", new LogParams { Uuid = _clientId },
            MerossJson.Default.LogParams, session.Token, ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(MerossSession session, CancellationToken ct)
    {
        var reply = await PostAsync(session.ApiBase, "/v1/Device/devList", new EmptyParams(),
            MerossJson.Default.EmptyParams, session.Token, ct).ConfigureAwait(false);
        ThrowIfFailed(reply);
        return Read(reply.Data, MerossJson.Default.DeviceInfoArray)
            ?? throw new MerossException(MerossProblem.NoConnection);
    }

    public async Task SignOutAsync(MerossSession session, CancellationToken ct) =>
        ThrowIfFailed(await PostAsync(session.ApiBase, "/v1/Profile/logout", new EmptyParams(),
            MerossJson.Default.EmptyParams, session.Token, ct).ConfigureAwait(false));

    private static void ThrowIfFailed(HttpReply reply)
    {
        if (reply.ApiStatus == 0) return;
        Log.Warning("Meross", $"Meross refused a request with code {reply.ApiStatus}");
        throw new MerossException(reply.ApiStatus is 1019 or 1022 or 1200
            ? MerossProblem.SignInExpired
            : MerossProblem.Refused);
    }

    private static MerossSession? ReadSession(JsonElement data, string apiBase)
    {
        var details = Read(data, MerossJson.Default.SignInData);
        var userId = details?.Userid.ToString();
        if (details is null || string.IsNullOrEmpty(details.Token) || string.IsNullOrEmpty(details.Key)
            || string.IsNullOrEmpty(userId)) return null;
        return new MerossSession
        {
            Token = details.Token,
            Key = details.Key,
            UserId = userId,
            ApiBase = MerossAddress.HttpBase(details.Domain) ?? apiBase,
            MqttDomain = details.MqttDomain,
        };
    }

    private static T? Read<T>(JsonElement element, JsonTypeInfo<T> type) where T : class
    {
        if (element.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) return null;
        try { return element.Deserialize(type); }
        catch (JsonException) { return null; }
    }

    private async Task<HttpReply> PostAsync<T>(
        string apiBase, string path, T details, JsonTypeInfo<T> type, string? token, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(details, type));
        var nonce = MerossSigning.NewNonce();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var body = JsonSerializer.SerializeToUtf8Bytes(new HttpEnvelope
        {
            Params = encoded,
            Sign = MerossSigning.SignHttp(now, nonce, encoded),
            Timestamp = now,
            Nonce = nonce,
        }, MerossJson.Default.HttpEnvelope);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, apiBase + path);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.TryAddWithoutValidation("Authorization", token is null ? "Basic" : "Basic " + token);
            request.Headers.TryAddWithoutValidation("vender", "meross");
            request.Headers.TryAddWithoutValidation("AppVersion", AppVersion);
            request.Headers.TryAddWithoutValidation("AppType", AppType);
            request.Headers.TryAddWithoutValidation("AppLanguage", "EN");
            request.Headers.TryAddWithoutValidation("User-Agent", $"{AppType}/{AppVersion}");

            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warning("Meross", $"Meross answered with error {(int)response.StatusCode}");
                throw new MerossException(MerossProblem.NoConnection);
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize(bytes, MerossJson.Default.HttpReply)
                ?? throw new MerossException(MerossProblem.NoConnection);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // Only the kind of error. The details can name the address.
            Log.Warning("Meross", $"Could not reach Meross: {e.GetType().Name}");
            throw new MerossException(MerossProblem.NoConnection);
        }
    }
}
