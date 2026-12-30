using System.Diagnostics;
using System.Text;

namespace Lumen.Services.Updates;

/// <summary>
/// Gets a new version ready and swaps its folder with the one in use. A release's ready-built copy is downloaded.
/// A release without one is built on this device with the .NET SDK. The build and the swap need Windows.
/// </summary>
/// <param name="work">Where code, finished versions and the previous version are kept.</param>
/// <param name="app">The folder Lumen runs from. Its path never changes, so shortcuts and starting with Windows keep working.</param>
/// <param name="arguments">What Lumen was opened with.</param>
public sealed class DeviceInstaller(IUpdateSource source, string work, string app, IReadOnlyList<string> arguments) : IUpdateInstaller
{
    public const string HealthyVariable = "LUMEN_HEALTHY_FILE";
    private static readonly TimeSpan LongestBuild = TimeSpan.FromMinutes(90);

    private string Code => Path.Combine(work, "code");
    private string Building => Path.Combine(work, "building");
    private string Ready(string commit) => Path.Combine(work, "ready-" + commit);
    private string SwappedBack => Path.Combine(work, "swapped-back.txt");

    // The folder only gets this name once the build has finished.
    public bool IsBuilt(string commit) => File.Exists(Path.Combine(Ready(commit), "Lumen.exe"));

    public async Task BuildAsync(string commit, Action<string, int> report, CancellationToken ct)
    {
        Directory.CreateDirectory(work);
        Clear(Code);
        Clear(Building);
        foreach (var old in Directory.GetDirectories(work, "ready-*")) Clear(old);

        if (await source.DownloadAppAsync(commit, Code, percent => report("Downloading the new version", percent), ct).ConfigureAwait(false))
        {
            var folder = Directory.GetDirectories(Code).SingleOrDefault(d => File.Exists(Path.Combine(d, "Lumen.exe")))
                ?? throw new InvalidDataException("The download holds no Lumen.exe");
            Directory.Move(folder, Ready(commit));
            ClearCode();
            return;
        }

        await source.DownloadAsync(commit, Code, ct).ConfigureAwait(false);
        // GitHub puts everything in one folder named after the commit.
        var root = Directory.GetDirectories(Code).Single();
        // A version that cannot update itself would be the last one this device ever gets.
        if (!File.Exists(Path.Combine(root, "src", "Lumen.Services", "Updates", "Updater.cs")))
        {
            throw new InvalidDataException("The new version cannot update itself, so it was not installed");
        }

        await PublishAsync(root, commit, report, ct).ConfigureAwait(false);
        if (!File.Exists(Path.Combine(Building, "Lumen.exe"))) throw new InvalidDataException("The build made no Lumen.exe");
        Directory.Move(Building, Ready(commit));
        ClearCode();
    }

    private void ClearCode()
    {
        try { Clear(Code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Cleared before the next build. */ }
    }

    private async Task PublishAsync(string root, string commit, Action<string, int> report, CancellationToken ct)
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var start = new ProcessStartInfo(File.Exists(installed) ? installed : "dotnet")
        {
            WorkingDirectory = root,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
        {
            "publish", Path.Combine("src", "Lumen.App", "Lumen.App.csproj"), "-c", "Release", "-r", "win-x64",
            "-p:Platform=x64", "-p:LumenCommit=" + commit, "-o", Building,
            // Nothing may stay running afterwards, using memory and holding files.
            "-nodeReuse:false", "-p:UseSharedCompilation=false",
        }) start.ArgumentList.Add(argument);
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        // Native AOT finds the C++ tools with a program that Windows does not have on its path.
        var tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer");
        start.Environment["PATH"] = tools + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The build did not start");
        // Lights and music come first. Programs the build starts get the same low priority.
        try { process.PriorityClass = ProcessPriorityClass.Idle; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* It is only slower for the rest. */ }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(LongestBuild);
        try
        {
            await using var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(work, "build.log")) { AutoFlush = true });
            var progress = new BuildProgress();
            var errors = new BuildErrors();
            async Task Follow(StreamReader from)
            {
                while (await from.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
                {
                    log.WriteLine(line);
                    progress.Read(line);
                    errors.Read(line);
                }
            }
            var ended = Task.WhenAll(Follow(process.StandardOutput), Follow(process.StandardError), process.WaitForExitAsync(limit.Token));
            while (!ended.IsCompleted)
            {
                report(progress.Step, progress.Percent);
                await Task.WhenAny(ended, Task.Delay(2000, limit.Token)).ConfigureAwait(false);
            }
            await ended.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                foreach (var error in errors.Lines) Core.Log.Error("Updates", "Build: " + error);
            }
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { /* Already gone. */ }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("The build took too long");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException($"The build failed with code {process.ExitCode}. See build.log in the updates folder");
    }

    public async Task InstallAsync(string commit, CancellationToken ct)
    {
        var script = Path.Combine(work, "swap.ps1");
        var started = Path.Combine(work, "swap-started.txt");
        await using (var from = typeof(DeviceInstaller).Assembly.GetManifestResourceStream("swap.ps1")!)
        using (var reader = new StreamReader(from))
        {
            // Windows PowerShell only reads other alphabets correctly with the mark at the start.
            await File.WriteAllTextAsync(script, await reader.ReadToEndAsync(ct).ConfigureAwait(false), new UTF8Encoding(true), ct).ConfigureAwait(false);
        }
        File.Delete(started);
        File.Delete(SwappedBack);

        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            // Not the app folder, which could then not be renamed.
            WorkingDirectory = work,
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script,
            "-LumenId", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-App", app, "-Ready", Ready(commit), "-Work", work, "-Commit", commit,
        }) start.ArgumentList.Add(argument);
        // Passed on this way because options starting with a dash would be read as the script's own.
        start.Environment["LUMEN_ARGUMENTS"] = string.Join(' ', arguments);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The swap did not start");
        // Lumen only closes when something is there to open it again.
        for (var i = 0; i < 120 && !File.Exists(started); i++)
        {
            if (process.HasExited) break;
            await Task.Delay(250, ct).ConfigureAwait(false);
        }
        if (File.Exists(started)) return;
        try { process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* Already gone. */ }
        throw new InvalidOperationException("The swap did not start");
    }

    public string? TakeSwappedBack()
    {
        try
        {
            if (!File.Exists(SwappedBack)) return null;
            var commit = File.ReadAllText(SwappedBack).Trim();
            File.Delete(SwappedBack);
            return commit;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public IReadOnlyList<string> TakeSwapNotes()
    {
        try
        {
            var log = Path.Combine(work, "swap.log");
            if (!File.Exists(log)) return [];
            var read = Path.Combine(work, "swap-read.txt");
            var lines = File.ReadAllLines(log);
            var seen = File.Exists(read) && int.TryParse(File.ReadAllText(read), out var count) && count <= lines.Length ? count : 0;
            if (seen == lines.Length) return [];
            File.WriteAllText(read, lines.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return lines[seen..];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Tells the swap that this version opened and is still running. Does nothing on a normal start.</summary>
    public static void ReportHealthy()
    {
        if (Environment.GetEnvironmentVariable(HealthyVariable) is not { Length: > 0 } file) return;
        try { File.WriteAllText(file, "ok"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Core.Log.Warning("Updates", "Could not report that the update works", e); }
    }

    private static void Clear(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
