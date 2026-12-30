using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>The optional Tapo provider. A configuration is replaced only after every entered bulb has
/// authenticated and reported its identity. It is kept in the same OS-encrypted store as Meross.</summary>
public sealed class TapoConnection : ILocalBulbSetup, IAsyncDisposable
{
    private const string SecretName = "tapo-lan";
    private readonly ISecretStore _secrets;
    private readonly TapoBulbService _bulbs;

    private sealed record Entry(IPAddress Address, Bulb Bulb);

    public TapoConnection(ISecretStore secrets)
    {
        _secrets = secrets;
        var devices = new List<TapoBulbService.Device>();
        var addresses = new List<string>();
        var auth = Array.Empty<byte>();
        try
        {
            if (secrets.Read(SecretName) is { } saved)
            {
                using var document = JsonDocument.Parse(saved);
                var root = document.RootElement;
                auth = Convert.FromBase64String(root.GetProperty("credential").GetString()!);
                var entries = ReadEntries(root);
                if (entries.Count == 0 || entries.Select(e => e.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != entries.Count
                    || auth.Length != 32)
                    throw new InvalidOperationException("Invalid Tapo connection");
                foreach (var entry in entries)
                {
                    devices.Add(new TapoBulbService.Device(entry.Bulb, new KlapClient(entry.Address, auth)));
                    addresses.Add(entry.Address.ToString());
                }
            }
        }
        catch (Exception)
        {
            // No credentials, addresses or vendor response bodies in the activity log.
            foreach (var device in devices) _ = device.Client.DisposeAsync();
            devices.Clear();
            addresses.Clear();
            Log.Warning("Tapo", "Could not read the saved Tapo connection");
        }
        finally { CryptographicOperations.ZeroMemory(auth); }

        Addresses = string.Join(", ", addresses);
        _bulbs = new TapoBulbService(devices);
    }

    public IBulbService Bulbs => _bulbs;
    public string Addresses { get; private set; }

    public async Task<string?> ConfigureAsync(string addresses, string username, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return "Enter your Tapo account email and password.";
        var parts = addresses.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return "Enter at least one bulb IP address.";
        var hosts = new List<IPAddress>();
        foreach (var part in parts)
        {
            if (!IPAddress.TryParse(part, out var host) || !TapoAddress.IsPrivate(host) || part != host.ToString())
                return "Enter private IPv4 addresses, for example 192.168.1.42.";
            if (!hosts.Contains(host)) hosts.Add(host);
        }

        var auth = KlapSession.AuthHash(username.Trim(), password);
        try
        {
            // Bound concurrent handshakes by the available processors, not the number of bulbs.
            var entries = new Entry[hosts.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, hosts.Count), ct, async (i, token) =>
            {
                var host = hosts[i];
                await using var client = new KlapClient(host, auth);
                var data = await client.CallAsync("get_device_info", null, token).ConfigureAwait(false);
                entries[i] = new Entry(host, TapoLight.Read(data).Bulb);
            }).ConfigureAwait(false);
            if (entries.Select(e => e.Bulb.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
                return "The same light answered more than once.";
            ct.ThrowIfCancellationRequested();
            _secrets.Write(SecretName, WriteConfiguration(entries, auth));
            Addresses = string.Join(", ", hosts);
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return "Could not connect to every Tapo bulb. Check the account, IP addresses, and supported firmware. Your existing connection has not been replaced.";
        }
        finally { CryptographicOperations.ZeroMemory(auth); }
    }

    public void Forget()
    {
        _secrets.Delete(SecretName);
        Addresses = "";
    }

    private static List<Entry> ReadEntries(JsonElement root)
    {
        var entries = new List<Entry>();
        foreach (var node in root.GetProperty("devices").EnumerateArray())
        {
            var host = IPAddress.Parse(node.GetProperty("address").GetString()!);
            if (!TapoAddress.IsPrivate(host)) throw new InvalidOperationException("Invalid Tapo address");
            var id = node.GetProperty("id").GetString();
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("Invalid Tapo ID");
            entries.Add(new Entry(host, new Bulb(id, node.GetProperty("name").GetString() ?? "Tapo bulb",
                node.GetProperty("model").GetString() ?? "", node.GetProperty("firmware").GetString() ?? "")));
        }
        return entries;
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
                writer.WriteString("address", entry.Address.ToString());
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

    public ValueTask DisposeAsync() => _bulbs.DisposeAsync();
}
