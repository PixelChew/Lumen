using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>The optional Tapo provider. It signs in with the Tapo account to bulbs found on the home network.
/// What it saves is kept in the same OS-encrypted store as Meross, and holds no addresses.</summary>
public sealed class TapoConnection : ILocalBulbSetup, IAsyncDisposable
{
    private const string SecretName = "tapo-lan";
    private readonly ISecretStore _secrets;
    private readonly Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> _search;
    private readonly Func<TapoFound, byte[], ITapoClient> _connect;
    private readonly byte[] _auth = [];
    private readonly TapoBulbService _bulbs;
    private Entry[] _saved = [];

    private sealed record Entry(string DiscoveryId, Bulb Bulb);

    public TapoConnection(ISecretStore secrets)
        : this(secrets, TapoDiscovery.SearchAsync, (found, auth) => new KlapClient(found.Address, auth, port: found.Port)) { }

    internal TapoConnection(ISecretStore secrets, Func<CancellationToken, Task<IReadOnlyList<TapoFound>>> search,
        Func<TapoFound, byte[], ITapoClient> connect)
    {
        _secrets = secrets;
        _search = search;
        _connect = connect;
        try
        {
            if (secrets.Read(SecretName) is { } saved)
            {
                using var document = JsonDocument.Parse(saved);
                var root = document.RootElement;
                var auth = Convert.FromBase64String(root.GetProperty("credential").GetString()!);
                var entries = ReadEntries(root);
                if (entries.Length == 0 || entries.Select(e => e.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length
                    || auth.Length != 32)
                    throw new InvalidOperationException("Invalid Tapo connection");
                (_auth, _saved) = (auth, entries);
            }
        }
        // No credentials or vendor response bodies in the activity log.
        catch (Exception) { Log.Warning("Tapo", "Could not read the saved Tapo connection"); }

        _bulbs = new TapoBulbService(_saved.Select(e => new TapoBulbService.Device(e.Bulb, e.DiscoveryId)),
            _search, found => _connect(found, _auth));
    }

    public IBulbService Bulbs => _bulbs;
    public int LightCount => _saved.Length;

    public async Task<string?> ConfigureAsync(string username, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return "Enter your Tapo account email and password.";

        var auth = KlapSession.AuthHash(username.Trim(), password);
        try
        {
            var found = (await _search(ct).ConfigureAwait(false)).Where(f => f.IsColourBulb).DistinctBy(f => f.Id).ToArray();
            if (found.Length == 0) return "No Tapo colour bulbs found. Check they're on and on the same Wi-Fi as this tablet.";
            var usable = found.Where(f => f.SpeaksKlap).ToArray();
            if (usable.Length == 0) return "Turn on Third-Party Compatibility in the Tapo app, under Me then Third-Party Services, and try again.";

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
            if (entries.Length == 0) return "Couldn't sign in to your Tapo bulbs. Use the same email and password as the Tapo app, including capitals.";
            // A bulb switched off at the wall stays saved, so searching again never loses one.
            entries = [.. entries, .. _saved.Where(s => !entries.Any(e => e.Bulb.Id == s.Bulb.Id || e.DiscoveryId == s.DiscoveryId))];
            ct.ThrowIfCancellationRequested();
            _secrets.Write(SecretName, WriteConfiguration(entries, auth));
            _saved = entries;
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return "Couldn't search for Tapo bulbs. Your existing connection hasn't changed."; }
        finally { CryptographicOperations.ZeroMemory(auth); }
    }

    public void Forget()
    {
        _secrets.Delete(SecretName);
        _saved = [];
    }

    private static Entry[] ReadEntries(JsonElement root)
    {
        var entries = new List<Entry>();
        foreach (var node in root.GetProperty("devices").EnumerateArray())
        {
            var id = node.GetProperty("id").GetString();
            var discoveryId = node.GetProperty("discoveryId").GetString();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(discoveryId)) throw new InvalidOperationException("Invalid Tapo ID");
            entries.Add(new Entry(discoveryId, new Bulb(id, node.GetProperty("name").GetString() ?? "Tapo bulb",
                node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? "")));
        }
        return [.. entries];
    }

    private static string WriteConfiguration(IEnumerable<Entry> entries, byte[] auth)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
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

    public async ValueTask DisposeAsync()
    {
        await _bulbs.DisposeAsync().ConfigureAwait(false);
        CryptographicOperations.ZeroMemory(_auth);
    }
}
