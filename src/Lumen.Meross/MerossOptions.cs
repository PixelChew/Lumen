namespace Lumen.Meross;

/// <summary>Timings. The defaults suit real bulbs; tests use much shorter ones.</summary>
internal sealed class MerossOptions
{
    /// <summary>How long one bulb gets to answer. The slowest seen on real bulbs was 1.5 s.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Once one bulb in a group has answered, how long the rest get before the group is reported.</summary>
    public TimeSpan GroupGrace { get; init; } = TimeSpan.FromSeconds(1.5);

    public TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan LongestRetry { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>A connection must last this long before the waits between retries start small again.</summary>
    public TimeSpan StableAfter { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Pause after Windows reports a network change, so Wi-Fi can finish joining.</summary>
    public TimeSpan NetworkSettle { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The bulb list is not fetched again within this time.</summary>
    public TimeSpan ListFreshFor { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan IdentifyPause { get; init; } = TimeSpan.FromMilliseconds(300);
}

/// <summary>Waits between retries: each is about twice the last, until something resets it.</summary>
internal sealed class RetryTimer(MerossOptions options)
{
    private readonly SemaphoreSlim _nudge = new(0, 1);
    private int _failures;

    public void Reset() => _failures = 0;

    /// <summary>Cuts the current wait short, for example because Wi-Fi came back.</summary>
    public void Nudge()
    {
        try { _nudge.Release(); }
        catch (SemaphoreFullException) { /* Already nudged. */ }
    }

    /// <param name="waiting">Told how long this wait will be.</param>
    public async Task WaitAsync(CancellationToken ct, Action<TimeSpan>? waiting = null)
    {
        var delay = NextDelay();
        waiting?.Invoke(delay);
        if (!await _nudge.WaitAsync(delay, ct).ConfigureAwait(false)) return;
        Lumen.Core.Log.Info("Meross", "Network changed. Trying again now");
        Reset();
        await Task.Delay(options.NetworkSettle, ct).ConfigureAwait(false);
    }

    internal TimeSpan NextDelay()
    {
        var wait = options.FirstRetry * Math.Pow(2, Math.Min(_failures++, 16));
        if (wait > options.LongestRetry) wait = options.LongestRetry;
        // A little randomness stops many retries lining up.
        return wait * (0.8 + Random.Shared.NextDouble() * 0.2);
    }
}
