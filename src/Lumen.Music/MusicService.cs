using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Lumen.Core;

namespace Lumen.Music;

/// <summary>
/// Discovers Google Cast speakers via mDNS and controls Cast media sessions that are
/// already playing. Never sends LAUNCH, LOAD, or STOP.
/// </summary>
public sealed class MusicService : IMusicService
{
    private readonly ISpeakerDiscovery _discovery;
    private readonly ICastConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;
    private readonly MusicServiceOptions _options;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _selectionLock = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();

    private int _requestId;
    private int _disposed;

    private Speaker? _selectedSpeaker;
    private CancellationTokenSource? _sessionCts;
    private Task? _sessionTask;

    private ICastConnection? _activeConnection;
    private string? _activeTransportId;
    private long? _mediaSessionId;
    private MediaInformation? _lastMedia;
    private double _receiverVolumeLevel;
    private PlaybackSnapshot? _snapshot;

    /// <summary>The speakers last seen, so finding and losing one can be logged.</summary>
    private readonly Dictionary<string, string> _seen = new(StringComparer.Ordinal);

    public MusicService(MusicServiceOptions? options = null)
        : this(
            new MdnsSpeakerDiscovery(TimeProvider.System),
            new TlsCastConnectionFactory(),
            TimeProvider.System,
            options,
            autoStartDiscovery: true)
    {
    }

    internal MusicService(
        ISpeakerDiscovery discovery,
        ICastConnectionFactory connectionFactory,
        TimeProvider? timeProvider = null,
        MusicServiceOptions? options = null,
        bool autoStartDiscovery = true)
    {
        _discovery = discovery ?? throw new ArgumentNullException(nameof(discovery));
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? new MusicServiceOptions();

        _discovery.SpeakersChanged += OnDiscoverySpeakersChanged;
        if (autoStartDiscovery)
        {
            Log.Info("Media", "Looking for speakers");
            _discovery.Start();
        }
    }

    public IReadOnlyList<Speaker> Speakers => _discovery.Speakers;

    public event EventHandler? SpeakersChanged;

    public NowPlaying? Current
    {
        get
        {
            lock (_stateLock)
            {
                return _snapshot?.ToNowPlaying(_timeProvider);
            }
        }
    }

    public event EventHandler<NowPlaying?>? CurrentChanged;

    public async Task SelectSpeakerAsync(string speakerId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(speakerId);

        var speaker = _discovery.Speakers.FirstOrDefault(s => string.Equals(s.Id, speakerId, StringComparison.Ordinal));
        if (speaker is null)
        {
            throw new KeyNotFoundException($"Speaker '{speakerId}' was not found.");
        }

        await _selectionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            if (_selectedSpeaker == speaker && _sessionTask is { IsCompleted: false })
            {
                return;
            }

            await StopCurrentSessionLockedAsync().ConfigureAwait(false);

            _selectedSpeaker = speaker;
            _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
            var sessionToken = _sessionCts.Token;
            _sessionTask = Task.Run(() => RunSpeakerSessionLoopAsync(speaker, sessionToken));
        }
        finally
        {
            _selectionLock.Release();
        }
    }

    public Task PlayAsync(CancellationToken ct = default)
        => SendMediaSimpleCommandAsync(CastProtocol.TypePlay, ct);

    public Task PauseAsync(CancellationToken ct = default)
        => SendMediaSimpleCommandAsync(CastProtocol.TypePause, ct);

    public Task NextAsync(CancellationToken ct = default)
        => SendQueueJumpAsync(1, ct);

    public Task PreviousAsync(CancellationToken ct = default)
        => SendQueueJumpAsync(-1, ct);

    public async Task SeekAsync(TimeSpan position, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        ICastConnection? connection;
        string? transportId;
        long? mediaSessionId;
        TimeSpan length;

        lock (_stateLock)
        {
            connection = _activeConnection;
            transportId = _activeTransportId;
            mediaSessionId = _mediaSessionId;
            length = _snapshot?.Length ?? TimeSpan.Zero;
        }

        if (connection is null || transportId is null || mediaSessionId is null)
        {
            return;
        }

        var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (length > TimeSpan.Zero && clamped > length)
        {
            clamped = length;
        }

        var payload = new CastSeekMessage
        {
            Type = CastProtocol.TypeSeek,
            RequestId = NextRequestId(),
            MediaSessionId = mediaSessionId.Value,
            CurrentTime = clamped.TotalSeconds,
        };

        await SendJsonAsync(
            connection,
            CastProtocol.NsMedia,
            transportId,
            payload,
            CastJsonContext.Default.CastSeekMessage,
            ct).ConfigureAwait(false);
    }

    public async Task SetVolumeAsync(int volume, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        ICastConnection? connection;
        lock (_stateLock)
        {
            connection = _activeConnection;
        }

        if (connection is null)
        {
            return;
        }

        var clamped = Math.Clamp(volume, 0, 100);
        var payload = new CastSetVolumeMessage
        {
            Type = CastProtocol.TypeSetVolume,
            RequestId = NextRequestId(),
            Volume = new CastVolumeLevel { Level = Math.Round(clamped / 100.0, 4) },
        };

        await SendJsonAsync(
            connection,
            CastProtocol.NsReceiver,
            CastProtocol.DefaultReceiverId,
            payload,
            CastJsonContext.Default.CastSetVolumeMessage,
            ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _discovery.SpeakersChanged -= OnDiscoverySpeakersChanged;
        await _disposeCts.CancelAsync().ConfigureAwait(false);

        await _selectionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCurrentSessionLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _selectionLock.Release();
        }

        await _discovery.DisposeAsync().ConfigureAwait(false);
        _selectionLock.Dispose();
        _disposeCts.Dispose();
    }

    private void OnDiscoverySpeakersChanged(object? sender, EventArgs e)
    {
        NoteSpeakers();
        SpeakersChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NoteSpeakers()
    {
        var now = _discovery.Speakers;
        lock (_seen)
        {
            foreach (var speaker in now)
            {
                if (_seen.TryAdd(speaker.Id, speaker.Name)) Log.Info("Media", $"Found speaker {speaker.Name}");
            }
            foreach (var gone in _seen.Keys.Where(id => !now.Any(s => s.Id == id)).ToList())
            {
                Log.Warning("Media", $"Lost speaker {_seen[gone]}");
                _seen.Remove(gone);
            }
        }
    }

    private async Task StopCurrentSessionLockedAsync()
    {
        if (_sessionCts is not null)
        {
            await _sessionCts.CancelAsync().ConfigureAwait(false);
        }

        if (_sessionTask is not null)
        {
            try
            {
                await _sessionTask.ConfigureAwait(false);
            }
            catch
            {
                // Session loop handles cancellation internally.
            }

            _sessionTask = null;
        }

        _sessionCts?.Dispose();
        _sessionCts = null;
        _selectedSpeaker = null;

        ClearPlaybackStateAndNotify();
    }

    private async Task RunSpeakerSessionLoopAsync(Speaker speaker, CancellationToken ct)
    {
        var reconnectDelay = _options.InitialReconnectDelay > TimeSpan.Zero
            ? _options.InitialReconnectDelay
            : TimeSpan.FromMilliseconds(10);
        var maxDelay = _options.MaxReconnectDelay >= reconnectDelay
            ? _options.MaxReconnectDelay
            : reconnectDelay;
        var tries = 0;
        // Set once the waits stop growing, so a speaker that stays away does not fill the log.

        while (!ct.IsCancellationRequested)
        {
            ICastConnection? connection = null;
            try
            {
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (_options.ConnectTimeout > TimeSpan.Zero)
                {
                    connectCts.CancelAfter(_options.ConnectTimeout);
                }

                connection = await _connectionFactory
                    .ConnectAsync(speaker.Host, speaker.Port, connectCts.Token)
                    .ConfigureAwait(false);

                // Reset backoff once a connection succeeds.
                reconnectDelay = _options.InitialReconnectDelay > TimeSpan.Zero
                    ? _options.InitialReconnectDelay
                    : TimeSpan.FromMilliseconds(10);

                Log.Info("Media", tries == 0 ? $"Connected to {speaker.Name}" : $"Connected to {speaker.Name} after {tries} more tries");
                tries = 0;
                await RunConnectedSessionAsync(connection, ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested) Log.Warning("Media", $"The connection to {speaker.Name} ended");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                // Connection failed or dropped; fall through to backoff and reconnect.
                if (!ct.IsCancellationRequested)
                {
                    Log.Warning("Media", connection is null ? $"Could not connect to {speaker.Name}" : $"Lost the connection to {speaker.Name}",
                        e is OperationCanceledException ? null : e);
                }
            }
            finally
            {
                ClearConnectionAndPlaybackState(connection);
                if (connection is not null)
                {
                    try
                    {
                        await connection.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore teardown errors on a dead socket.
                    }
                }
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            tries++;
            var seconds = reconnectDelay.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture);
            Log.Info("Media", $"Trying again in {seconds} s");

            try
            {
                await Task.Delay(reconnectDelay, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }

            var nextTicks = reconnectDelay.Ticks <= long.MaxValue / 2
                ? reconnectDelay.Ticks * 2
                : maxDelay.Ticks;
            reconnectDelay = TimeSpan.FromTicks(Math.Min(nextTicks, maxDelay.Ticks));
        }
    }

    private async Task RunConnectedSessionAsync(ICastConnection connection, CancellationToken ct)
    {
        lock (_stateLock)
        {
            _activeConnection = connection;
            _activeTransportId = null;
            _mediaSessionId = null;
            _lastMedia = null;
        }

        using var connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var connToken = connCts.Token;

        // Establish virtual connection with the receiver and request initial status.
        await SendJsonAsync(
            connection,
            CastProtocol.NsConnection,
            CastProtocol.DefaultReceiverId,
            new CastSimpleMessage { Type = CastProtocol.TypeConnect },
            CastJsonContext.Default.CastSimpleMessage,
            connToken).ConfigureAwait(false);

        await SendJsonAsync(
            connection,
            CastProtocol.NsReceiver,
            CastProtocol.DefaultReceiverId,
            new CastRequestMessage { Type = CastProtocol.TypeGetStatus, RequestId = NextRequestId() },
            CastJsonContext.Default.CastRequestMessage,
            connToken).ConfigureAwait(false);

        var lastActivityTicks = _timeProvider.GetTimestamp();
        var heartbeatTask = RunHeartbeatMonitorAsync(
            connection,
            () => Interlocked.Read(ref lastActivityTicks),
            connCts);

        try
        {
            while (!connToken.IsCancellationRequested)
            {
                var message = await connection.ReceiveAsync(connToken).ConfigureAwait(false);
                if (message is null)
                {
                    // Clean EOF from speaker; trigger reconnect.
                    break;
                }

                Interlocked.Exchange(ref lastActivityTicks, _timeProvider.GetTimestamp());
                var shouldDisconnect = await HandleIncomingMessageAsync(connection, message, connToken).ConfigureAwait(false);
                if (shouldDisconnect)
                {
                    break;
                }
            }
        }
        finally
        {
            await connCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await heartbeatTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore heartbeat monitor cancellation/errors during teardown.
            }
        }
    }

    private async Task RunHeartbeatMonitorAsync(
        ICastConnection connection,
        Func<long> getLastActivityTicks,
        CancellationTokenSource connCts)
    {
        if (_options.HeartbeatInterval <= TimeSpan.Zero || _options.HeartbeatTimeout <= TimeSpan.Zero)
        {
            return;
        }

        var ct = connCts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.HeartbeatInterval, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var elapsed = _timeProvider.GetElapsedTime(getLastActivityTicks());
            if (elapsed < _options.HeartbeatInterval)
            {
                continue;
            }

            var pingSentTicks = _timeProvider.GetTimestamp();
            try
            {
                await SendJsonAsync(
                    connection,
                    CastProtocol.NsHeartbeat,
                    CastProtocol.DefaultReceiverId,
                    new CastSimpleMessage { Type = CastProtocol.TypePing },
                    CastJsonContext.Default.CastSimpleMessage,
                    ct).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (!ct.IsCancellationRequested) Log.Warning("Media", "Could not check on the speaker", e);
                await connCts.CancelAsync().ConfigureAwait(false);
                return;
            }

            try
            {
                await Task.Delay(_options.HeartbeatTimeout, _timeProvider, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // If nothing arrived since PING was sent, assume the connection is dead.
            if (getLastActivityTicks() < pingSentTicks)
            {
                Log.Warning("Media", "The speaker stopped answering");
                await connCts.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task<bool> HandleIncomingMessageAsync(
        ICastConnection connection,
        CastMessage message,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.PayloadUtf8))
        {
            return false;
        }

        CastEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize(message.PayloadUtf8, CastJsonContext.Default.CastEnvelope);
        }
        catch (JsonException)
        {
            return false;
        }

        if (envelope?.Type is null)
        {
            return false;
        }

        switch (message.Namespace)
        {
            case CastProtocol.NsHeartbeat:
                if (string.Equals(envelope.Type, CastProtocol.TypePing, StringComparison.Ordinal))
                {
                    var target = string.IsNullOrWhiteSpace(message.SourceId)
                        ? CastProtocol.DefaultReceiverId
                        : message.SourceId;
                    await SendJsonAsync(
                        connection,
                        CastProtocol.NsHeartbeat,
                        target,
                        new CastSimpleMessage { Type = CastProtocol.TypePong },
                        CastJsonContext.Default.CastSimpleMessage,
                        ct).ConfigureAwait(false);
                }

                return false;

            case CastProtocol.NsConnection:
                if (string.Equals(envelope.Type, CastProtocol.TypeClose, StringComparison.Ordinal))
                {
                    if (string.Equals(message.SourceId, CastProtocol.DefaultReceiverId, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    bool closedActiveApp;
                    lock (_stateLock)
                    {
                        closedActiveApp = string.Equals(message.SourceId, _activeTransportId, StringComparison.Ordinal);
                        if (closedActiveApp)
                        {
                            _activeTransportId = null;
                            _mediaSessionId = null;
                            _lastMedia = null;
                        }
                    }

                    if (closedActiveApp)
                    {
                        ClearPlaybackStateAndNotify();
                    }
                }

                return false;

            case CastProtocol.NsReceiver:
                if (string.Equals(envelope.Type, CastProtocol.TypeReceiverStatus, StringComparison.Ordinal))
                {
                    await HandleReceiverStatusAsync(connection, message.PayloadUtf8, ct).ConfigureAwait(false);
                }

                return false;

            case CastProtocol.NsMedia:
                if (string.Equals(envelope.Type, CastProtocol.TypeMediaStatus, StringComparison.Ordinal))
                {
                    HandleMediaStatus(message.PayloadUtf8);
                }

                return false;

            default:
                return false;
        }
    }

    private async Task HandleReceiverStatusAsync(ICastConnection connection, string json, CancellationToken ct)
    {
        ReceiverStatusMessage? statusMsg;
        try
        {
            statusMsg = JsonSerializer.Deserialize(json, CastJsonContext.Default.ReceiverStatusMessage);
        }
        catch (JsonException)
        {
            return;
        }

        var status = statusMsg?.Status;
        if (status is null)
        {
            return;
        }

        string? transportToJoin = null;
        string? joinedAppName = null;
        var shouldClearPlayback = false;
        var left = false;
        NowPlaying? volumeUpdatedNowPlaying = null;

        lock (_stateLock)
        {
            if (status.Volume?.Level is double level)
            {
                _receiverVolumeLevel = Math.Clamp(level, 0.0, 1.0);
                var newVolumeInt = VolumeToPercent(_receiverVolumeLevel);
                if (_snapshot is not null && _snapshot.Volume != newVolumeInt)
                {
                    var currentPos = _snapshot.ComputePosition(_timeProvider);
                    _snapshot = _snapshot with
                    {
                        BasePosition = currentPos,
                        SnapshotTimestamp = _timeProvider.GetTimestamp(),
                        Volume = newVolumeInt,
                    };
                    volumeUpdatedNowPlaying = _snapshot.ToNowPlaying(_timeProvider);
                }
            }

            var mediaApp = FindRunningMediaApp(status.Applications);
            if (mediaApp is not null && !string.IsNullOrWhiteSpace(mediaApp.TransportId))
            {
                if (!string.Equals(_activeTransportId, mediaApp.TransportId, StringComparison.Ordinal))
                {
                    _activeTransportId = mediaApp.TransportId;
                    _mediaSessionId = null;
                    _lastMedia = null;
                    transportToJoin = mediaApp.TransportId;
                    joinedAppName = mediaApp.DisplayName;
                }
            }
            else
            {
                left = _activeTransportId is not null;
                _activeTransportId = null;
                _mediaSessionId = null;
                _lastMedia = null;
                if (_snapshot is not null)
                {
                    _snapshot = null;
                    shouldClearPlayback = true;
                    volumeUpdatedNowPlaying = null;
                }
            }
        }

        if (left) Log.Info("Media", "Media stopped on the speaker");
        if (transportToJoin is not null)
        {
            Log.Info("Media", string.IsNullOrWhiteSpace(joinedAppName)
                ? "Joining media on the speaker"
                : $"Joining {joinedAppName} on the speaker");
        }

        if (shouldClearPlayback)
        {
            CurrentChanged?.Invoke(this, null);
        }
        else if (volumeUpdatedNowPlaying is not null)
        {
            CurrentChanged?.Invoke(this, volumeUpdatedNowPlaying);
        }

        if (transportToJoin is not null)
        {
            // Join the running Cast media session only; never LAUNCH or LOAD.
            await SendJsonAsync(
                connection,
                CastProtocol.NsConnection,
                transportToJoin,
                new CastSimpleMessage { Type = CastProtocol.TypeConnect },
                CastJsonContext.Default.CastSimpleMessage,
                ct).ConfigureAwait(false);

            await SendJsonAsync(
                connection,
                CastProtocol.NsMedia,
                transportToJoin,
                new CastRequestMessage { Type = CastProtocol.TypeGetStatus, RequestId = NextRequestId() },
                CastJsonContext.Default.CastRequestMessage,
                ct).ConfigureAwait(false);
        }
    }

    private void HandleMediaStatus(string json)
    {
        MediaStatusMessage? mediaMsg;
        try
        {
            mediaMsg = JsonSerializer.Deserialize(json, CastJsonContext.Default.MediaStatusMessage);
        }
        catch (JsonException)
        {
            return;
        }

        var entries = mediaMsg?.Status;
        if (entries is null || entries.Length == 0)
        {
            lock (_stateLock)
            {
                _mediaSessionId = null;
                _lastMedia = null;
            }

            ClearPlaybackStateAndNotify();
            return;
        }

        var entry = entries[^1];
        NowPlaying? updated = null;
        var cleared = false;

        lock (_stateLock)
        {
            if (entry.MediaSessionId is long sessionId)
            {
                if (_mediaSessionId != sessionId && entry.Media is null)
                {
                    _lastMedia = null;
                }

                _mediaSessionId = sessionId;
            }

            // Preserve previous media metadata when Cast sends a partial MEDIA_STATUS update
            // (e.g., on PAUSE, PLAY, or SEEK).
            if (entry.Media is not null)
            {
                _lastMedia = entry.Media;
            }

            if (string.IsNullOrWhiteSpace(entry.PlayerState) ||
                string.Equals(entry.PlayerState, CastProtocol.PlayerStateIdle, StringComparison.OrdinalIgnoreCase))
            {
                _lastMedia = null;
                if (_snapshot is not null)
                {
                    _snapshot = null;
                    cleared = true;
                }
            }
            else
            {
                var media = _lastMedia;
                var metadata = media?.Metadata;

                var title = metadata?.Title ?? string.Empty;
                var artist = metadata?.Artist is { Length: > 0 } a && !string.IsNullOrWhiteSpace(a)
                    ? a
                    : metadata?.Subtitle ?? string.Empty;
                var album = metadata?.AlbumName;
                var cover = SelectBestCover(metadata?.Images);
                var length = media?.Duration is double dur && dur > 0
                    ? TimeSpan.FromSeconds(dur)
                    : TimeSpan.Zero;
                var position = entry.CurrentTime is double pos && pos > 0
                    ? TimeSpan.FromSeconds(pos)
                    : TimeSpan.Zero;
                var isPlaying = string.Equals(entry.PlayerState, CastProtocol.PlayerStatePlaying, StringComparison.OrdinalIgnoreCase);
                var playbackRate = entry.PlaybackRate is double rate && rate > 0 ? rate : 1.0;
                var volume = VolumeToPercent(_receiverVolumeLevel);

                _snapshot = new PlaybackSnapshot(
                    Title: title,
                    Artist: artist,
                    Album: album,
                    Cover: cover,
                    Length: length,
                    BasePosition: position,
                    IsPlaying: isPlaying,
                    Volume: volume,
                    PlaybackRate: playbackRate,
                    SnapshotTimestamp: _timeProvider.GetTimestamp());

                updated = _snapshot.ToNowPlaying(_timeProvider);
            }
        }

        if (cleared)
        {
            CurrentChanged?.Invoke(this, null);
        }
        else if (updated is not null)
        {
            CurrentChanged?.Invoke(this, updated);
        }
    }

    private async Task SendMediaSimpleCommandAsync(string type, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        ICastConnection? connection;
        string? transportId;
        long? mediaSessionId;

        lock (_stateLock)
        {
            connection = _activeConnection;
            transportId = _activeTransportId;
            mediaSessionId = _mediaSessionId;
        }

        if (connection is null || transportId is null || mediaSessionId is null)
        {
            return;
        }

        var payload = new CastMediaCommandMessage
        {
            Type = type,
            RequestId = NextRequestId(),
            MediaSessionId = mediaSessionId.Value,
        };

        await SendJsonAsync(
            connection,
            CastProtocol.NsMedia,
            transportId,
            payload,
            CastJsonContext.Default.CastMediaCommandMessage,
            ct).ConfigureAwait(false);
    }

    private async Task SendQueueJumpAsync(int jump, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        ICastConnection? connection;
        string? transportId;
        long? mediaSessionId;

        lock (_stateLock)
        {
            connection = _activeConnection;
            transportId = _activeTransportId;
            mediaSessionId = _mediaSessionId;
        }

        if (connection is null || transportId is null || mediaSessionId is null)
        {
            return;
        }

        var payload = new CastQueueUpdateMessage
        {
            Type = CastProtocol.TypeQueueUpdate,
            RequestId = NextRequestId(),
            MediaSessionId = mediaSessionId.Value,
            Jump = jump,
        };

        await SendJsonAsync(
            connection,
            CastProtocol.NsMedia,
            transportId,
            payload,
            CastJsonContext.Default.CastQueueUpdateMessage,
            ct).ConfigureAwait(false);
    }

    private static Task SendJsonAsync<T>(
        ICastConnection connection,
        string ns,
        string destinationId,
        T payload,
        JsonTypeInfo<T> typeInfo,
        CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, typeInfo);
        var message = new CastMessage(
            SourceId: CastProtocol.DefaultSourceId,
            DestinationId: destinationId,
            Namespace: ns,
            PayloadUtf8: json,
            PayloadType: CastPayloadType.String);
        return connection.SendAsync(message, ct);
    }

    private void ClearConnectionAndPlaybackState(ICastConnection? connection)
    {
        var notifyCleared = false;
        lock (_stateLock)
        {
            if (connection is null || ReferenceEquals(_activeConnection, connection))
            {
                _activeConnection = null;
                _activeTransportId = null;
                _mediaSessionId = null;
                _lastMedia = null;

                if (_snapshot is not null)
                {
                    _snapshot = null;
                    notifyCleared = true;
                }
            }
        }

        if (notifyCleared)
        {
            CurrentChanged?.Invoke(this, null);
        }
    }

    private void ClearPlaybackStateAndNotify()
    {
        var notifyCleared = false;
        lock (_stateLock)
        {
            if (_snapshot is not null)
            {
                _snapshot = null;
                notifyCleared = true;
            }
        }

        if (notifyCleared)
        {
            CurrentChanged?.Invoke(this, null);
        }
    }

    private int NextRequestId() => Interlocked.Increment(ref _requestId);

    private static CastApplication? FindRunningMediaApp(CastApplication[]? applications)
    {
        if (applications is null || applications.Length == 0)
        {
            return null;
        }

        foreach (var app in applications)
        {
            if (app.IsIdleScreen == true || string.IsNullOrWhiteSpace(app.TransportId))
            {
                continue;
            }

            if (app.Namespaces is not null &&
                app.Namespaces.Any(ns => string.Equals(ns.Name, CastProtocol.NsMedia, StringComparison.OrdinalIgnoreCase)))
            {
                return app;
            }
        }

        return null;
    }

    private static Uri? SelectBestCover(MediaImage[]? images)
    {
        if (images is null || images.Length == 0)
        {
            return null;
        }

        Uri? bestUri = null;
        long bestArea = -1;

        foreach (var image in images)
        {
            if (string.IsNullOrWhiteSpace(image.Url) ||
                !Uri.TryCreate(image.Url, UriKind.Absolute, out var uri))
            {
                continue;
            }

            long area = (long)(image.Width ?? 0) * (image.Height ?? 0);
            if (bestUri is null || area > bestArea)
            {
                bestUri = uri;
                bestArea = area;
            }
        }

        return bestUri;
    }

    private static int VolumeToPercent(double level)
        => Math.Clamp((int)Math.Round(level * 100.0, MidpointRounding.AwayFromZero), 0, 100);

    private sealed record PlaybackSnapshot(
        string Title,
        string Artist,
        string? Album,
        Uri? Cover,
        TimeSpan Length,
        TimeSpan BasePosition,
        bool IsPlaying,
        int Volume,
        double PlaybackRate,
        long SnapshotTimestamp)
    {
        public TimeSpan ComputePosition(TimeProvider timeProvider)
        {
            var position = BasePosition;
            if (IsPlaying)
            {
                var elapsed = timeProvider.GetElapsedTime(SnapshotTimestamp);
                if (elapsed > TimeSpan.Zero)
                {
                    position += TimeSpan.FromSeconds(elapsed.TotalSeconds * PlaybackRate);
                }
            }

            if (position < TimeSpan.Zero)
            {
                position = TimeSpan.Zero;
            }

            if (Length > TimeSpan.Zero && position > Length)
            {
                position = Length;
            }

            return position;
        }

        public NowPlaying ToNowPlaying(TimeProvider timeProvider)
            => new(Title, Artist, Album, Cover, Length, ComputePosition(timeProvider), IsPlaying, Volume);
    }
}
