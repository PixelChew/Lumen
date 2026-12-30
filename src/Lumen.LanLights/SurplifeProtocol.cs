using System.Net;
using System.Text;
using Lumen.Core;

namespace Lumen.LanLights;

/// <summary>Legacy, checksummed Magic Home 9-byte RGBCW Wi-Fi protocol. Wrapped/extended and BLE variants are excluded.</summary>
internal sealed class SurplifeProtocol : ILanProtocol
{
    public Task<IReadOnlyList<FoundLight>> DiscoverAsync(CancellationToken ct) =>
        LanWire.DiscoverAsync(IPAddress.Broadcast, 48899, Encoding.ASCII.GetBytes("HF-A11ASSISTHREAD"), ParseDiscovery, ct, sourcePort: 48899);

    internal static FoundLight? ParseDiscovery(string text, IPAddress sender)
    {
        var parts = text.Trim().Split(',');
        if (!LanSearch.IsPrivate(sender) || parts.Length < 3 || !IPAddress.TryParse(parts[0], out var ip) || !ip.Equals(sender)
            || parts[1].Length != 12 || !parts[1].All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(parts[2])) return null;
        var id = parts[1].ToLowerInvariant();
        return new FoundLight(sender, new Bulb(id, "Surplife " + id[^6..], parts[2], ""));
    }

    public async Task<LightState> ReadAsync(FoundLight device, CancellationToken ct)
    {
        using var client = await LanWire.ConnectAsync(device.Address, 5577, ct).ConfigureAwait(false);
        return await ReadStateAsync(client.GetStream(), ct).ConfigureAwait(false);
    }

    public async Task<LightState> ApplyAsync(FoundLight device, LightChange change, CancellationToken ct)
    {
        using var client = await LanWire.ConnectAsync(device.Address, 5577, ct).ConfigureAwait(false);
        var stream = client.GetStream();
        var before = await ReadStateAsync(stream, ct).ConfigureAwait(false);
        var desiredOn = change.IsOn ?? before.IsOn;
        var style = change.Colour is not null || change.Warmth is not null || change.Brightness is not null;
        // A level write can wake a legacy device. Do not flash an off light to change its saved appearance.
        if (style && !desiredOn && !before.IsOn) throw new InvalidOperationException("Turn the Surplife bulb on before changing its appearance");
        if (desiredOn && !before.IsOn) await stream.WriteAsync(Frame([0x71, 0x23, 0x0f]), ct).ConfigureAwait(false);
        if (style) await stream.WriteAsync(Levels(before, change), ct).ConfigureAwait(false);
        if (!desiredOn && before.IsOn) await stream.WriteAsync(Frame([0x71, 0x24, 0x0f]), ct).ConfigureAwait(false);
        var after = await ReadStateAsync(stream, ct).ConfigureAwait(false);
        if (after.IsOn != desiredOn) throw new InvalidOperationException("Surplife power did not change");
        if (style && (change.Colour is not null && after.Mode != LightMode.Colour || change.Warmth is not null && after.Mode != LightMode.White))
            throw new InvalidOperationException("Surplife did not accept the colour mode");
        return after;
    }

    internal static byte[] Frame(byte[] bytes) => [.. bytes, (byte)(bytes.Sum(x => (int)x) & 255)];
    internal static bool ValidChecksum(byte[] bytes) => bytes.Length > 1 && (bytes.Take(bytes.Length - 1).Sum(x => (int)x) & 255) == bytes[^1];

    private static async Task<LightState> ReadStateAsync(Stream stream, CancellationToken ct)
    {
        await stream.WriteAsync(new byte[] { 0x81, 0x8a, 0x8b, 0x96 }, ct).ConfigureAwait(false);
        var head = new byte[1];
        while (true)
        {
            await stream.ReadExactlyAsync(head, ct).ConfigureAwait(false);
            if (head[0] == 0x81)
            {
                var state = new byte[14]; state[0] = head[0];
                await stream.ReadExactlyAsync(state.AsMemory(1), ct).ConfigureAwait(false);
                return ParseState(state);
            }
            // A legacy 4-byte power acknowledgement can precede the requested state frame.
            if (head[0] is not (0x00 or 0x01 or 0x0f or 0xf0)) throw new InvalidOperationException("Unsupported Surplife framing");
            var ack = new byte[4]; ack[0] = head[0];
            await stream.ReadExactlyAsync(ack.AsMemory(1), ct).ConfigureAwait(false);
            if (ack[1] != 0x71 || !ValidChecksum(ack)) throw new InvalidOperationException("Invalid Surplife acknowledgement");
        }
    }

    internal static LightState ParseState(byte[] state)
    {
        if (state.Length != 14 || state[0] != 0x81 || state[1] is not (0x07 or 0x35) || state[2] is not (0x23 or 0x24)
            || state[3] != 0x61 || state[12] is not (0xf0 or 0x0f) || !ValidChecksum(state))
            throw new InvalidOperationException("Unsupported Surplife model, mode or framing");
        var isWhite = state[12] == 0x0f;
        var max = Math.Max(state[6], Math.Max(state[7], state[8]));
        var white = state[9] + state[11];
        var level = isWhite ? white : max;
        return new LightState(state[2] == 0x23, LanWire.Percent(level * 100d / 255d), isWhite ? LightMode.White : LightMode.Colour,
            max == 0 ? (byte)0 : LanWire.ToByte(state[6] * 255d / max), max == 0 ? (byte)0 : LanWire.ToByte(state[7] * 255d / max),
            max == 0 ? (byte)0 : LanWire.ToByte(state[8] * 255d / max), white == 0 ? 50 : (int)Math.Round(state[11] * 100d / white));
    }

    internal static byte[] Levels(LightState before, LightChange change)
    {
        var level = Math.Clamp(change.Brightness ?? before.Brightness, 1, 100) / 100d;
        var white = change.Warmth is not null || change.Colour is null && before.Mode == LightMode.White;
        if (white)
        {
            var cool = Math.Clamp(change.Warmth ?? before.Warmth, 0, 100) / 100d;
            return Frame([0x31, 0, 0, 0, LanWire.ToByte(255 * level * (1 - cool)), LanWire.ToByte(255 * level * cool), 0x0f, 0x0f]);
        }
        var (r,g,b) = change.Colour ?? (before.R, before.G, before.B);
        var max = Math.Max(r, Math.Max(g,b)); var scale = max == 0 ? 0 : 255d * level / max;
        return Frame([0x31,LanWire.ToByte(r*scale),LanWire.ToByte(g*scale),LanWire.ToByte(b*scale),0,0,0xf0,0x0f]);
    }
}
