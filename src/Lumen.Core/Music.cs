namespace Lumen.Core;

public sealed record Speaker(string Id, string Name, string Host, int Port, bool IsGroup);

public sealed record NowPlaying(string Title, string Artist, string? Album, Uri? Cover, TimeSpan Length, TimeSpan Position, bool IsPlaying, int Volume);

/// <summary>Controls music that is already playing on a cast speaker. It never starts or stops a cast.</summary>
public interface IMusicService : IAsyncDisposable
{
    IReadOnlyList<Speaker> Speakers { get; }
    event EventHandler? SpeakersChanged;

    /// <summary>Null when nothing is playing.</summary>
    NowPlaying? Current { get; }
    event EventHandler<NowPlaying?>? CurrentChanged;

    Task SelectSpeakerAsync(string speakerId, CancellationToken ct = default);
    Task PlayAsync(CancellationToken ct = default);
    Task PauseAsync(CancellationToken ct = default);
    Task NextAsync(CancellationToken ct = default);
    Task PreviousAsync(CancellationToken ct = default);
    Task SeekAsync(TimeSpan position, CancellationToken ct = default);
    /// <summary>0 to 100.</summary>
    Task SetVolumeAsync(int volume, CancellationToken ct = default);
}
