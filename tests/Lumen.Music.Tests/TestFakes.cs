using System.Collections.Concurrent;
using System.Threading.Channels;
using Lumen.Core;
using Lumen.Music;

namespace Lumen.Music.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks = TimeSpan.FromHours(1).Ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _ticks, delta.Ticks);
}

internal sealed class FakeSpeakerDiscovery : ISpeakerDiscovery
{
    private IReadOnlyList<Speaker> _speakers;

    public FakeSpeakerDiscovery(params Speaker[] speakers)
    {
        _speakers = speakers;
    }

    public IReadOnlyList<Speaker> Speakers => _speakers;

    public event EventHandler? SpeakersChanged;

    public bool Started { get; private set; }

    public void Start() => Started = true;

    public void SetSpeakers(params Speaker[] speakers)
    {
        _speakers = speakers;
        SpeakersChanged?.Invoke(this, EventArgs.Empty);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeCastConnection : ICastConnection
{
    private readonly Channel<CastMessage?> _inbound = Channel.CreateUnbounded<CastMessage?>();
    private readonly Channel<CastMessage> _outboundSignal = Channel.CreateUnbounded<CastMessage>();
    private readonly ConcurrentQueue<CastMessage> _sent = new();

    public bool IsDisposed { get; private set; }

    public IReadOnlyList<CastMessage> SentMessages => _sent.ToArray();

    public Task SendAsync(CastMessage message, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _sent.Enqueue(message);
        _outboundSignal.Writer.TryWrite(message);
        return Task.CompletedTask;
    }

    public async Task<CastMessage?> ReceiveAsync(CancellationToken ct = default)
    {
        try
        {
            return await _inbound.Reader.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (ChannelClosedException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public void EnqueueIncoming(string ns, string payloadUtf8, string sourceId = CastProtocol.DefaultReceiverId, string destinationId = CastProtocol.DefaultSourceId)
    {
        _inbound.Writer.TryWrite(new CastMessage(
            SourceId: sourceId,
            DestinationId: destinationId,
            Namespace: ns,
            PayloadUtf8: payloadUtf8,
            PayloadType: CastPayloadType.String));
    }

    public void SimulateEof() => _inbound.Writer.TryComplete();

    public void SimulateError(Exception exception) => _inbound.Writer.TryComplete(exception);

    public async Task<CastMessage> WaitForSentAsync(Func<CastMessage, bool> predicate, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(3));
        while (true)
        {
            var msg = await _outboundSignal.Reader.ReadAsync(cts.Token).ConfigureAwait(false);
            if (predicate(msg))
            {
                return msg;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        _inbound.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeCastConnectionFactory : ICastConnectionFactory
{
    private readonly Func<int, Task<ICastConnection>> _handler;
    private int _attemptCount;

    public FakeCastConnectionFactory(Func<int, Task<ICastConnection>> handler)
    {
        _handler = handler;
    }

    public FakeCastConnectionFactory(params ICastConnection[] connections)
    {
        var queue = new ConcurrentQueue<ICastConnection>(connections);
        _handler = _ =>
        {
            if (queue.TryDequeue(out var conn))
            {
                return Task.FromResult(conn);
            }

            return Task.FromException<ICastConnection>(new IOException("No more fake connections queued."));
        };
    }

    public int AttemptCount => Volatile.Read(ref _attemptCount);

    public Task<ICastConnection> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var attempt = Interlocked.Increment(ref _attemptCount);
        return _handler(attempt);
    }
}
