using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lumen.Meross;

// The shapes Meross sends and expects. These are plain classes, not records, on purpose:
// a record prints every value in ToString, and some of these hold secrets.

internal sealed class HttpEnvelope
{
    public required string Params { get; init; }
    public required string Sign { get; init; }
    public required long Timestamp { get; init; }
    public required string Nonce { get; init; }
}

internal sealed class HttpReply
{
    public int? ApiStatus { get; init; }
    public JsonElement Data { get; init; }
}

internal sealed class SignInParams
{
    public required string Email { get; init; }
    public required string Password { get; init; }
    public string AccountCountryCode { get; init; } = "us";
    public int Encryption { get; init; } = 1;
    public int Agree { get; init; }
    public required ClientInfo MobileInfo { get; init; }
    public string? MfaCode { get; init; }
}

internal sealed class ClientInfo
{
    public string DeviceModel { get; init; } = "PC";
    public string MobileOsVersion { get; init; } = "11";
    public string MobileOs { get; init; } = "Windows";
    public required string Uuid { get; init; }
    public string Carrier { get; init; } = "";
}

internal sealed class LogParams
{
    public string System { get; init; } = "Windows";
    public string Vendor { get; init; } = "meross";
    public required string Uuid { get; init; }
    public string Extra { get; init; } = "";
    public string Model { get; init; } = "PC";
    public string Version { get; init; } = "11";
}

internal sealed class EmptyParams;

internal sealed class SignInData
{
    public string? Token { get; init; }
    public string? Key { get; init; }
    /// <summary>Text or a number, so it is read as either.</summary>
    public JsonElement Userid { get; init; }
    public string? Domain { get; init; }
    public string? MqttDomain { get; init; }
}

internal sealed class DeviceInfo
{
    public string? Uuid { get; init; }
    public int? OnlineStatus { get; init; }
    public string? DevName { get; init; }
    public string? DeviceType { get; init; }
    public string? FmwareVersion { get; init; }
    public string? Domain { get; init; }
    public string? ReservedDomain { get; init; }
}

internal sealed class Message
{
    public MessageHeader? Header { get; init; }
    public JsonElement Payload { get; init; }
}

internal sealed class MessageHeader
{
    public string? From { get; init; }
    public string? MessageId { get; init; }
    public string? Method { get; init; }
    public string? Namespace { get; init; }
    public int PayloadVersion { get; init; } = 1;
    public string? Sign { get; init; }
    public long Timestamp { get; init; }
    public string? TriggerSrc { get; init; }
    public string? Uuid { get; init; }
}

internal sealed class LightPayload
{
    public required LightWire Light { get; init; }
}

internal sealed class LightWire
{
    public int? Capacity { get; init; }
    public int? Channel { get; init; }
    public int? Gradual { get; init; }
    public int? Luminance { get; init; }
    public long? Rgb { get; init; }
    public int? Temperature { get; init; }
    public int? Onoff { get; init; }
}

internal sealed class TogglePayload
{
    public required ToggleWire Togglex { get; init; }
}

internal sealed class ToggleWire
{
    public int? Channel { get; init; }
    public int? Onoff { get; init; }
}

internal sealed class OnlineWire
{
    public int? Status { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(HttpEnvelope))]
[JsonSerializable(typeof(HttpReply))]
[JsonSerializable(typeof(SignInParams))]
[JsonSerializable(typeof(LogParams))]
[JsonSerializable(typeof(EmptyParams))]
[JsonSerializable(typeof(SignInData))]
[JsonSerializable(typeof(DeviceInfo[]))]
[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(LightPayload))]
[JsonSerializable(typeof(TogglePayload))]
[JsonSerializable(typeof(OnlineWire))]
[JsonSerializable(typeof(MerossSession))]
internal sealed partial class MerossJson : JsonSerializerContext;
