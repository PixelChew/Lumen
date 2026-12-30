namespace Lumen.Core;

public enum LightMode { Colour, White }

/// <summary>How one bulb is set. Brightness is 1 to 100. Warmth is 0 (warm) to 100 (cool).</summary>
public sealed record LightState(bool IsOn, int Brightness, LightMode Mode, byte R, byte G, byte B, int Warmth);

/// <summary>A change to one or more bulbs. Anything left null stays as it is.</summary>
public sealed record LightChange
{
    public bool? IsOn { get; init; }
    public int? Brightness { get; init; }
    public (byte R, byte G, byte B)? Colour { get; init; }
    public int? Warmth { get; init; }
}

/// <summary>A button that sets several lights at once. It remembers how each of its bulbs should look.</summary>
public sealed record Routine(string Id, string Name, string Icon, IReadOnlyDictionary<string, LightState> Bulbs)
{
    /// <summary>When it runs by itself. Null when it never has.</summary>
    public RoutineSchedule? Schedule { get; init; }
}

/// <summary>A time of day on chosen days, by the clock on the wall.</summary>
public sealed record RoutineSchedule(TimeOnly Time, IReadOnlyList<DayOfWeek> Days, bool IsOn)
{
    /// <summary>
    /// Every time up to and including this one has been dealt with. It is what the clock on the wall said, so changing
    /// time zone or daylight saving does not bring the same time round twice. Null until Lumen first sees the schedule.
    /// </summary>
    public DateTime? Last { get; init; }
}

public sealed record Bulb(string Id, string Name, string Model, string Firmware);

/// <summary>What a tile shows: a single bulb, or a group of any size. There is no fixed limit.</summary>
public sealed record Light(string Id, string Name, IReadOnlyList<string> BulbIds)
{
    public bool IsGroup => BulbIds.Count > 1;
}

public sealed record BulbStatus(string BulbId, bool IsReachable, LightState? State);

public sealed record BulbResult(string BulbId, bool Succeeded, string? Problem = null);

public enum ConnectionStatus { SignedOut, Connecting, Connected, Offline }

/// <summary>Talks to the bulbs. The app never knows which service is behind it.</summary>
public interface IBulbService : IAsyncDisposable
{
    ConnectionStatus Status { get; }
    event EventHandler<ConnectionStatus>? StatusChanged;

    /// <summary>Raised for any change, including one made in another app.</summary>
    event EventHandler<BulbStatus>? BulbChanged;

    Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default);
    Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default);

    /// <summary>Sends the change to every bulb at the same time and reports on each one.</summary>
    Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default);

    /// <summary>Flashes a bulb so it can be found, then puts it back exactly as it was.</summary>
    Task IdentifyAsync(string bulbId, CancellationToken ct = default);
}

public enum SignInResult { Success, WrongDetails, CodeNeeded, WrongCode, NoConnection }

public interface IBulbAccount
{
    bool IsSignedIn { get; }
    /// <summary>The address signed in with, for showing in settings. Null when signed out.</summary>
    string? Email { get; }
    /// <summary>The password is used once and never stored or logged.</summary>
    Task<SignInResult> SignInAsync(string email, string password, string? code = null, CancellationToken ct = default);
    /// <summary>Signs back in from the saved token when the app starts.</summary>
    Task<bool> RestoreAsync(CancellationToken ct = default);
    Task SignOutAsync(CancellationToken ct = default);
}

/// <summary>Keeps small secrets encrypted for this Windows user.</summary>
public interface ISecretStore
{
    string? Read(string name);
    void Write(string name, string value);
    void Delete(string name);
}

/// <summary>How a Tapo connection talks to its lights.</summary>
public enum TapoConnectionMode { Local, Cloud }

/// <summary>Setup for a brand that signs in with an account, either on the home Wi-Fi or through its cloud.
/// Credentials are never part of Settings or a backup. Changes take effect at the next launch.</summary>
public interface ILocalBulbSetup
{
    int LightCount { get; }
    bool UsesCloud { get; }
    /// <summary>Null when the lights were found and saved, otherwise what to tell the person.</summary>
    Task<string?> ConfigureAsync(string username, string password, TapoConnectionMode mode = TapoConnectionMode.Local, CancellationToken ct = default);
    void Forget();
}

/// <summary>Setup for a brand that only needs its lights found on the home network.</summary>
public interface ILanBulbSetup
{
    string Id { get; }
    string Name { get; }
    string Instructions { get; }
    int LightCount { get; }
    /// <summary>Null when lights were found and saved, otherwise what to tell the person.</summary>
    Task<string?> ConfigureAsync(CancellationToken ct = default);
    void Forget();
}
