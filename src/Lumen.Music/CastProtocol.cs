using System.Text.Json.Serialization;

namespace Lumen.Music;

internal static class CastProtocol
{
    public const string YouTubeMusicAppId = "2DB7CC49";
    public const int DefaultPort = 8009;
    public const string DefaultSourceId = "sender-0";
    public const string DefaultReceiverId = "receiver-0";

    public const string NsConnection = "urn:x-cast:com.google.cast.tp.connection";
    public const string NsHeartbeat = "urn:x-cast:com.google.cast.tp.heartbeat";
    public const string NsReceiver = "urn:x-cast:com.google.cast.receiver";
    public const string NsMedia = "urn:x-cast:com.google.cast.media";

    public const string TypeConnect = "CONNECT";
    public const string TypeClose = "CLOSE";
    public const string TypePing = "PING";
    public const string TypePong = "PONG";
    public const string TypeGetStatus = "GET_STATUS";
    public const string TypeReceiverStatus = "RECEIVER_STATUS";
    public const string TypeMediaStatus = "MEDIA_STATUS";
    public const string TypePlay = "PLAY";
    public const string TypePause = "PAUSE";
    public const string TypeSeek = "SEEK";
    public const string TypeQueueUpdate = "QUEUE_UPDATE";
    public const string TypeSetVolume = "SET_VOLUME";

    public const string PlayerStatePlaying = "PLAYING";
    public const string PlayerStatePaused = "PAUSED";
    public const string PlayerStateBuffering = "BUFFERING";
    public const string PlayerStateIdle = "IDLE";
}

internal sealed class CastSimpleMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }
}

internal sealed class CastRequestMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("requestId")]
    public required int RequestId { get; init; }
}

internal sealed class CastMediaCommandMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("requestId")]
    public required int RequestId { get; init; }

    [JsonPropertyName("mediaSessionId")]
    public required long MediaSessionId { get; init; }
}

internal sealed class CastQueueUpdateMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("requestId")]
    public required int RequestId { get; init; }

    [JsonPropertyName("mediaSessionId")]
    public required long MediaSessionId { get; init; }

    [JsonPropertyName("jump")]
    public required int Jump { get; init; }
}

internal sealed class CastSeekMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("requestId")]
    public required int RequestId { get; init; }

    [JsonPropertyName("mediaSessionId")]
    public required long MediaSessionId { get; init; }

    [JsonPropertyName("currentTime")]
    public required double CurrentTime { get; init; }
}

internal sealed class CastSetVolumeMessage
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("requestId")]
    public required int RequestId { get; init; }

    [JsonPropertyName("volume")]
    public required CastVolumeLevel Volume { get; init; }
}

internal sealed class CastVolumeLevel
{
    [JsonPropertyName("level")]
    public required double Level { get; init; }
}

internal sealed class CastEnvelope
{
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("requestId")]
    public int? RequestId { get; init; }
}

internal sealed class ReceiverStatusMessage
{
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("requestId")]
    public int? RequestId { get; init; }

    [JsonPropertyName("status")]
    public ReceiverStatus? Status { get; init; }
}

internal sealed class ReceiverStatus
{
    [JsonPropertyName("applications")]
    public CastApplication[]? Applications { get; init; }

    [JsonPropertyName("volume")]
    public CastVolume? Volume { get; init; }
}

internal sealed class CastApplication
{
    [JsonPropertyName("appId")]
    public string? AppId { get; init; }

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("transportId")]
    public string? TransportId { get; init; }

    [JsonPropertyName("isIdleScreen")]
    public bool? IsIdleScreen { get; init; }

    [JsonPropertyName("namespaces")]
    public CastNamespaceEntry[]? Namespaces { get; init; }
}

internal sealed class CastNamespaceEntry
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

internal sealed class CastVolume
{
    [JsonPropertyName("level")]
    public double? Level { get; init; }

    [JsonPropertyName("muted")]
    public bool? Muted { get; init; }
}

internal sealed class MediaStatusMessage
{
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("requestId")]
    public int? RequestId { get; init; }

    [JsonPropertyName("status")]
    public MediaStatusEntry[]? Status { get; init; }
}

internal sealed class MediaStatusEntry
{
    [JsonPropertyName("mediaSessionId")]
    public long? MediaSessionId { get; init; }

    [JsonPropertyName("playerState")]
    public string? PlayerState { get; init; }

    [JsonPropertyName("currentTime")]
    public double? CurrentTime { get; init; }

    [JsonPropertyName("playbackRate")]
    public double? PlaybackRate { get; init; }

    [JsonPropertyName("media")]
    public MediaInformation? Media { get; init; }
}

internal sealed class MediaInformation
{
    [JsonPropertyName("contentId")]
    public string? ContentId { get; init; }

    [JsonPropertyName("duration")]
    public double? Duration { get; init; }

    [JsonPropertyName("metadata")]
    public MediaMetadata? Metadata { get; init; }
}

internal sealed class MediaMetadata
{
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("artist")]
    public string? Artist { get; init; }

    [JsonPropertyName("subtitle")]
    public string? Subtitle { get; init; }

    [JsonPropertyName("albumName")]
    public string? AlbumName { get; init; }

    [JsonPropertyName("images")]
    public MediaImage[]? Images { get; init; }
}

internal sealed class MediaImage
{
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    [JsonPropertyName("width")]
    public int? Width { get; init; }

    [JsonPropertyName("height")]
    public int? Height { get; init; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CastSimpleMessage))]
[JsonSerializable(typeof(CastRequestMessage))]
[JsonSerializable(typeof(CastMediaCommandMessage))]
[JsonSerializable(typeof(CastQueueUpdateMessage))]
[JsonSerializable(typeof(CastSeekMessage))]
[JsonSerializable(typeof(CastSetVolumeMessage))]
[JsonSerializable(typeof(CastEnvelope))]
[JsonSerializable(typeof(ReceiverStatusMessage))]
[JsonSerializable(typeof(MediaStatusMessage))]
internal sealed partial class CastJsonContext : JsonSerializerContext;
