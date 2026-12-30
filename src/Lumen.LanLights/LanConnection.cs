using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>One opt-in LAN provider. Lights are found on the network and saved by identity, never by address.</summary>
public sealed class LanConnection : ILanBulbSetup, IAsyncDisposable
{
    private readonly ISecretStore _store;
    private readonly ILanProtocol _protocol;
    private readonly LanBulbService _bulbs;
    private readonly string _secret;
    private readonly string _notFound;
    private Bulb[] _saved = [];
    public string Id { get; }
    public string Name { get; }
    public string Instructions { get; }
    public int LightCount => _saved.Length;
    public IBulbService Bulbs => _bulbs;

    public static LanConnection Surplife(ISecretStore store) => new(store, new SurplifeProtocol(), "surplife", "Surplife",
        "Experimental. Set up your bulbs in the Surplife app first and give them a still colour or white. Lumen finds them on your Wi-Fi. Bluetooth bulbs and newer light strips don't work.",
        "No Surplife lights found. Check they're on and on the same Wi-Fi as this tablet.");
    public static LanConnection Xiaomi(ISecretStore store) => new(store, new YeelightProtocol(), "xiaomi", "Xiaomi / Yeelight",
        "Experimental. Turn on LAN Control for each colour light in the Yeelight app. Lumen finds them on your Wi-Fi. Other Mi Home devices don't work.",
        "No Yeelight lights found. Check LAN Control is on and they're on the same Wi-Fi as this tablet.");

    internal LanConnection(ISecretStore store, ILanProtocol protocol, string id, string name, string instructions, string notFound)
    {
        (_store, _protocol, Id, Name, Instructions, _notFound) = (store, protocol, id, name, instructions, notFound);
        _secret = "lighting-" + id;
        try
        {
            if (store.Read(_secret) is { } saved)
            {
                using var json = JsonDocument.Parse(saved);
                var bulbs = new List<Bulb>();
                foreach (var node in json.RootElement.EnumerateArray())
                {
                    var identity = node.GetProperty("id").GetString()!;
                    if (string.IsNullOrWhiteSpace(identity) || identity.Contains(':') || bulbs.Any(b => b.Id == identity)) throw new InvalidOperationException("Invalid lighting configuration");
                    bulbs.Add(new Bulb(identity, node.GetProperty("name").GetString() ?? Name, node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? ""));
                }
                _saved = [.. bulbs];
            }
        }
        catch (Exception) { Log.Warning("Lighting", "Could not read a local lighting configuration"); }
        _bulbs = new LanBulbService(protocol, _saved);
    }

    public async Task<string?> ConfigureAsync(CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var found = LanWire.Unambiguous(await _protocol.DiscoverAsync(timeout.Token).ConfigureAwait(false));
            if (found.Count == 0) return _notFound;
            var readable = new Bulb?[found.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, found.Count), ct, async (i, token) =>
            {
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
                probe.CancelAfter(TimeSpan.FromSeconds(8));
                try
                {
                    await _protocol.ReadAsync(found[i], probe.Token).ConfigureAwait(false);
                    readable[i] = found[i].Bulb;
                }
                catch (Exception) when (!token.IsCancellationRequested) { }
            }).ConfigureAwait(false);
            Bulb[] bulbs = [.. readable.OfType<Bulb>()];
            if (bulbs.Length == 0) return "Found lights but couldn't read them. Set them to a still colour or white and try again.";
            // A light switched off at the wall stays saved, so searching again never loses one.
            bulbs = [.. bulbs, .. _saved.Where(s => !bulbs.Any(b => b.Id == s.Id))];
            ct.ThrowIfCancellationRequested();
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output))
            {
                writer.WriteStartArray();
                foreach (var bulb in bulbs)
                {
                    writer.WriteStartObject(); writer.WriteString("id", bulb.Id);
                    writer.WriteString("name", bulb.Name); writer.WriteString("model", bulb.Model); writer.WriteString("firmware", bulb.Firmware); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            _store.Write(_secret, Encoding.UTF8.GetString(output.ToArray()));
            _saved = bulbs;
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return "Couldn't search for lights. Your existing connection hasn't changed."; }
    }

    public void Forget() { _store.Delete(_secret); _saved = []; }
    public ValueTask DisposeAsync() => _bulbs.DisposeAsync();
}
