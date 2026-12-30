using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>What a broker reports back to the home that owns it.</summary>
internal interface IBrokerOwner
{
    void OnBrokerStatus();
    /// <summary>Runs after every connect. Ends early if the connection drops again.</summary>
    Task OnConnectedAsync(MerossBroker broker, CancellationToken ct);
    void OnPush(string bulbId, string type, JsonElement payload);
    /// <summary>The server turned the sign in down. False means it has expired, so stop trying.</summary>
    Task<bool> IsStillSignedInAsync(CancellationToken ct);
}

/// <summary>
/// Stays connected to one Meross message server, reconnecting with growing waits,
/// and matches each answer to the command that asked for it.
/// </summary>
internal sealed class MerossBroker(
    BrokerAddress address, MerossSession session, string appId, Func<IMqttLink> newLink, MerossOptions options, IBrokerOwner owner)
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _waiting = new();
    private readonly RetryTimer _retry = new(options);
    private readonly string _replyTopic = $"/app/{session.UserId}-{appId}/subscribe";
    private volatile IMqttLink? _link;
    private volatile ConnectionStatus _status = ConnectionStatus.Connecting;
    private int _checking;

    public BrokerAddress Address { get; } = address;

    public ConnectionStatus Status => _status;

    public async Task RunAsync(CancellationToken ct)
    {
        var tries = 0;
        while (!ct.IsCancellationRequested)
        {
            if (tries > 0) Log.Info("Meross", $"Reconnecting, try {tries}");
            var result = await ConnectOnceAsync(ct).ConfigureAwait(false);
            if (result == LinkResult.Connected) tries = 0;
            else if (result == LinkResult.Refused) Log.Warning("Meross", "The Meross server turned down the sign in");
            else Log.Warning("Meross", "Could not connect to the Meross server");
            tries++;
            if (result == LinkResult.Refused && !await owner.IsStillSignedInAsync(ct).ConfigureAwait(false)) return;
            // After a drop, show "connecting" for the first retry and "offline" once that fails.
            SetStatus(result == LinkResult.Connected ? ConnectionStatus.Connecting : ConnectionStatus.Offline);
            await _retry.WaitAsync(ct, wait =>
                Log.Info("Meross", $"Next try in {wait.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} s")).ConfigureAwait(false);
        }
    }

    /// <summary>Sends one command and waits for the bulb's answer. It is never sent twice.</summary>
    public async Task<JsonElement> RequestAsync(string bulbId, string method, string type, JsonElement payload, CancellationToken ct)
    {
        var link = _link ?? throw new MerossException(MerossProblem.NoConnection);
        var id = MerossSigning.NewMessageId();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Message
        {
            Header = new MessageHeader
            {
                From = _replyTopic,
                MessageId = id,
                Method = method,
                Namespace = type,
                Sign = MerossSigning.SignMessage(id, session.Key, now),
                Timestamp = now,
                TriggerSrc = "Android",
                Uuid = bulbId,
            },
            Payload = payload,
        }, MerossJson.Default.Message);

        var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        try
        {
            await link.PublishAsync($"/appliance/{bulbId}/subscribe", bytes, ct)
                .WaitAsync(options.CommandTimeout, ct).ConfigureAwait(false);
            // The drop may have happened before this command joined the waiting list.
            if (!ReferenceEquals(_link, link)) throw new MerossException(MerossProblem.NoConnection);
            return await answer.Task.WaitAsync(options.CommandTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Either this bulb is away or the whole connection is dead. A ping tells which.
            Log.Warning("Meross", $"No answer from {Log.Bulb(bulbId)}");
            _ = CheckAsync();
            throw new MerossException(MerossProblem.NoAnswer);
        }
        catch (Exception e) when (e is not MerossException)
        {
            ct.ThrowIfCancellationRequested();
            throw new MerossException(MerossProblem.NoConnection);
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }

    /// <summary>The network may have changed: test the connection, or retry soon if there is none.</summary>
    public void Nudge()
    {
        if (_link is null) _retry.Nudge();
        else _ = CheckAsync();
    }

    private async Task<LinkResult> ConnectOnceAsync(CancellationToken ct)
    {
        var link = newLink();
        await using var _ = link.ConfigureAwait(false);
        link.Received += OnReceived;
        var result = await link.ConnectAsync(new LinkSettings
        {
            Address = Address,
            ClientId = "app:" + appId,
            UserName = session.UserId,
            Password = MerossSigning.MqttPassword(session.UserId, session.Key),
            Topics = [$"/app/{session.UserId}/subscribe", _replyTopic],
        }, ct).ConfigureAwait(false);
        if (result != LinkResult.Connected) return result;

        var started = Stopwatch.GetTimestamp();
        using var whileConnected = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _link = link;
        Log.Info("Meross", "Connected to the Meross server");
        SetStatus(ConnectionStatus.Connected);
        var refresh = owner.OnConnectedAsync(this, whileConnected.Token);
        try
        {
            await link.Closed.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _link = null;
            link.Received -= OnReceived;
            foreach (var answer in _waiting.Values)
            {
                answer.TrySetException(new MerossException(MerossProblem.NoConnection));
            }
            await whileConnected.CancelAsync().ConfigureAwait(false);
            await refresh.ConfigureAwait(false);
        }
        Log.Warning("Meross", "The connection to the Meross server dropped");
        if (Stopwatch.GetElapsedTime(started) >= options.StableAfter) _retry.Reset();
        return LinkResult.Connected;
    }

    private async Task CheckAsync()
    {
        if (_link is not { } link || Interlocked.Exchange(ref _checking, 1) == 1) return;
        try
        {
            using var limit = new CancellationTokenSource(options.CommandTimeout);
            await link.PingAsync(limit.Token).WaitAsync(options.CommandTimeout).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Warning("Meross", "The Meross server stopped answering", e);
            link.Abort();
        }
        finally
        {
            Volatile.Write(ref _checking, 0);
        }
    }

    private void OnReceived(ReadOnlyMemory<byte> bytes)
    {
        Message? message;
        try { message = JsonSerializer.Deserialize(bytes.Span, MerossJson.Default.Message); }
        catch (JsonException) { return; }

        if (message?.Header is not { MessageId: { } id } header) return;
        if (header.Sign != MerossSigning.SignMessage(id, session.Key, header.Timestamp)) return;

        switch (header.Method)
        {
            case "SETACK" or "GETACK":
                if (_waiting.TryGetValue(id, out var answer)) answer.TrySetResult(message.Payload);
                break;
            case "ERROR":
                if (_waiting.TryGetValue(id, out var failed)) failed.TrySetException(new MerossException(MerossProblem.Refused));
                break;
            case "PUSH" when header.Namespace is { } type:
                // "from" looks like /appliance/<bulb id>/publish.
                var from = header.From?.Split('/');
                if (from is { Length: > 2 }) owner.OnPush(from[2], type, message.Payload);
                break;
        }
    }

    private void SetStatus(ConnectionStatus status)
    {
        if (_status == status) return;
        _status = status;
        owner.OnBrokerStatus();
    }
}
