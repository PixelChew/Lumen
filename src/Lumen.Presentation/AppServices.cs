using Lumen.Core;
using Lumen.Core.Theming;

namespace Lumen.Presentation;

/// <summary>Everything the screens talk to. Sample mode swaps every one of these for a fake.</summary>
public sealed record AppServices(
    IBulbAccount Account,
    IBulbService Bulbs,
    IWeatherService Weather,
    ISettingsStore Settings,
    IDeviceStatus Device,
    TimeProvider Time,
    Action CheckConnection,
    IPlaceService Places,
    ISystemControls System,
    Func<IMusicService> Music,
    ICoverReader Covers,
    IUpdates? Updates = null,
    IBackupService? Backup = null,
    IPicksService? Picks = null,
    IThemeStore? Themes = null,
    ILocalBulbSetup? TapoSetup = null,
    IReadOnlyList<ILanBulbSetup>? LanSetups = null);

/// <summary>The things System can do to this device.</summary>
public interface ISystemControls
{
    /// <summary>Opens the Windows list of networks.</summary>
    void ChangeNetwork();
    /// <summary>Closes Lumen and opens it again.</summary>
    void RestartLumen();
    /// <summary>Restarts Windows.</summary>
    void Restart();
    void ShutDown();
    void Exit();
    bool StartsWithWindows { get; set; }
}

public interface ICoverReader
{
    /// <summary>The two main colours of a cover. Null when it cannot be read.</summary>
    Task<Look.CoverColours?> MainColoursAsync(Uri cover, CancellationToken ct = default);
}

public static class StartupOptions
{
    public static bool IsSample(IEnumerable<string> args) => args.Contains("--sample", StringComparer.OrdinalIgnoreCase);

    /// <summary>Sample mode only: a window the size the screens are designed for, in place of full screen.</summary>
    public static bool IsWindowed(IEnumerable<string> args) => IsSample(args) && args.Contains("--window", StringComparer.OrdinalIgnoreCase);

    public static bool Has(IEnumerable<string> args, string name) => args.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The word after a name, such as --music paused. Null when it is missing.</summary>
    public static string? Word(IEnumerable<string> args, string name) =>
        args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();

    /// <summary>The number after a name, such as --lights 9 or --battery 20. Null when it is missing.</summary>
    public static int? Number(IEnumerable<string> args, string name) =>
        int.TryParse(args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(), out var value) ? value : null;
}
