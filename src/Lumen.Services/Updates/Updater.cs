using System.Globalization;
using Lumen.Core;

namespace Lumen.Services.Updates;

/// <summary>Makes a new version ready beside the running one, then swaps them.</summary>
public interface IUpdateInstaller
{
    /// <summary>The version was built earlier and only has to be installed.</summary>
    bool IsBuilt(string commit);

    /// <summary>Downloads and builds. Throws when that fails.</summary>
    /// <param name="report">Told about each step and how far along it is. Called from any thread.</param>
    Task BuildAsync(string commit, Action<string, int> report, CancellationToken ct);

    /// <summary>Hands over to the part that swaps the versions once Lumen has closed. Throws when that part does not start.</summary>
    Task InstallAsync(string commit, CancellationToken ct);

    /// <summary>The version that would not open and was swapped back, or null.</summary>
    string? TakeSwappedBack();

    /// <summary>What the swap has written since this was last asked.</summary>
    IReadOnlyList<string> TakeSwapNotes();
}

/// <summary>
/// Looks for a new release every five minutes. It is built and installed between 2 and 5 at night,
/// or right away when the release's title or notes hold [immediate].
/// </summary>
public sealed class Updater : IUpdates, IDisposable
{
    public const string SecretName = "github-key";
    public const int NightStarts = 2;
    public const int NightEnds = 5;
    /// <summary>How many times Lumen tries one version by itself. Check now always tries again.</summary>
    public const int MostTries = 3;
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);

    private readonly IUpdateSource _source;
    private readonly IUpdateInstaller _installer;
    private readonly ISecretStore _secrets;
    private readonly TimeProvider _time;
    private readonly string? _installed;
    private readonly string _statePath;
    private readonly string _readPath;
    private readonly string? _version;
    private readonly Action _close;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private volatile string _status;
    private volatile UpdateProgress? _progress;
    private bool _checkFailed;
    private int _asked;

    /// <param name="installed">The commit this copy was built from. Null for a copy that was built by hand.</param>
    /// <param name="close">Closes Lumen so that the swap can happen.</param>
    /// <param name="version">The version number of this copy, for its notes.</param>
    public Updater(IUpdateSource source, IUpdateInstaller installer, ISecretStore secrets, TimeProvider time, string? installed, string folder, Action close, string? version = null)
    {
        (_source, _installer, _secrets, _time, _installed, _close) = (source, installer, secrets, time, installed, close);
        _statePath = Path.Combine(folder, "state.json");
        _readPath = Path.Combine(folder, "news-read.txt");
        _version = version;
        _status = "On";
    }

    public string Status => _status;
    public UpdateProgress? Progress => _progress;
    public bool HasKey => _secrets.Read(SecretName) is { Length: > 0 };
    public event EventHandler? Changed;

    public void Start() => _ = Task.Run(RunAsync);

    public bool HasNews => _version is not null && ReadVersion() != _version;

    public async Task<IReadOnlyList<NewsLine>> NewsAsync(CancellationToken ct = default)
    {
        if (_version is null) return [];
        return ReleaseNotes.Read(await _source.NotesAsync(_version, ct).ConfigureAwait(false));
    }

    public void NewsRead()
    {
        if (_version is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_readPath)!);
            File.WriteAllText(_readPath, _version);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Updates", "Could not remember that the notes were read", e);
        }
    }

    private string? ReadVersion()
    {
        try { return File.Exists(_readPath) ? File.ReadAllText(_readPath).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task RunAsync()
    {
        try
        {
            while (!await StepAsync(_stop.Token).ConfigureAwait(false))
            {
                await _wake.WaitAsync(CheckEvery, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* Lumen is closing. */ }
    }

    /// <summary>One look for a release, and whatever has to follow. True once Lumen is about to be swapped.</summary>
    public async Task<bool> StepAsync(CancellationToken ct = default)
    {
        NoteSwap();
        try
        {
            return await CheckAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            _progress = null;
            // Nothing here may stop Lumen.
            Log.Warning("Updates", "Could not check for updates", e);
            _checkFailed = true;
            Show("Could not check for updates");
            return false;
        }
    }

    private async Task<bool> CheckAsync(CancellationToken ct)
    {
        var latest = await _source.CheckAsync(_installed, ct).ConfigureAwait(false);
        if (_checkFailed) Log.Info("Updates", "Checking for updates works again");
        _checkFailed = false;
        if (latest is null || latest.Commit == _installed)
        {
            Interlocked.Exchange(ref _asked, 0);
            Log.Info("Updates", "Checked for updates. Up to date");
            Show($"Up to date. Checked at {Clock(_time.GetLocalNow())}");
            return false;
        }

        var state = UpdateState.Load(_statePath);
        if (state.Commit != latest.Commit)
        {
            state = new UpdateState { Commit = latest.Commit };
            state.Save(_statePath);
            Log.Info("Updates", $"New version found: {Short(latest.Commit)}{(latest.IsImmediate ? ", to install now" : ", to install tonight")}");
        }
        if (_installer.TakeSwappedBack() == latest.Commit)
        {
            Log.Error("Updates", $"Version {Short(latest.Commit)} would not open. The old version was put back");
            state.Tries = MostTries;
            state.Save(_statePath);
        }
        // Someone who taps Check now is asking for another try, whatever has happened before.
        if (Interlocked.Exchange(ref _asked, 0) == 1 && state.Tries > 0)
        {
            state.Tries = 0;
            state.Save(_statePath);
        }
        if (state.Tries >= MostTries)
        {
            Log.Warning("Updates", $"Version {Short(latest.Commit)} has not installed after {MostTries} tries. Check now tries again");
            Show("The update did not work. Check now tries again");
            return false;
        }
        if (!IsDue(latest))
        {
            Log.Info("Updates", $"Checked for updates. Version {Short(latest.Commit)} installs tonight");
            Show("Update installs tonight, between 2 and 5");
            return false;
        }

        // Counted first, so that a try that takes the whole device down still counts.
        state.Tries++;
        state.Save(_statePath);
        Log.Info("Updates", $"Installing version {Short(latest.Commit)}, try {state.Tries} of {MostTries}");
        try
        {
            if (!_installer.IsBuilt(latest.Commit))
            {
                Report("Downloading the new version", 0);
                Log.Info("Updates", $"Building version {Short(latest.Commit)}");
                var started = _time.GetTimestamp();
                await _installer.BuildAsync(latest.Commit, Report, ct).ConfigureAwait(false);
                Log.Info("Updates", $"Built in {_time.GetElapsedTime(started).TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture)} minutes");
            }
            // Building takes a while. If the night is over the finished version waits for the next one.
            if (!IsDue(latest))
            {
                state.Tries = 0;
                state.Save(_statePath);
                _progress = null;
                Log.Info("Updates", $"Version {Short(latest.Commit)} is built. The night ended, so it installs tonight");
                Show("Update installs tonight, between 2 and 5");
                return false;
            }
            await _installer.InstallAsync(latest.Commit, ct).ConfigureAwait(false);
            _progress = new UpdateProgress("Installing the new version", 100, IsClosing: true);
            Show("Installing an update");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Closing Lumen part way is not the version's fault.
            state.Tries--;
            state.Save(_statePath);
            Log.Info("Updates", "Lumen closed during an update");
            throw;
        }
        catch (Exception e)
        {
            Log.Error("Updates", $"Version {Short(latest.Commit)} could not be installed, try {state.Tries} of {MostTries}", e);
            _progress = null;
            Show("The update did not work");
            return false;
        }
        Log.Info("Updates", $"Closing to install version {Short(latest.Commit)}");
        _close();
        return true;
    }

    private bool IsDue(LatestVersion latest) =>
        latest.IsImmediate || _time.GetLocalNow().Hour is >= NightStarts and < NightEnds;

    public async Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        key = key.Trim();
        if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return "That is not a GitHub key";
        try { await _source.CheckKeyAsync(key, ct).ConfigureAwait(false); }
        catch (KeyRefusedException) { return "GitHub did not accept the key"; }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warning("Updates", "Could not try the new key", e);
            return "Could not reach GitHub. Try again";
        }
        try { _secrets.Write(SecretName, key); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Updates", "Could not save the key", e);
            return "Could not save the key";
        }
        Log.Info("Updates", "Saved the GitHub key");
        return null;
    }

    public async Task<string?> SuggestAsync(string heading, string body, CancellationToken ct = default)
    {
        // A heading is one line.
        heading = heading.ReplaceLineEndings(" ").Trim();
        body = body.ReplaceLineEndings("\n").Trim();
        if (heading.Length == 0) return "Add a heading first";
        if (_secrets.Read(SecretName) is not { Length: > 0 } key) return "Add a GitHub key in Updates first";
        var from = _version is null ? "Lumen" : "Lumen " + _version;
        var text = body.Length == 0 ? $"Suggested from {from}" : $"{body}\n\nSuggested from {from}";
        try { await _source.AddIssueAsync(heading, text, key, ct).ConfigureAwait(false); }
        catch (KeyRefusedException) { return "GitHub did not accept the key"; }
        catch (IssuesRefusedException) { return "The GitHub key needs Issues set to Read and write"; }
        catch (Exception e)
        {
            Log.Warning("Updates", "Could not send a suggestion", e);
            return "Could not reach GitHub. Try again";
        }
        Log.Info("Updates", "Sent a suggestion");
        return null;
    }

    public void CheckNow()
    {
        // A build that is running is already the newest version it knows of, and it looks again afterwards.
        if (_progress is not null)
        {
            Log.Info("Updates", "Check now tapped while an update is being built");
            return;
        }
        Log.Info("Updates", "Check now tapped");
        Interlocked.Exchange(ref _asked, 1);
        Show("Checking for updates");
        Wake();
    }

    private void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { /* It is about to look anyway. */ }
    }

    public void RemoveKey()
    {
        try { _secrets.Delete(SecretName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Updates", "Could not remove the key", e);
            return;
        }
        Log.Info("Updates", "Removed the GitHub key");
    }

    private void Report(string step, int percent)
    {
        var next = new UpdateProgress(step, percent);
        // Nothing on screen has to change until the number does.
        if (_progress == next) return;
        if (_progress?.Step != step) Log.Info("Updates", step);
        _progress = next;
        Show($"Building an update, {percent}%");
    }

    /// <summary>The swap runs while Lumen is closed, so what it did is brought into the activity log afterwards.</summary>
    private void NoteSwap()
    {
        foreach (var line in _installer.TakeSwapNotes())
        {
            if (line.Contains("Going back", StringComparison.Ordinal) || line.Contains("Could not", StringComparison.Ordinal)) Log.Error("Updates", "Swap: " + line);
            else Log.Info("Updates", "Swap: " + line);
        }
    }

    private void Show(string status)
    {
        if (_status == status) return;
        _status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Clock(DateTimeOffset time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
    private static string Short(string commit) => commit[..7];

    public void Dispose() => _stop.Cancel();
}
