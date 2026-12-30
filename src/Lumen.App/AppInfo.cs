using System.Reflection;

namespace Lumen.App;

public static class AppInfo
{
    /// <summary>Set once, in the project file.</summary>
    public static string VersionText { get; } =
        "Lumen " + (typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");

    /// <summary>The number alone, such as 1.0.2.</summary>
    public static string Version { get; } = VersionText.Split(' ')[1];

    /// <summary>The commit an update was built from. Null for a copy that was built by hand.</summary>
    public static string? Commit { get; } =
        typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Commit")?.Value;
}
