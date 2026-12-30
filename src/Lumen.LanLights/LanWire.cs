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
    // Only the documented discovery packet is sent. Unselected devices are never controlled.
    internal static async Task<IReadOnlyList<FoundLight>> DiscoverAsync(IPAddress target, int port, byte[] packet,
        Func<string, IPAddress, FoundLight?> parse, CancellationToken ct, int sourcePort = 0)
    {
        var answers = await LanSearch.AskAsync(new IPEndPoint(target, port), packet, sourcePort, ct).ConfigureAwait(false);
        return [.. answers.Select(a => parse(Encoding.UTF8.GetString(a.Data), a.Sender)).OfType<FoundLight>()
            .DistinctBy(f => (f.Bulb.Id, f.Address))];
    }

    // Two lights claiming one identity, or one address, cannot be told apart, so neither is used.
    internal static IReadOnlyList<FoundLight> Unambiguous(IReadOnlyList<FoundLight> found)
    {
        var distinct = found.DistinctBy(f => (f.Bulb.Id, f.Address)).ToArray();
        return [.. distinct.Where(f => distinct.Count(o => o.Bulb.Id == f.Bulb.Id) == 1 && distinct.Count(o => o.Address.Equals(f.Address)) == 1)];
    }

    internal static async Task<TcpClient> ConnectAsync(IPAddress address, int port, CancellationToken ct)
    {
        if (!LanSearch.IsPrivate(address)) throw new InvalidOperationException("Only private IPv4 devices can be controlled");
        var client = new TcpClient(AddressFamily.InterNetwork);
        // Short, so a light that has moved is looked for again while there is still time.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(TimeSpan.FromSeconds(2));
        try { await client.ConnectAsync(address, port, patience.Token).ConfigureAwait(false); return client; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new SocketException((int)SocketError.TimedOut);
        }
        catch { client.Dispose(); throw; }
    }

    internal static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    internal static int Percent(double value) => Math.Clamp((int)Math.Round(value), 1, 100);
}
