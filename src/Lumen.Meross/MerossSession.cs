namespace Lumen.Meross;

/// <summary>What Meross hands out after a sign in. Holds secrets, so it never prints them.</summary>
internal sealed class MerossSession
{
    public required string Token { get; init; }
    public required string Key { get; init; }
    public required string UserId { get; init; }
    /// <summary>The web address of the account's region.</summary>
    public required string ApiBase { get; init; }
    public string? MqttDomain { get; init; }

    public override string ToString() => nameof(MerossSession);
}

/// <summary>
/// Reads the server addresses Meross sends back. Only Meross's own addresses are accepted,
/// and only over an encrypted connection, so a bad reply cannot send the sign in elsewhere.
/// </summary>
internal static class MerossAddress
{
    public const string DefaultBroker = "mqtt.meross.com";
    public const int DefaultPort = 443;

    public static string? HttpBase(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var text = address.Contains("://", StringComparison.Ordinal) ? address : "https://" + address;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && IsMeross(uri.Host) ? "https://" + uri.Host : null;
    }

    public static BrokerAddress? Broker(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var parts = address.Trim().Split(':');
        if (parts.Length > 2 || !IsMeross(parts[0])) return null;
        if (parts.Length == 1) return new BrokerAddress(parts[0], DefaultPort);
        return ushort.TryParse(parts[1], out var port) && port > 0 ? new BrokerAddress(parts[0], port) : null;
    }

    private static bool IsMeross(string host) =>
        host.EndsWith(".meross.com", StringComparison.OrdinalIgnoreCase)
        && Uri.CheckHostName(host) == UriHostNameType.Dns;
}

internal sealed record BrokerAddress(string Host, int Port);
