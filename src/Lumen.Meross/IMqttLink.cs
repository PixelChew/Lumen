namespace Lumen.Meross;

internal enum LinkResult { Connected, Refused, Failed }

/// <summary>Holds a password, so it is a plain class that never prints its values.</summary>
internal sealed class LinkSettings
{
    public required BrokerAddress Address { get; init; }
    public required string ClientId { get; init; }
    public required string UserName { get; init; }
    public required string Password { get; init; }
    public required IReadOnlyList<string> Topics { get; init; }
}

/// <summary>One connection to a message server. It is used once and then thrown away.</summary>
internal interface IMqttLink : IAsyncDisposable
{
    /// <summary>Raised for each message, one at a time.</summary>
    event Action<ReadOnlyMemory<byte>>? Received;

    /// <summary>Finishes when a working connection ends, for whatever reason.</summary>
    Task Closed { get; }

    /// <summary>Connects and subscribes. Only throws if cancelled.</summary>
    Task<LinkResult> ConnectAsync(LinkSettings settings, CancellationToken ct);

    Task PublishAsync(string topic, byte[] payload, CancellationToken ct);

    /// <summary>Throws if the connection turns out to be dead.</summary>
    Task PingAsync(CancellationToken ct);

    /// <summary>Marks the connection as ended without waiting for the server.</summary>
    void Abort();
}
