using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;

namespace Lumen.Presentation.Screens;

public sealed record SpeakerChoice(string Id, string Name, bool IsGroup, bool IsChosen);

/// <summary>
/// The music already playing on the chosen speaker, for Home and the Music screen.
/// Nothing looks for speakers until one has been chosen or the list is opened.
/// </summary>
public sealed partial class MusicViewModel : ObservableObject, IAsyncDisposable
{
    public static readonly TimeSpan PausedOnHome = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(250);
    private static readonly CoverColours Neutral = new(new(0x3F, 0x3A, 0x52), new(0x3F, 0x3A, 0x52));

    private readonly Func<IMusicService> _create;
    private readonly ICoverReader _covers;
    private readonly IUiThread _ui;
    private readonly TimeProvider _time;
    private readonly Action<string> _keepSpeaker;
    private readonly CancellationTokenSource _stop = new();
    private IMusicService? _music;
    private string? _speakerId;
    private string? _joinedId;
    private TaskCompletionSource? _found;
    private DateTimeOffset? _pausedAt;
    private CancellationTokenSource? _seek;
    private CancellationTokenSource? _volumeChange;

    internal MusicViewModel(Func<IMusicService> create, ICoverReader covers, IUiThread ui, TimeProvider time, Action<string> keepSpeaker) =>
        (_create, _covers, _ui, _time, _keepSpeaker) = (create, covers, ui, time, keepSpeaker);

    /// <summary>Home shares its top row with the music while this is true.</summary>
    [ObservableProperty] public partial bool IsOnHome { get; private set; }
    [ObservableProperty] public partial bool HasMusic { get; private set; }
    /// <summary>The speaker could not be reached. It is tried again every 30 minutes, or when one is chosen.</summary>
    [ObservableProperty] public partial bool IsFailed { get; private set; }
    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Artist { get; private set; } = "";
    /// <summary>The artist and the album, or whichever of the two is known.</summary>
    [ObservableProperty] public partial string Byline { get; private set; } = "";
    [ObservableProperty] public partial Uri? Cover { get; private set; }
    [ObservableProperty] public partial CoverColours Colours { get; private set; } = Neutral;
    [ObservableProperty] public partial double Length { get; private set; } = 1;
    [ObservableProperty] public partial string PositionText { get; private set; } = "";
    [ObservableProperty] public partial string LengthText { get; private set; } = "";
    [ObservableProperty] public partial string SpeakerName { get; private set; } = "Choose a speaker";
    [ObservableProperty] public partial IReadOnlyList<SpeakerChoice> Speakers { get; private set; } = [];

    /// <summary>Seconds into the song. Setting it jumps there once the finger settles.</summary>
    public double Position
    {
        get => _position;
        set
        {
            if (double.IsNaN(value) || Math.Abs(value - _position) < 1) return;
            _position = Math.Clamp(value, 0, Length);
            PositionText = Clocked(_position);
            OnPropertyChanged();
            var to = TimeSpan.FromSeconds(_position);
            Settle("seek", ref _seek, (music, ct) => music.SeekAsync(to, ct));
        }
    }
    private double _position;

    /// <summary>0 to 100.</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            var whole = (int)Math.Round(Math.Clamp(double.IsNaN(value) ? 0 : value, 0, 100));
            if (whole == (int)_volume) return;
            _volume = whole;
            OnPropertyChanged();
            Settle("volume", ref _volumeChange, (music, ct) => music.SetVolumeAsync(whole, ct));
        }
    }
    private double _volume;

    /// <summary>Joins the speaker chosen last time. False when it is not found in time.</summary>
    internal async Task<bool> ConnectAsync(string speakerId, TimeSpan longest)
    {
        _speakerId = speakerId;
        _found = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LookForSpeakers();
        ShowSpeakers();
        try { await _found.Task.WaitAsync(longest, _stop.Token).ConfigureAwait(false); }
        catch (Exception e)
        {
            if (e is TimeoutException) Log.Warning("Media", "The chosen speaker was not found in time");
            return false;
        }
        return true;
    }

    /// <summary>Stops looking for the speaker until the next try.</summary>
    internal void SetFailed(bool isFailed)
    {
        IsFailed = isFailed;
        if (!isFailed || _music is not { } music) return;
        _music = null;
        _joinedId = null;
        music.SpeakersChanged -= OnSpeakers;
        music.CurrentChanged -= OnCurrent;
        _ = Task.Run(async () => await music.DisposeAsync().ConfigureAwait(false));
        Show();
    }

    /// <summary>Starts looking for speakers. Called when a list of them is opened.</summary>
    public void LookForSpeakers()
    {
        if (_music is not null || _stop.IsCancellationRequested) return;
        _music = _create();
        _music.SpeakersChanged += OnSpeakers;
        _music.CurrentChanged += OnCurrent;
        ShowSpeakers();
        Show();
    }

    public void Choose(string speakerId)
    {
        if (_speakerId != speakerId) _joinedId = null;
        _speakerId = speakerId;
        _keepSpeaker(speakerId);
        var name = _music?.Speakers.FirstOrDefault(s => s.Id == speakerId)?.Name;
        Log.Info("Media", name is null ? "Speaker chosen" : $"Speaker chosen: {name}");
        ShowSpeakers();
    }

    public void PlayOrPause()
    {
        if (!HasMusic) return;
        if (IsPlaying) Send("pause", (m, ct) => m.PauseAsync(ct));
        else Send("play", (m, ct) => m.PlayAsync(ct));
    }

    public void Next() => Send("next", (m, ct) => m.NextAsync(ct));
    public void Previous() => Send("previous", (m, ct) => m.PreviousAsync(ct));

    /// <summary>Moves the position along, and gives Home back to the weather five minutes after a pause.</summary>
    public void Tick() => Show();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_music is null) return;
        _music.SpeakersChanged -= OnSpeakers;
        _music.CurrentChanged -= OnCurrent;
        await _music.DisposeAsync().ConfigureAwait(false);
    }

    private void OnSpeakers(object? sender, EventArgs e) => _ui.Post(ShowSpeakers);
    private void OnCurrent(object? sender, NowPlaying? e) => _ui.Post(Show);

    private void ShowSpeakers()
    {
        if (_music is null) return;
        var found = _music.Speakers;
        Speakers = [.. found.Select(s => new SpeakerChoice(s.Id, s.Name, s.IsGroup, s.Id == _speakerId))];
        if (found.FirstOrDefault(s => s.Id == _speakerId) is not { } speaker)
        {
            // Joined again when it comes back.
            _joinedId = null;
            return;
        }
        SpeakerName = speaker.Name;
        IsFailed = false;
        _found?.TrySetResult();
        if (_joinedId == speaker.Id) return;
        _joinedId = speaker.Id;
        Send("join", (m, ct) => m.SelectSpeakerAsync(speaker.Id, ct));
    }

    private void Show()
    {
        var now = _music?.Current;
        HasMusic = now is not null;
        if (now is null)
        {
            IsPlaying = IsOnHome = false;
            _pausedAt = null;
            return;
        }
        if (Title != now.Title || IsPlaying != now.IsPlaying) Log.Info("Media", $"{(now.IsPlaying ? "Playing" : "Paused")}: {now.Title}");
        (Title, Artist, IsPlaying) = (now.Title, now.Artist, now.IsPlaying);
        Byline = string.Join(" • ", new[] { now.Artist, now.Album }.Where(part => !string.IsNullOrWhiteSpace(part)));
        _pausedAt = now.IsPlaying ? null : _pausedAt ?? _time.GetUtcNow();
        IsOnHome = _pausedAt is not { } paused || _time.GetUtcNow() - paused < PausedOnHome;
        var length = Math.Max(1, now.Length.TotalSeconds);
        if (length != Length)
        {
            // A new song. Going to the start first stops a shorter slider from looking like a jump to its end.
            _seek?.Cancel();
            _seek = null;
            _position = 0;
            OnPropertyChanged(nameof(Position));
            Length = length;
        }
        LengthText = Clocked(now.Length.TotalSeconds);
        // While a finger is on a slider its own value stays.
        if (_seek is null)
        {
            _position = Math.Clamp(now.Position.TotalSeconds, 0, Length);
            PositionText = Clocked(_position);
            OnPropertyChanged(nameof(Position));
        }
        if (_volumeChange is null) SetProperty(ref _volume, now.Volume, nameof(Volume));
        if (Equals(Cover, now.Cover)) return;
        Cover = now.Cover;
        if (now.Cover is { } cover) _ = FindColoursAsync(cover);
        else Colours = Neutral;
    }

    private async Task FindColoursAsync(Uri cover)
    {
        CoverColours? colours;
        try { colours = await _covers.MainColoursAsync(cover, _stop.Token).ConfigureAwait(false); }
        catch (Exception e)
        {
            if (!_stop.IsCancellationRequested) Log.Warning("Media", "Could not read the album art", e);
            colours = null;
        }
        _ui.Post(() => { if (Equals(Cover, cover)) Colours = colours ?? Neutral; });
    }

    private void Send(string what, Func<IMusicService, CancellationToken, Task> action)
    {
        if (_music is not { } music) return;
        Log.Info("Media", $"Asked the speaker: {what}");
        _ = SendAsync(music, what, action, _stop.Token);
    }

    private async Task SendAsync(IMusicService music, string what, Func<IMusicService, CancellationToken, Task> action, CancellationToken ct)
    {
        try { await action(music, ct).ConfigureAwait(false); }
        // The speaker reports what is really playing, and that is what shows.
        catch (Exception e)
        {
            if (!ct.IsCancellationRequested) Log.Warning("Media", $"Media command failed: {what}", e);
        }
        _ui.Post(Show);
    }

    /// <summary>Sends only the last value of a slide.</summary>
    private void Settle(string what, ref CancellationTokenSource? running, Func<IMusicService, CancellationToken, Task> action)
    {
        running?.Cancel();
        if (_music is not { } music) return;
        var mine = running = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _ = RunAsync();

        async Task RunAsync()
        {
            try
            {
                await Task.Delay(SettleTime, mine.Token).ConfigureAwait(false);
                Log.Info("Media", $"Asked the speaker: {what}");
                await action(music, mine.Token).ConfigureAwait(false);
            }
            catch (Exception) when (mine.IsCancellationRequested) { return; }
            // As above.
            catch (Exception e) { Log.Warning("Media", $"Media command failed: {what}", e); }
            _ui.Post(() =>
            {
                if (_seek == mine) _seek = null;
                if (_volumeChange == mine) _volumeChange = null;
                Show();
            });
        }
    }

    internal static string Clocked(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }
}