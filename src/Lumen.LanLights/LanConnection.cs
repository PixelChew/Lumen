using System.Net;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>One opt-in LAN provider. Stores device identity and address only after successful validation.</summary>
public sealed class LanConnection : ILanBulbSetup, IAsyncDisposable
{
    private readonly ISecretStore _store;
    private readonly ILanProtocol _protocol;
    private readonly LanBulbService _bulbs;
    private readonly string _secret;
    public string Id { get; }
    public string Name { get; }
    public string Instructions { get; }
    public string Addresses { get; private set; }
    public IBulbService Bulbs => _bulbs;

    public static LanConnection Surplife(ISecretStore store) => new(store, new SurplifeProtocol(), "surplife", "Surplife",
        "Experimental Wi-Fi RGBCW bulbs using the legacy Magic Home protocol. Set up in Surplife first and choose static colour mode. Bluetooth and newer wrapped protocols are not supported. No cloud login is needed.");
    public static LanConnection Xiaomi(ISecretStore store) => new(store, new YeelightProtocol(), "xiaomi", "Xiaomi / Yeelight",
        "Experimental colour bulbs with Yeelight LAN Control enabled in the device app. Other Mi Home devices are not supported. No cloud login is needed.");

    internal LanConnection(ISecretStore store, ILanProtocol protocol, string id, string name, string instructions)
    {
        (_store, _protocol, Id, Name, Instructions) = (store, protocol, id, name, instructions);
        _secret = "lighting-" + id;
        var devices = new List<FoundLight>();
        try
        {
            if (store.Read(_secret) is { } saved)
            {
                using var json = JsonDocument.Parse(saved);
                foreach (var node in json.RootElement.EnumerateArray())
                {
                    var ip = IPAddress.Parse(node.GetProperty("address").GetString()!);
                    var identity = node.GetProperty("id").GetString()!;
                    if (!LanWire.IsPrivate(ip) || string.IsNullOrWhiteSpace(identity) || identity.Contains(':') || devices.Any(d => d.Bulb.Id == identity || d.Address.Equals(ip))) throw new InvalidOperationException("Invalid lighting configuration");
                    devices.Add(new FoundLight(ip, new Bulb(identity, node.GetProperty("name").GetString() ?? Name, node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? "")));
                }
            }
        }
        catch (Exception) { devices.Clear(); Log.Warning("Lighting", "Could not read a local lighting configuration"); }
        Addresses = string.Join(", ", devices.Select(d => d.Address));
        _bulbs = new LanBulbService(protocol, devices);
    }

    public async Task<string?> ConfigureAsync(string addresses, CancellationToken ct = default)
    {
        var hosts = new HashSet<IPAddress>();
        foreach (var part in addresses.Split([',',';',' ','\n','\r','\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IPAddress.TryParse(part, out var host) || !LanWire.IsPrivate(host) || host.ToString() != part) return "Enter private IPv4 addresses, for example 192.168.1.42.";
            hosts.Add(host);
        }
        if (hosts.Count == 0) return "Enter at least one bulb IP address.";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var discovered = await _protocol.DiscoverAsync(timeout.Token).ConfigureAwait(false);
            var selected = discovered.Where(d => hosts.Contains(d.Address)).ToArray();
            if (selected.Length != hosts.Count || selected.Select(d => d.Address).Distinct().Count() != hosts.Count || selected.Select(d => d.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != hosts.Count) return "Not every address reported a compatible light. Check the brand app and network.";
            await Parallel.ForEachAsync(selected, ct, async (d, token) =>
            {
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
                probe.CancelAfter(TimeSpan.FromSeconds(8));
                await _protocol.ReadAsync(d, probe.Token).ConfigureAwait(false);
            }).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output))
            {
                writer.WriteStartArray();
                foreach (var d in selected)
                {
                    writer.WriteStartObject(); writer.WriteString("address", d.Address.ToString()); writer.WriteString("id", d.Bulb.Id);
                    writer.WriteString("name", d.Bulb.Name); writer.WriteString("model", d.Bulb.Model); writer.WriteString("firmware", d.Bulb.Firmware); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            _store.Write(_secret, Encoding.UTF8.GetString(output.ToArray()));
            Addresses = string.Join(", ", selected.Select(d => d.Address));
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return "Could not verify every light. Your existing connection has not been replaced."; }
    }

    public void Forget() { _store.Delete(_secret); Addresses = ""; }
    public ValueTask DisposeAsync() => _bulbs.DisposeAsync();
}
