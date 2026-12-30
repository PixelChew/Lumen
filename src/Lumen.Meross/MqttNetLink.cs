using System.Buffers;
using System.Security.Cryptography.X509Certificates;
using Lumen.Core;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Lumen.Meross;

/// <summary>The real connection, using MQTTnet. This is the only file that knows about MQTTnet.</summary>
internal sealed class MqttNetLink : IMqttLink
{
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MqttNetLink()
    {
        _client.ApplicationMessageReceivedAsync += e =>
        {
            Received?.Invoke(e.ApplicationMessage.Payload.ToArray());
            return Task.CompletedTask;
        };
        _client.DisconnectedAsync += _ =>
        {
            Abort();
            return Task.CompletedTask;
        };
    }

    public event Action<ReadOnlyMemory<byte>>? Received;

    public Task Closed => _closed.Task;

    public void Abort() => _closed.TrySetResult();

    public async Task<LinkResult> ConnectAsync(LinkSettings settings, CancellationToken ct)
    {
        // Certificates are fully checked: trusted issuer, right name, in date. Only the separate
        // online "was it cancelled" lookup is off, as in HttpClient, because it can block connecting.
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(settings.Address.Host, settings.Address.Port)
            .WithTlsOptions(tls => tls.UseTls().WithRevocationMode(X509RevocationMode.NoCheck))
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId(settings.ClientId)
            .WithCredentials(settings.UserName, settings.Password)
            .WithCleanSession()
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

        var subscribe = new MqttClientSubscribeOptionsBuilder();
        foreach (var topic in settings.Topics)
        {
            subscribe.WithTopicFilter(topic, MqttQualityOfServiceLevel.AtLeastOnce);
        }

        try
        {
            var connected = await _client.ConnectAsync(options, ct).ConfigureAwait(false);
            if (connected.ResultCode is MqttClientConnectResultCode.NotAuthorized
                or MqttClientConnectResultCode.BadUserNameOrPassword) return LinkResult.Refused;
            if (connected.ResultCode != MqttClientConnectResultCode.Success)
            {
                Log.Warning("Meross", $"The server answered {connected.ResultCode}");
                return LinkResult.Failed;
            }

            var subscribed = await _client.SubscribeAsync(subscribe.Build(), ct).ConfigureAwait(false);
            // 0 to 2 mean accepted. Anything higher is a refusal.
            return subscribed.Items.All(item => (int)item.ResultCode <= 2) ? LinkResult.Connected : LinkResult.Failed;
        }
        catch (Exception e)
        {
            // The details may name the account, so they stop here. Only the kind of error is logged.
            ct.ThrowIfCancellationRequested();
            Log.Warning("Meross", $"Server connection failed: {e.GetType().Name}");
            return LinkResult.Failed;
        }
    }

    public Task PublishAsync(string topic, byte[] payload, CancellationToken ct) =>
        _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
            .Build(), ct);

    public Task PingAsync(CancellationToken ct) => _client.PingAsync(ct);

    public async ValueTask DisposeAsync()
    {
        Abort();
        if (_client.IsConnected)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await _client.DisconnectAsync(new MqttClientDisconnectOptions(), limit.Token).ConfigureAwait(false); }
            catch (Exception) { /* Leaving anyway. */ }
        }
        _client.Dispose();
    }
}
