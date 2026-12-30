using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Lumen.Services.Updates;

/// <param name="IsImmediate">The release asks to be installed right away.</param>
public sealed record LatestVersion(string Commit, bool IsImmediate);

public interface IUpdateSource
{
    /// <summary>The version of the newest published release. Null when nothing has been published.</summary>
    /// <param name="installed">The commit Lumen was built from. Null when it is not known.</param>
    Task<LatestVersion?> CheckAsync(string? installed, CancellationToken ct = default);

    /// <summary>Puts the code of one commit in a new folder.</summary>
    Task DownloadAsync(string commit, string folder, CancellationToken ct = default);

    /// <summary>
    /// Puts the ready-built copy of one commit in a new folder. False when its release has none.
    /// Throws when what arrives is not what was published.
    /// </summary>
    /// <param name="progress">Told how much has arrived, from 0 to 100.</param>
    Task<bool> DownloadAppAsync(string commit, string folder, Action<int> progress, CancellationToken ct = default);

    /// <summary>The notes of the release for one version number. Empty when there is none.</summary>
    Task<string> NotesAsync(string version, CancellationToken ct = default);

    /// <summary>Throws <see cref="KeyRefusedException"/> when GitHub does not accept the key.</summary>
    Task CheckKeyAsync(string key, CancellationToken ct = default);

    /// <summary>Opens an issue in the repo.</summary>
    Task AddIssueAsync(string title, string body, string key, CancellationToken ct = default);
}

/// <summary>GitHub does not accept the key.</summary>
public sealed class KeyRefusedException() : Exception("GitHub did not accept the key");

/// <summary>The key works, but it is not allowed to add issues.</summary>
public sealed class IssuesRefusedException() : Exception("The GitHub key cannot add issues");

/// <summary>
/// Reads published releases over GitHub's web API, so the device does not need Git. The repo is public,
/// so no key is sent except to add an issue. Only people who can publish a release can change what is installed.
/// </summary>
public sealed class GitHubSource(HttpClient web) : IUpdateSource
{
    public const string ImmediateMark = "[immediate]";
    private const string Repo = "https://api.github.com/repos/PixelChew/Lumen";

    // The ready-built copy is for Windows. A Linux version would pick its own file here.
    private const string AppFileEnd = "-win-x64.zip";
    private const string AppDownloads = "https://github.com/PixelChew/Lumen/releases/download/";

    private readonly Lock _gate = new();
    private (string Commit, string Url, string Sha256)? _app;
    private (string? Installed, EntityTagHeaderValue Tag, LatestVersion Version)? _last;

    public async Task<LatestVersion?> CheckAsync(string? installed, CancellationToken ct = default)
    {
        (string? Installed, EntityTagHeaderValue Tag, LatestVersion Version)? last;
        lock (_gate) last = _last is { } l && l.Installed == installed ? _last : null;
        using var request = Request("/releases/latest");
        if (last is not null) request.Headers.IfNoneMatch.Add(last.Value.Tag);
        using var response = await web.SendAsync(request, ct).ConfigureAwait(false);
        if (last is not null && response.StatusCode == HttpStatusCode.NotModified) return last.Value.Version;
        // Nothing has been published yet.
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var release = await ReadAsync(response, ct).ConfigureAwait(false);
        var tagName = release.RootElement.GetProperty("tag_name").GetString()!;
        var commit = await CommitAsync(tagName, ct).ConfigureAwait(false);
        var isImmediate = commit != installed && (IsMarked(release.RootElement, "name") || IsMarked(release.RootElement, "body"));
        var version = new LatestVersion(commit, isImmediate);
        var app = ReadyCopy(release.RootElement, commit);
        lock (_gate)
        {
            _app = app;
            _last = response.Headers.ETag is { } tag ? (installed, tag, version) : null;
        }
        return version;
    }

    public async Task DownloadAsync(string commit, string folder, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var zip = Path.Combine(folder, "code.zip");
        using (var request = Request("/zipball/" + commit))
        using (var response = await web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            await using var file = File.Create(zip);
            await response.Content.CopyToAsync(file, ct).ConfigureAwait(false);
        }
        await ZipFile.ExtractToDirectoryAsync(zip, folder, ct).ConfigureAwait(false);
        File.Delete(zip);
    }

    public async Task<bool> DownloadAppAsync(string commit, string folder, Action<int> progress, CancellationToken ct = default)
    {
        (string Commit, string Url, string Sha256)? app;
        lock (_gate) app = _app;
        if (app is not { } ready || ready.Commit != commit) return false;

        Directory.CreateDirectory(folder);
        var zip = Path.Combine(folder, "app.zip");
        using var request = new HttpRequestMessage(HttpMethod.Get, ready.Url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Lumen", null));
        using (var response = await web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength ?? 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var from = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var file = File.Create(zip);
            var part = new byte[81920];
            long arrived = 0;
            int read;
            while ((read = await from.ReadAsync(part, ct).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(part, 0, read);
                await file.WriteAsync(part.AsMemory(0, read), ct).ConfigureAwait(false);
                arrived += read;
                if (length > 0) progress((int)Math.Min(100, arrived * 100 / length));
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(ready.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The download was damaged, so it was not installed");
            }
        }
        await ZipFile.ExtractToDirectoryAsync(zip, folder, ct).ConfigureAwait(false);
        File.Delete(zip);
        return true;
    }

    public async Task<string> NotesAsync(string version, CancellationToken ct = default)
    {
        using var request = Request("/releases/tags/v" + Uri.EscapeDataString(version));
        using var response = await web.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return "";
        response.EnsureSuccessStatusCode();
        using var release = await ReadAsync(response, ct).ConfigureAwait(false);
        return release.RootElement.GetProperty("body").GetString() ?? "";
    }

    public async Task CheckKeyAsync(string key, CancellationToken ct = default)
    {
        using var request = Request("", key);
        using var response = await web.SendAsync(request, ct).ConfigureAwait(false);
        Check(response);
    }

    public async Task AddIssueAsync(string title, string body, string key, CancellationToken ct = default)
    {
        using var request = Request("/issues", key, HttpMethod.Post);
        using var json = new MemoryStream();
        // Written by hand, because Native AOT allows no reflection based JSON.
        using (var writer = new Utf8JsonWriter(json))
        {
            writer.WriteStartObject();
            writer.WriteString("title", title);
            writer.WriteString("body", body);
            writer.WriteEndObject();
        }
        request.Content = new ByteArrayContent(json.ToArray());
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await web.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden) throw new IssuesRefusedException();
        Check(response);
    }

    private async Task<string> CommitAsync(string tagName, CancellationToken ct)
    {
        using var request = Request("/commits/" + Uri.EscapeDataString(tagName));
        using var response = await web.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var head = await ReadAsync(response, ct).ConfigureAwait(false);
        var commit = head.RootElement.GetProperty("sha").GetString()!;
        if (commit.Length != 40 || !commit.All(char.IsAsciiHexDigit)) throw new InvalidDataException("GitHub sent an unknown kind of commit");
        return commit;
    }

    /// <summary>The release's ready-built file, when it has one that GitHub gives a checksum for.</summary>
    private static (string Commit, string Url, string Sha256)? ReadyCopy(JsonElement release, string commit)
    {
        if (!release.TryGetProperty("assets", out var assets)) return null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
            if (name.StartsWith("Lumen", StringComparison.Ordinal) && name.EndsWith(AppFileEnd, StringComparison.Ordinal)
                && url.StartsWith(AppDownloads, StringComparison.Ordinal) && digest.StartsWith("sha256:", StringComparison.Ordinal))
            {
                return (commit, url, digest["sha256:".Length..]);
            }
        }
        return null;
    }

    private static bool IsMarked(JsonElement release, string field) =>
        release.TryGetProperty(field, out var text) && text.GetString()?.Contains(ImmediateMark, StringComparison.OrdinalIgnoreCase) == true;

    private static HttpRequestMessage Request(string path, string? key = null, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Get, Repo + path);
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Lumen", null));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return request;
    }

    private static void Check(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound) throw new KeyRefusedException();
        response.EnsureSuccessStatusCode();
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
    }
}
