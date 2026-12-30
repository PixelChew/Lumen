using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Lumen.Core;

/// <summary>Finds lights on the home network by asking from every network adapter and listening for answers.
/// It only asks. Nothing on a device is changed.</summary>
public static class LanSearch
{
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31;
    }

    /// <summary>Sends the question three times and gathers what private addresses say for about three seconds.</summary>
    /// <param name="sourcePort">Some devices only answer a particular port. Another is used if it is taken.</param>
    public static Task<IReadOnlyList<(IPAddress Sender, byte[] Data)>> AskAsync(IPEndPoint target, byte[] question,
        int sourcePort = 0, CancellationToken ct = default) => Task.Run(async () =>
    {
        var answers = await Task.WhenAll(Adapters().Select(local => AskFromAsync(local, target, question, sourcePort, ct))).ConfigureAwait(false);
        IReadOnlyList<(IPAddress Sender, byte[] Data)> all = [.. answers.SelectMany(a => a)];
        return all;
    }, ct);

    // A broadcast only leaves by one adapter, so a tablet with several has to ask from each.
    private static IPAddress[] Adapters()
    {
        try
        {
            IPAddress[] found = [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(IsPrivate)];
            if (found.Length > 0) return found;
        }
        catch (NetworkInformationException) { }
        return [IPAddress.Any];
    }

    private static async Task<List<(IPAddress Sender, byte[] Data)>> AskFromAsync(IPAddress local, IPEndPoint target,
        byte[] question, int sourcePort, CancellationToken ct)
    {
        var answers = new List<(IPAddress Sender, byte[] Data)>();
        try
        {
            using var socket = Open(local, sourcePort);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await socket.SendAsync(question, target, ct).ConfigureAwait(false);
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pause.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    while (true)
                    {
                        var answer = await socket.ReceiveAsync(pause.Token).ConfigureAwait(false);
                        if (IsPrivate(answer.RemoteEndPoint.Address) && answer.Buffer.Length <= 8192)
                            answers.Add((answer.RemoteEndPoint.Address, answer.Buffer));
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        // One adapter that cannot be used never stops the others.
        catch (SocketException) { }
        return answers;
    }

    private static UdpClient Open(IPAddress local, int port)
    {
        var socket = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        try
        {
            try { socket.Client.Bind(new IPEndPoint(local, port)); }
            catch (SocketException) when (port != 0) { socket.Client.Bind(new IPEndPoint(local, 0)); }
            if (!local.Equals(IPAddress.Any))
                socket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
