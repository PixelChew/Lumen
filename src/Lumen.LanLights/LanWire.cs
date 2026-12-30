using System.Net;
using System.Net.Sockets;
using System.Text;
using Lumen.Core;

namespace Lumen.LanLights;

internal sealed record FoundLight(IPAddress Address, Bulb Bulb);
internal interface ILanProtocol
{
    Task<IReadOnlyList<FoundLight>> DiscoverAsync(CancellationToken ct);
    Task<LightState> ReadAsync(FoundLight device, CancellationToken ct);
    Task<LightState> ApplyAsync(FoundLight device, LightChange change, CancellationToken ct);
}

internal static class LanWire
{
    internal static bool IsPrivate(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31;
    }

    // Only the documented discovery packet is broadcast. Unselected devices are never controlled.
    internal static async Task<IReadOnlyList<FoundLight>> DiscoverAsync(IPAddress target, int port, byte[] packet,
        Func<string, IPAddress, FoundLight?> parse, CancellationToken ct)
    {
        using var socket = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        socket.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(TimeSpan.FromSeconds(3));
        var replies = new Dictionary<(string Id, IPAddress Address), FoundLight>();
        try
        {
            // Repeat discovery within the same short window to tolerate Wi-Fi packet loss.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var phase = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
                phase.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    await socket.SendAsync(packet, new IPEndPoint(target, port), phase.Token).ConfigureAwait(false);
                    while (true)
                    {
                        var result = await socket.ReceiveAsync(phase.Token).ConfigureAwait(false);
                        if (!IsPrivate(result.RemoteEndPoint.Address) || result.Buffer.Length > 8192) continue;
                        var found = parse(Encoding.UTF8.GetString(result.Buffer), result.RemoteEndPoint.Address);
                        if (found is not null) replies[(found.Bulb.Id, found.Address)] = found;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return [.. replies.Values];
    }

    internal static async Task<TcpClient> ConnectAsync(IPAddress address, int port, CancellationToken ct)
    {
        if (!IsPrivate(address)) throw new InvalidOperationException("Only private IPv4 devices can be controlled");
        var client = new TcpClient(AddressFamily.InterNetwork);
        try { await client.ConnectAsync(address, port, ct).ConfigureAwait(false); return client; }
        catch { client.Dispose(); throw; }
    }

    internal static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    internal static int Percent(double value) => Math.Clamp((int)Math.Round(value), 1, 100);
}
