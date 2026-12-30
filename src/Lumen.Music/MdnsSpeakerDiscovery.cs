using System.Net;
using System.Net.Sockets;
using Lumen.Core;

namespace Lumen.Music;

internal interface ISpeakerDiscovery : IAsyncDisposable
{
    IReadOnlyList<Speaker> Speakers { get; }
    event EventHandler? SpeakersChanged;
    void Start();
}

/// <summary>
/// Maintains discovered Google Cast speakers from mDNS packets.
/// Separated from UDP I/O so it can be unit-tested deterministically.
/// </summary>
internal sealed class MdnsSpeakerRegistry
{
    private const string ServiceSuffix = "." + MdnsPacket.GoogleCastService;

    private readonly object _gate = new();
    private readonly HashSet<string> _instances = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Target, int Port)> _srvByInstance = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _txtByInstance = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _hostByTarget = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _fallbackHostByInstance = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<Speaker> _snapshot = Array.Empty<Speaker>();

    public IReadOnlyList<Speaker> Speakers
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public bool ApplyPacket(MdnsParsedPacket packet, string? senderAddress = null)
    {
        ArgumentNullException.ThrowIfNull(packet);

        lock (_gate)
        {
            foreach (var ptr in packet.PtrRecords)
            {
                if (!ptr.Name.Equals(MdnsPacket.GoogleCastService, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (ptr.Ttl == 0)
                {
                    _instances.Remove(ptr.DomainName);
                    _srvByInstance.Remove(ptr.DomainName);
                    _txtByInstance.Remove(ptr.DomainName);
                    _fallbackHostByInstance.Remove(ptr.DomainName);
                }
                else
                {
                    _instances.Add(ptr.DomainName);
                    if (!string.IsNullOrWhiteSpace(senderAddress))
                    {
                        _fallbackHostByInstance[ptr.DomainName] = senderAddress;
                    }
                }
            }

            foreach (var srv in packet.SrvRecords)
            {
                if (!IsGoogleCastInstance(srv.Name))
                {
                    continue;
                }

                if (srv.Ttl == 0)
                {
                    _srvByInstance.Remove(srv.Name);
                }
                else
                {
                    _instances.Add(srv.Name);
                    _srvByInstance[srv.Name] = (srv.Target, srv.Port);
                    if (!string.IsNullOrWhiteSpace(senderAddress))
                    {
                        _fallbackHostByInstance[srv.Name] = senderAddress;
                    }
                }
            }

            foreach (var txt in packet.TxtRecords)
            {
                if (!IsGoogleCastInstance(txt.Name))
                {
                    continue;
                }

                if (txt.Ttl == 0)
                {
                    _txtByInstance.Remove(txt.Name);
                }
                else
                {
                    _instances.Add(txt.Name);
                    _txtByInstance[txt.Name] = txt.Properties;
                    if (!string.IsNullOrWhiteSpace(senderAddress))
                    {
                        _fallbackHostByInstance[txt.Name] = senderAddress;
                    }
                }
            }

            foreach (var a in packet.ARecords)
            {
                if (a.Ttl == 0)
                {
                    _hostByTarget.Remove(a.Name);
                }
                else
                {
                    _hostByTarget[a.Name] = a.Address;
                }
            }

            var updated = BuildSnapshotLocked();
            if (AreEqual(_snapshot, updated))
            {
                return false;
            }

            _snapshot = updated;
            return true;
        }
    }

    private List<Speaker> BuildSnapshotLocked()
    {
        var byId = new Dictionary<string, Speaker>(StringComparer.OrdinalIgnoreCase);

        foreach (var instance in _instances)
        {
            if (!_srvByInstance.TryGetValue(instance, out var srv))
            {
                continue;
            }

            if (!_hostByTarget.TryGetValue(srv.Target, out var host) &&
                !_fallbackHostByInstance.TryGetValue(instance, out host))
            {
                continue;
            }

            _txtByInstance.TryGetValue(instance, out var txt);

            string? id = null;
            string? friendlyName = null;
            string? model = null;

            if (txt is not null)
            {
                txt.TryGetValue("id", out id);
                txt.TryGetValue("fn", out friendlyName);
                txt.TryGetValue("md", out model);
            }

            id = string.IsNullOrWhiteSpace(id) ? instance : id;
            friendlyName = string.IsNullOrWhiteSpace(friendlyName) ? TrimServiceSuffix(instance) : friendlyName;
            var isGroup = string.Equals(model, "Google Cast Group", StringComparison.OrdinalIgnoreCase)
                || instance.StartsWith("Google-Cast-Group-", StringComparison.OrdinalIgnoreCase);

            var port = srv.Port > 0 ? srv.Port : CastProtocol.DefaultPort;
            byId[id] = new Speaker(id, friendlyName, host, port, isGroup);
        }

        var list = byId.Values.ToList();
        list.Sort(static (a, b) =>
        {
            var cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });
        return list;
    }

    private static bool IsGoogleCastInstance(string name)
        => name.EndsWith(ServiceSuffix, StringComparison.OrdinalIgnoreCase);

    private static string TrimServiceSuffix(string instanceName)
        => instanceName.EndsWith(ServiceSuffix, StringComparison.OrdinalIgnoreCase)
            ? instanceName[..^ServiceSuffix.Length]
            : instanceName;

    private static bool AreEqual(IReadOnlyList<Speaker> left, IReadOnlyList<Speaker> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Discovers Google Cast speakers on the local network using mDNS (<c>_googlecast._tcp.local</c>).
/// </summary>
internal sealed class MdnsSpeakerDiscovery : ISpeakerDiscovery
{
    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PeriodicQueryInterval = TimeSpan.FromSeconds(60);

    private readonly MdnsSpeakerRegistry _registry = new();
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _cts = new();

    private UdpClient? _udpClient;
    private Task? _runnerTask;
    private int _started;
    private int _disposed;
    private int _troubled;

    public MdnsSpeakerDiscovery(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<Speaker> Speakers => _registry.Speakers;

    public event EventHandler? SpeakersChanged;

    public void Start()
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        _runnerTask = Task.Run(() => RunDiscoveryAsync(_cts.Token));
    }

    private async Task RunDiscoveryAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpClient? client = null;
            try
            {
                client = new UdpClient(AddressFamily.InterNetwork);
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPacket.MdnsPort));
                client.JoinMulticastGroup(MdnsPacket.MulticastAddress);
                _udpClient = client;

                var receiveTask = RunReceiveLoopAsync(client, ct);
                var queryTask = RunQueryLoopAsync(client, ct);
                await Task.WhenAll(receiveTask, queryTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                // Network interface may not be ready yet; wait briefly and retry.
                if (!ct.IsCancellationRequested) Trouble("Cannot search for speakers yet. Trying again", e);
            }
            finally
            {
                if (ReferenceEquals(_udpClient, client))
                {
                    _udpClient = null;
                }

                client?.Dispose();
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(InitialRetryDelay, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RunReceiveLoopAsync(UdpClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await client.ReceiveAsync(ct).ConfigureAwait(false);
                if (Interlocked.Exchange(ref _troubled, 0) == 1) Log.Info("Media", "Speaker search is working again");
                var parsed = MdnsPacket.TryParseResponse(result.Buffer);
                if (parsed is null)
                {
                    continue;
                }

                var senderIp = result.RemoteEndPoint.Address.AddressFamily == AddressFamily.InterNetwork
                    ? result.RemoteEndPoint.Address.ToString()
                    : null;

                if (_registry.ApplyPacket(parsed, senderIp))
                {
                    SpeakersChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                // Ignore transient UDP socket errors and continue listening.
                if (!ct.IsCancellationRequested) Trouble("Trouble hearing speakers", e);
            }
        }
    }

    private async Task RunQueryLoopAsync(UdpClient client, CancellationToken ct)
    {
        var query = MdnsPacket.BuildPtrQuery(MdnsPacket.GoogleCastService);
        var endpoint = new IPEndPoint(MdnsPacket.MulticastAddress, MdnsPacket.MdnsPort);

        var firstPass = true;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await client.SendAsync(query, endpoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                // Ignore transient send errors (e.g. Wi-Fi reconnecting) and retry next interval.
                if (!ct.IsCancellationRequested) Trouble("Could not send the speaker search", e);
            }

            var delay = firstPass ? InitialRetryDelay : PeriodicQueryInterval;
            firstPass = false;

            try
            {
                await Task.Delay(delay, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Logs the first of a run of problems only.</summary>
    private void Trouble(string what, Exception e)
    {
        if (Interlocked.Exchange(ref _troubled, 1) == 0) Log.Warning("Media", what, e);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);

        try
        {
            _udpClient?.Dispose();
        }
        catch
        {
            // Ignore close errors during disposal.
        }

        if (_runnerTask is not null)
        {
            try
            {
                await _runnerTask.ConfigureAwait(false);
            }
            catch
            {
                // Background loop already swallows cancellation.
            }
        }

        _cts.Dispose();
    }
}
