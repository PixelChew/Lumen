using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>Yeelight's published third-party control protocol for full-colour LAN-enabled devices.</summary>
internal sealed class YeelightProtocol : ILanProtocol
{
    private static readonly byte[] Discover = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1982\r\nMAN: \"ssdp:discover\"\r\nST: wifi_bulb\r\n\r\n");
    private static readonly string[] Properties = ["power", "bright", "color_mode", "rgb", "ct", "hue", "sat"];

    public Task<IReadOnlyList<FoundLight>> DiscoverAsync(CancellationToken ct) =>
        LanWire.DiscoverAsync(IPAddress.Parse("239.255.255.250"), 1982, Discover, ParseDiscovery, ct);

    internal static FoundLight? ParseDiscovery(string text, IPAddress sender)
    {
        if (!LanSearch.IsPrivate(sender)) return null;
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0] != "HTTP/1.1 200 OK") return null;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var i = line.IndexOf(':');
            if (i > 0) fields.TryAdd(line[..i].Trim(), line[(i + 1)..].Trim());
        }
        if (!fields.TryGetValue("Location", out var location) || !Uri.TryCreate(location, UriKind.Absolute, out var uri)
            || uri.Scheme != "yeelight" || uri.Port != 55443 || !IPAddress.TryParse(uri.Host, out var ip) || !ip.Equals(sender)
            || !fields.TryGetValue("id", out var id) || !id.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || !ulong.TryParse(id.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var serial)
            || !fields.TryGetValue("support", out var support)) return null;
        var methods = support.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (!new[] { "get_prop", "set_power", "set_bright", "set_rgb", "set_ct_abx" }.All(methods.Contains)) return null;
        return new FoundLight(sender, new Bulb(serial.ToString("x16", CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(fields.GetValueOrDefault("name")) ? "Yeelight " + serial.ToString("x", CultureInfo.InvariantCulture) : fields["name"],
            fields.GetValueOrDefault("model", "Yeelight"), fields.GetValueOrDefault("fw_ver", "")));
    }

    public async Task<LightState> ReadAsync(FoundLight device, CancellationToken ct)
    {
        using var client = await LanWire.ConnectAsync(device.Address, 55443, ct).ConfigureAwait(false);
        return await ReadStateAsync(client.GetStream(), 1, ct).ConfigureAwait(false);
    }

    public async Task<LightState> ApplyAsync(FoundLight device, LightChange change, CancellationToken ct)
    {
        using var client = await LanWire.ConnectAsync(device.Address, 55443, ct).ConfigureAwait(false);
        var stream = client.GetStream();
        var number = 1;
        var before = await ReadStateAsync(stream, number++, ct).ConfigureAwait(false);
        var desiredOn = change.IsOn ?? before.IsOn;
        if (!desiredOn && !before.IsOn && (change.Colour is not null || change.Warmth is not null || change.Brightness is not null))
            throw new InvalidOperationException("Turn the Yeelight on before changing its appearance");
        if (change.IsOn == true && !before.IsOn) await CommandAsync(stream, number++, "set_power", w => { w.WriteStringValue("on"); Effect(w); }, ct).ConfigureAwait(false);
        if (change.Colour is { } rgb) await CommandAsync(stream, number++, "set_rgb", w => { w.WriteNumberValue((rgb.R << 16) | (rgb.G << 8) | rgb.B); Effect(w); }, ct).ConfigureAwait(false);
        if (change.Warmth is { } warmth) await CommandAsync(stream, number++, "set_ct_abx", w => { w.WriteNumberValue(1700 + 48 * Math.Clamp(warmth, 0, 100)); Effect(w); }, ct).ConfigureAwait(false);
        if (change.Brightness is { } level) await CommandAsync(stream, number++, "set_bright", w => { w.WriteNumberValue(Math.Clamp(level, 1, 100)); Effect(w); }, ct).ConfigureAwait(false);
        if (!desiredOn && before.IsOn) await CommandAsync(stream, number++, "set_power", w => { w.WriteStringValue("off"); Effect(w); }, ct).ConfigureAwait(false);
        var after = await ReadStateAsync(stream, number, ct).ConfigureAwait(false);
        if (after.IsOn != desiredOn) throw new InvalidOperationException("Yeelight power did not change");
        return after;
    }

    private static void Effect(Utf8JsonWriter writer) { writer.WriteStringValue("sudden"); writer.WriteNumberValue(0); }
    private static async Task<LightState> ReadStateAsync(Stream stream, int number, CancellationToken ct) =>
        ParseState(await ExchangeAsync(stream, number, "get_prop", w => { foreach (var p in Properties) w.WriteStringValue(p); }, ct).ConfigureAwait(false));

    private static async Task CommandAsync(Stream stream, int number, string method, Action<Utf8JsonWriter> args, CancellationToken ct)
    {
        var values = await ExchangeAsync(stream, number, method, args, ct).ConfigureAwait(false);
        if (values.Length != 1 || values[0] != "ok") throw new InvalidOperationException("Yeelight rejected the change");
    }

    internal static byte[] Encode(int id, string method, Action<Utf8JsonWriter> args)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject(); writer.WriteNumber("id", id); writer.WriteString("method", method);
            writer.WriteStartArray("params"); args(writer); writer.WriteEndArray(); writer.WriteEndObject();
        }
        output.Write("\r\n"u8);
        return output.ToArray();
    }

    private static async Task<string[]> ExchangeAsync(Stream stream, int id, string method, Action<Utf8JsonWriter> args, CancellationToken ct)
    {
        await stream.WriteAsync(Encode(id, method, args), ct).ConfigureAwait(false);
        var buffer = new byte[8192]; var one = new byte[1];
        while (true)
        {
            var n = 0;
            do
            {
                if (n == buffer.Length || await stream.ReadAsync(one, ct).ConfigureAwait(false) == 0) throw new IOException("Invalid Yeelight response");
                buffer[n++] = one[0];
            } while (one[0] != (byte)'\n');
            using var json = JsonDocument.Parse(buffer.AsMemory(0, n));
            var root = json.RootElement;
            if (root.TryGetProperty("method", out var notification) && notification.GetString() == "props") continue;
            if (!root.TryGetProperty("id", out var returned) || returned.GetInt32() != id || !root.TryGetProperty("result", out var result))
                throw new InvalidOperationException("Yeelight rejected the request");
            return [.. result.EnumerateArray().Select(x => x.GetString() ?? "")];
        }
    }

    internal static LightState ParseState(string[] p)
    {
        if (p.Length != Properties.Length || p[0] is not ("on" or "off") || !int.TryParse(p[1], out var bright) || bright is < 1 or > 100
            || !int.TryParse(p[2], out var mode) || mode is < 1 or > 3) throw new InvalidOperationException("Unsupported Yeelight state");
        var validRgb = int.TryParse(p[3], out var rgb); var validCt = int.TryParse(p[4], out var kelvin);
        if (mode == 1 && (!validRgb || rgb is < 0 or > 0xFFFFFF) || mode == 2 && (!validCt || kelvin is < 1700 or > 6500)) throw new InvalidOperationException("Invalid Yeelight state");
        var (r,g,b) = ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        if (mode == 3)
        {
            if (!int.TryParse(p[5], out var hue) || !int.TryParse(p[6], out var saturation) || hue is < 0 or > 359 || saturation is < 0 or > 100) throw new InvalidOperationException("Invalid Yeelight HSV state");
            var h = hue / 60d; var s = saturation / 100d; var x = s * (1 - Math.Abs(h % 2 - 1)); var m = 1 - s;
            var (a,c,d) = (int)h switch { 0 => (s,x,0d), 1 => (x,s,0d), 2 => (0d,s,x), 3 => (0d,x,s), 4 => (x,0d,s), _ => (s,0d,x) };
            (r,g,b) = (LanWire.ToByte((a+m)*255), LanWire.ToByte((c+m)*255), LanWire.ToByte((d+m)*255));
        }
        return new LightState(p[0] == "on", bright, mode == 2 ? LightMode.White : LightMode.Colour, r,g,b, Math.Clamp((int)Math.Round((kelvin-1700)/48d),0,100));
    }
}
