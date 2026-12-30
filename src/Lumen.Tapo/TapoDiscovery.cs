using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Tapo;

/// <summary>A TP-Link device that answered the search. It is not trusted until it has accepted the sign in.</summary>
internal sealed record TapoFound(IPAddress Address, string Id, string Type, string Model, string Scheme, int Port)
{
    public bool IsLight => (string.Equals(Type, "SMART.TAPOBULB", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Type, "SMART.TAPOLIGHT", StringComparison.OrdinalIgnoreCase))
        && Model.StartsWith("L", StringComparison.OrdinalIgnoreCase);
    /// <summary>Newer firmware answers another way until Third-Party Compatibility is on in the Tapo app.</summary>
    public bool SpeaksKlap => Scheme == "KLAP";
}

/// <summary>TP-Link's local device search on UDP port 20002. Sends no account details.</summary>
internal static class TapoDiscovery
{
    private const int Port = 20002;

    // Devices expect a public key with the question. Nothing Lumen reads is encrypted with it.
    private static readonly Lazy<byte[]> Probe = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return BuildProbe(rsa.ExportSubjectPublicKeyInfoPem() + "\n", RandomNumberGenerator.GetBytes(4));
    });

    public static async Task<IReadOnlyList<TapoFound>> SearchAsync(CancellationToken ct)
    {
        var probe = await Task.Run(() => Probe.Value, ct).ConfigureAwait(false);
        var answers = await LanSearch.AskAsync(new IPEndPoint(IPAddress.Broadcast, Port), probe, ct: ct).ConfigureAwait(false);
        return [.. answers.Select(a => Parse(a.Data, a.Sender)).OfType<TapoFound>().Distinct()];
    }

    internal static byte[] BuildProbe(string publicKey, byte[] serial)
    {
        using var payload = new MemoryStream();
        using (var writer = new Utf8JsonWriter(payload, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("params");
            writer.WriteString("rsa_key", publicKey);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        var body = payload.ToArray();
        // Version, type, operation, length, flags, padding, serial, checksum.
        var packet = new byte[16 + body.Length];
        packet[0] = 2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), (ushort)body.Length);
        packet[6] = 17;
        serial.AsSpan(0, 4).CopyTo(packet.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12), 0x5A6B7C8D);
        body.CopyTo(packet, 16);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12), Crc32(packet));
        return packet;
    }

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    internal static TapoFound? Parse(byte[] data, IPAddress sender)
    {
        if (data.Length <= 16 || !LanSearch.IsPrivate(sender)) return null;
        try
        {
            using var json = JsonDocument.Parse(data.AsMemory(16));
            if (!json.RootElement.TryGetProperty("result", out var result)) return null;
            var (id, type, model) = (Text(result, "device_id"), Text(result, "device_type"), Text(result, "device_model"));
            if (id.Length == 0 || model.Length == 0) return null;
            var (scheme, port) = ("", 80);
            if (result.TryGetProperty("mgt_encrypt_schm", out var how))
            {
                scheme = Text(how, "encrypt_type");
                if (how.TryGetProperty("http_port", out var number) && number.TryGetInt32(out var value) && value is > 0 and <= 65535) port = value;
                if (how.TryGetProperty("is_support_https", out var https) && https.ValueKind == JsonValueKind.True) scheme = "HTTPS";
            }
            // The address is where the answer came from, never one written inside it.
            return new TapoFound(sender, id, type, model, scheme, port);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    private static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
}
