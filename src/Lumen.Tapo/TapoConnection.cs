using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>The optional Tapo provider. Supports local Wi-Fi discovery (KLAP) or TP-Link Cloud sign-in.
/// What it saves is kept in the same OS-encrypted store as Meross, and holds no plaintext password or IP addresses.</summary>
public sealed class TapoConnection : ILocalBulbSetup, IAsyncDisposable
{
    private const string SecretName = "tapo-lan";
    private readonly ISecretStore _secrets;
    private readonly Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> _search;
    private readonly Func<TapoFound, byte[], ITapoClient> _connect;
    private readonly TapoCloudApi _cloudApi;
    private readonly byte[] _auth = [];
    private readonly TapoBulbService _bulbs;
    private Entry[] _saved = [];
    private TapoConnectionMode _mode = TapoConnectionMode.Local;

    private sealed record Entry(string DiscoveryId, Bulb Bulb, string ServerUrl = "");

    public TapoConnection(ISecretStore secrets)
        : this(secrets, TapoDiscovery.SearchAsync, (found, auth) => new KlapClient(found.Address, auth, port: found.Port), new TapoCloudApi()) { }

    internal TapoConnection(ISecretStore secrets, Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> search,
        Func<TapoFound, byte[], ITapoClient> connect, TapoCloudApi? cloudApi = null)
    {
        _secrets = secrets;
        _search = search;
        _connect = connect;
        _cloudApi = cloudApi ?? new TapoCloudApi();
        var cloudToken = "";
        try
        {
            if (secrets.Read(SecretName) is { } saved)
            {
                using var document = JsonDocument.Parse(saved);
                var root = document.RootElement;
                var mode = root.TryGetProperty("mode", out var modeProp) && modeProp.ValueKind == JsonValueKind.String
                    ? modeProp.GetString() : "local";

                if (string.Equals(mode, "cloud", StringComparison.OrdinalIgnoreCase))
                {
                    var token = root.GetProperty("token").GetString();
                    var entries = ReadCloudEntries(root);
                    if (string.IsNullOrWhiteSpace(token) || entries.Length == 0
                        || entries.Select(e => e.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
                        throw new InvalidOperationException("Invalid Tapo cloud connection");
                    (_mode, cloudToken, _saved) = (TapoConnectionMode.Cloud, token, entries);
                }
                else
                {
                    var auth = Convert.FromBase64String(root.GetProperty("credential").GetString()!);
                    var entries = ReadLocalEntries(root);
                    if (entries.Length == 0 || entries.Select(e => e.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length
                        || auth.Length != 32)
                        throw new InvalidOperationException("Invalid Tapo connection");
                    (_mode, _auth, _saved) = (TapoConnectionMode.Local, auth, entries);
                }
            }
        }
        // No credentials or vendor response bodies in the activity log.
        catch (Exception) { Log.Warning("Tapo", "Could not read the saved Tapo connection"); }

        if (_mode == TapoConnectionMode.Cloud)
        {
            _bulbs = new TapoBulbService(
                _saved.Select(e => new TapoBulbService.Device(e.Bulb, e.Bulb.Id,
                    new TapoCloudClient(_cloudApi, e.ServerUrl, cloudToken, e.Bulb.Id))),
                _search, found => _connect(found, _auth), pollEvery: TimeSpan.FromSeconds(15));
        }
        else
        {
            _bulbs = new TapoBulbService(
                _saved.Select(e => new TapoBulbService.Device(e.Bulb, e.DiscoveryId)),
                _search, found => _connect(found, _auth));
        }
    }

    public IBulbService Bulbs => _bulbs;
    public int LightCount => _saved.Length;
    public bool UsesCloud => _mode == TapoConnectionMode.Cloud;

    public Task<string?> ConfigureAsync(string username, string password, TapoConnectionMode mode = TapoConnectionMode.Local, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return Task.FromResult<string?>("Enter your Tapo account email and password.");

        return mode == TapoConnectionMode.Cloud
            ? ConfigureCloudAsync(username.Trim(), password, ct)
            : ConfigureLocalAsync(username.Trim(), password, ct);
    }

    private async Task<string?> ConfigureLocalAsync(string username, string password, CancellationToken ct)
    {
        var auth = KlapSession.AuthHash(username, password);
        try
        {
            var found = (await _search(ct).ConfigureAwait(false)).Where(f => f.IsLight).DistinctBy(f => f.Id).ToArray();
            if (found.Length == 0) return "No Tapo lights found. Check they're on and on the same Wi-Fi as this tablet, or try TP-Link Cloud.";
            var usable = found.Where(f => f.SpeaksKlap).ToArray();
            if (usable.Length == 0) return "Turn on Third-Party Compatibility in the Tapo app, under Me then Third-Party Services, or try TP-Link Cloud.";

            // Bound concurrent handshakes by the available processors, not the number of bulbs.
            var answered = new Entry?[usable.Length];
            await Parallel.ForEachAsync(Enumerable.Range(0, usable.Length), ct, async (i, token) =>
            {
                await using var client = _connect(usable[i], auth);
                try
                {
                    var data = await client.CallAsync("get_device_info", null, token).ConfigureAwait(false);
                    answered[i] = new Entry(usable[i].Id, TapoLight.Read(data).Bulb);
                }
                // A neighbour's bulb or an unsupported one is left out.
                catch (Exception) when (!token.IsCancellationRequested) { }
            }).ConfigureAwait(false);
            Entry[] entries = [.. answered.OfType<Entry>().DistinctBy(e => e.Bulb.Id)];
            if (entries.Length == 0) return "Couldn't sign in to your Tapo lights. Use the same email and password as the Tapo app, including capitals.";
            // A bulb switched off at the wall stays saved when keeping local mode, so searching again never loses one.
            if (_mode == TapoConnectionMode.Local)
                entries = [.. entries, .. _saved.Where(s => !entries.Any(e => e.Bulb.Id == s.Bulb.Id || e.DiscoveryId == s.DiscoveryId))];
            ct.ThrowIfCancellationRequested();
            _secrets.Write(SecretName, WriteLocalConfiguration(entries, auth));
            _mode = TapoConnectionMode.Local;
            _saved = entries;
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return "Couldn't search for Tapo lights. Your existing connection hasn't changed."; }
        finally { CryptographicOperations.ZeroMemory(auth); }
    }

    private async Task<string?> ConfigureCloudAsync(string username, string password, CancellationToken ct)
    {
        try
        {
            var terminalUuid = Guid.NewGuid().ToString("D");
            var (token, error) = await _cloudApi.LoginAsync(username, password, terminalUuid, ct).ConfigureAwait(false);
            if (error is not null) return error;

            var found = (await _cloudApi.GetLightsAsync(token, ct).ConfigureAwait(false)).DistinctBy(d => d.Bulb.Id).ToArray();
            if (found.Length == 0) return "No Tapo lights found on this TP-Link account.";

            Entry[] entries = [.. found.Select(d => new Entry(d.Bulb.Id, d.Bulb, d.ServerUrl))];
            ct.ThrowIfCancellationRequested();
            _secrets.Write(SecretName, WriteCloudConfiguration(entries, token, terminalUuid));
            _mode = TapoConnectionMode.Cloud;
            _saved = entries;
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return "Couldn't connect to TP-Link Cloud. Your existing connection hasn't changed."; }
    }

    public void Forget()
    {
        _secrets.Delete(SecretName);
        _mode = TapoConnectionMode.Local;
        _saved = [];
    }

    private static Entry[] ReadLocalEntries(JsonElement root)
    {
        var entries = new List<Entry>();
        foreach (var node in root.GetProperty("devices").EnumerateArray())
        {
            var id = node.GetProperty("id").GetString();
            var discoveryId = node.GetProperty("discoveryId").GetString();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(discoveryId)) throw new InvalidOperationException("Invalid Tapo ID");
            entries.Add(new Entry(discoveryId, new Bulb(id, node.GetProperty("name").GetString() ?? "Tapo light",
                node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? "")));
        }
        return [.. entries];
    }

    private static Entry[] ReadCloudEntries(JsonElement root)
    {
        var entries = new List<Entry>();
        foreach (var node in root.GetProperty("devices").EnumerateArray())
        {
            var id = node.GetProperty("id").GetString();
            var serverUrl = node.TryGetProperty("serverUrl", out var urlProp) && urlProp.ValueKind == JsonValueKind.String
                ? urlProp.GetString() : TapoCloudApi.DefaultServerUrl;
            if (string.IsNullOrWhiteSpace(id) || !TapoCloudApi.IsTrustedCloudUrl(serverUrl))
                throw new InvalidOperationException("Invalid Tapo cloud entry");
            entries.Add(new Entry(id, new Bulb(id, node.GetProperty("name").GetString() ?? "Tapo light",
                node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? ""), serverUrl!));
        }
        return [.. entries];
    }

    private static string WriteLocalConfiguration(IEnumerable<Entry> entries, byte[] auth)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("mode", "local");
            writer.WriteBase64String("credential", auth);
            writer.WriteStartArray("devices");
            foreach (var entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("discoveryId", entry.DiscoveryId);
                writer.WriteString("id", entry.Bulb.Id);
                writer.WriteString("name", entry.Bulb.Name);
                writer.WriteString("model", entry.Bulb.Model);
                writer.WriteString("firmware", entry.Bulb.Firmware);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string WriteCloudConfiguration(IEnumerable<Entry> entries, string token, string terminalUuid)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("mode", "cloud");
            writer.WriteString("token", token);
            writer.WriteString("terminalUuid", terminalUuid);
            writer.WriteStartArray("devices");
            foreach (var entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("id", entry.Bulb.Id);
                writer.WriteString("serverUrl", entry.ServerUrl);
                writer.WriteString("name", entry.Bulb.Name);
                writer.WriteString("model", entry.Bulb.Model);
                writer.WriteString("firmware", entry.Bulb.Firmware);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        await _bulbs.DisposeAsync().ConfigureAwait(false);
        _cloudApi.Dispose();
        CryptographicOperations.ZeroMemory(_auth);
    }
}
