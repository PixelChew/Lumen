using Lumen.Core;

namespace Lumen.Presentation.Screens;

/// <summary>A settings row describes one provider independently of the room's aggregate connection.
/// It contains no authentication material or network addresses.</summary>
public sealed record LightingProviderSummary(string Id, string Name, string Connection, ConnectionStatus Status,
    bool IsConfigured, string Detail, string ManageText)
{
    public string StatusText => !IsConfigured ? "Not connected" : Status switch
    {
        ConnectionStatus.Connected => "Connected",
        ConnectionStatus.Connecting => "Connecting…",
        ConnectionStatus.Offline => "Offline",
        _ => "Sign-in required",
    };

    public static string NameForBulb(string id)
    {
        var colon = id.IndexOf(':');
        return colon < 0 ? "Meross" : id[..colon] switch
        {
            "tapo" => "Tapo",
            "surplife" => "Surplife",
            "xiaomi" => "Xiaomi / Yeelight",
            _ => "Other provider",
        };
    }
}
