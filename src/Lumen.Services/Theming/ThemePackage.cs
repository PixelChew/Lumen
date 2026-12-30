using System.IO.Compression;
using System.Text.Json;
using Lumen.Core;
using Lumen.Core.Theming;

namespace Lumen.Services.Theming;

/// <summary>Result of extracting and validating a <c>.lumenskin</c> archive into a staging folder.</summary>
public sealed record ThemePackageExtraction(
    bool Succeeded,
    string? ThemeId,
    ResolvedTheme? Theme,
    string? RootFolder,
    IReadOnlyList<ThemeValidationIssue> Issues,
    string Message);

/// <summary>Safely packs, unpacks and validates <c>.lumenskin</c> zip archives.</summary>
public static class ThemePackage
{
    public const string FileExtension = ".lumenskin";
    public const string ManifestFileName = "theme.json";
    public const int MaxEntries = 64;
    public const long MaxEntryBytes = 10L * 1024 * 1024;
    public const long MaxTotalBytes = 25L * 1024 * 1024;

    private const int UnixFileTypeMask = 0xF000;
    private const int UnixSymlinkType = 0xA000;
    private static readonly char[] InvalidSegmentChars = ['<', '>', ':', '"', '|', '?', '*'];

    public static async Task<ThemeImportResult> ExtractAndValidateAsync(
        Stream zipStream,
        string stagingDirectory,
        CancellationToken ct = default)
    {
        var extraction = await ExtractToStagingAsync(zipStream, stagingDirectory, ct).ConfigureAwait(false);
        if (!extraction.Succeeded || extraction.Theme is null)
        {
            CleanupDirectory(stagingDirectory);
            return new ThemeImportResult(false, null, extraction.Message, extraction.Issues);
        }

        var summary = BuiltInThemes.Summarize(extraction.Theme, extraction.RootFolder);
        return new ThemeImportResult(true, summary, extraction.Message, extraction.Issues);
    }

    public static async Task<ThemePackageExtraction> ExtractToStagingAsync(
        Stream zipStream,
        string stagingDirectory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);

        ct.ThrowIfCancellationRequested();
        var fullStaging = Path.GetFullPath(stagingDirectory);
        var stagingPrefix = EnsureTrailingSeparator(fullStaging);

        ResetDirectory(fullStaging);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            return Fail("This file is not a valid theme package", "package");
        }

        using (archive)
        {
            const int MaxRawEntries = 256;
            var rawCount = 0;
            var candidates = new List<(ZipArchiveEntry Entry, string[] Segments)>();
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                rawCount++;
                if (rawCount > MaxRawEntries)
                {
                    return Fail($"Theme packages can contain at most {MaxRawEntries} archive entries", "package");
                }

                if (IsSymlink(entry))
                {
                    return Fail("Theme packages cannot contain shortcuts or links", "package");
                }

                if (!TryParseArchiveSegments(entry.FullName, out var isDirectory, out var segments))
                {
                    return Fail("Theme package contained an unsafe file path", "package");
                }

                if (segments.Length == 0 || IsIgnoredMetadata(segments))
                    continue;

                if (isDirectory)
                    continue;

                candidates.Add((entry, segments));
                if (candidates.Count > MaxEntries)
                {
                    return Fail($"Theme packages can contain at most {MaxEntries} files", "package");
                }
            }

            if (candidates.Count == 0)
            {
                return Fail("This theme package is empty", "package");
            }

            // Locate theme.json at the root or inside one shared wrapper folder.
            var manifestHits = candidates
                .Where(c => string.Equals(c.Segments[^1], ManifestFileName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (manifestHits.Count == 0)
            {
                return Fail("Could not find theme.json inside this theme package", ManifestFileName);
            }

            if (manifestHits.Count > 1)
            {
                return Fail("Theme package contained more than one theme.json file", ManifestFileName);
            }

            var manifestSegments = manifestHits[0].Segments;
            string? wrapperFolder = null;
            if (manifestSegments.Length == 2)
            {
                wrapperFolder = manifestSegments[0];
            }
            else if (manifestSegments.Length > 2)
            {
                return Fail("theme.json must be at the top level or inside one folder", ManifestFileName);
            }

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var planned = new List<(ZipArchiveEntry Entry, string RelativePath)>(candidates.Count);

            foreach (var (entry, segments) in candidates)
            {
                string[] relativeSegments;
                if (wrapperFolder is not null)
                {
                    if (segments.Length < 2 || !string.Equals(segments[0], wrapperFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        return Fail("All files in this theme package must sit inside the same folder as theme.json", "package");
                    }

                    relativeSegments = segments[1..];
                }
                else
                {
                    relativeSegments = segments;
                }

                var rawRelative = string.Join('/', relativeSegments);
                if (!LoadedTheme.IsSafeRelativeAssetPath(rawRelative, ThemeResolver.AllowedAssetExtensions, out var normalized))
                {
                    return Fail($"File '{rawRelative}' is not allowed in a theme package", rawRelative);
                }

                if (!seenPaths.Add(normalized))
                {
                    return Fail($"Theme package contained duplicate file '{normalized}'", normalized);
                }

                planned.Add((entry, normalized));
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            long totalBytes = 0;
            var buffer = new byte[81920];
            ThemePackageExtraction? failure = null;

            try
            {
                foreach (var (entry, relativePath) in planned)
                {
                    ct.ThrowIfCancellationRequested();

                    var destination = Path.GetFullPath(Path.Combine(fullStaging, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destination.StartsWith(stagingPrefix, comparison))
                    {
                        failure = Fail("Theme package contained a path outside the theme folder", relativePath);
                        break;
                    }

                    var parent = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    long entryBytes = 0;
                    await using (var source = entry.Open())
                    await using (var target = new FileStream(
                        destination,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        bufferSize: 81920,
                        FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        int read;
                        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            entryBytes += read;
                            totalBytes += read;
                            if (entryBytes > MaxEntryBytes)
                            {
                                failure = Fail($"File '{relativePath}' is larger than the 10 MB limit", relativePath);
                                break;
                            }

                            if (totalBytes > MaxTotalBytes)
                            {
                                failure = Fail("This theme package is larger than the 25 MB limit when unpacked", "package");
                                break;
                            }

                            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        }
                    }

                    if (failure is not null)
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                CleanupDirectory(fullStaging);
                throw;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                CleanupDirectory(fullStaging);
                return Fail("Could not unpack this theme package", "package");
            }

            if (failure is not null)
            {
                CleanupDirectory(fullStaging);
                return failure;
            }
        }

        return await ValidateFolderAsync(fullStaging, ct).ConfigureAwait(false);
    }

    public static async Task<LoadedTheme?> LoadFromPathAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        ct.ThrowIfCancellationRequested();

        if (Directory.Exists(path))
        {
            var fullDir = Path.GetFullPath(path);
            var check = await ValidateFolderAsync(fullDir, ct).ConfigureAwait(false);
            if (!check.Succeeded || check.Theme is null)
            {
                Log.Warning("Theming", $"Could not load theme folder: {check.Message}");
                return null;
            }

            return new LoadedTheme(check.Theme, fullDir, check.Issues);
        }

        if (!File.Exists(path))
            return null;

        var tempDir = Path.Combine(Path.GetTempPath(), $"lumen-theme-preview-{Guid.NewGuid():N}");
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var extraction = await ExtractToStagingAsync(stream, tempDir, ct).ConfigureAwait(false);
            if (!extraction.Succeeded || extraction.Theme is null)
            {
                CleanupDirectory(tempDir);
                Log.Warning("Theming", $"Could not load theme package: {extraction.Message}");
                return null;
            }

            return new LoadedTheme(extraction.Theme, tempDir, extraction.Issues);
        }
        catch (OperationCanceledException)
        {
            CleanupDirectory(tempDir);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CleanupDirectory(tempDir);
            Log.Warning("Theming", "Could not read theme package", ex);
            return null;
        }
    }

    public static async Task PackFolderAsync(string sourceFolder, string destinationPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullSource = Path.GetFullPath(sourceFolder);
        if (!Directory.Exists(fullSource))
            throw new DirectoryNotFoundException($"Theme folder '{fullSource}' was not found.");

        var manifestPath = Path.Combine(fullSource, ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"Theme manifest '{ManifestFileName}' was not found in '{fullSource}'.", manifestPath);

        var fullDest = Path.GetFullPath(destinationPath);
        var destDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);

        var tempZip = Path.Combine(destDir ?? Path.GetTempPath(), $".{Path.GetFileName(fullDest)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var entryCount = 0;
            long totalBytes = 0;

            await using (var outStream = new FileStream(
                tempZip,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                FileOptions.Asynchronous))
            using (var archive = new ZipArchive(outStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var files = Directory.EnumerateFiles(fullSource, "*", SearchOption.AllDirectories)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();

                    var info = new FileInfo(file);
                    if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        continue;

                    var relative = Path.GetRelativePath(fullSource, file).Replace('\\', '/');
                    var segments = relative.Split('/');
                    if (IsIgnoredMetadata(segments))
                        continue;

                    if (!LoadedTheme.IsSafeRelativeAssetPath(relative, ThemeResolver.AllowedAssetExtensions, out var normalized))
                        continue;

                    entryCount++;
                    if (entryCount > MaxEntries)
                        throw new InvalidOperationException($"Theme packages can contain at most {MaxEntries} files.");

                    var entry = archive.CreateEntry(normalized, CompressionLevel.Optimal);
                    await using var source = new FileStream(
                        file,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 81920,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await using var target = entry.Open();

                    var buffer = new byte[81920];
                    long entryBytes = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        entryBytes += read;
                        totalBytes += read;
                        if (entryBytes > MaxEntryBytes)
                            throw new InvalidOperationException($"File '{normalized}' exceeds the 10 MB limit.");
                        if (totalBytes > MaxTotalBytes)
                            throw new InvalidOperationException("Theme package exceeds the 25 MB limit.");

                        await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    }
                }
            }

            File.Move(tempZip, fullDest, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempZip);
            throw;
        }
    }

    public static async Task PackManifestAsync(ThemeFileDto dto, string destinationPath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullDest = Path.GetFullPath(destinationPath);
        var destDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);

        var tempZip = Path.Combine(destDir ?? Path.GetTempPath(), $".{Path.GetFileName(fullDest)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var bytes = ThemeFileDto.SerializeUtf8(dto);
            await using (var outStream = new FileStream(
                tempZip,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous))
            using (var archive = new ZipArchive(outStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var entry = archive.CreateEntry(ManifestFileName, CompressionLevel.Optimal);
                await using var entryStream = entry.Open();
                await entryStream.WriteAsync(bytes, ct).ConfigureAwait(false);
            }

            File.Move(tempZip, fullDest, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempZip);
            throw;
        }
    }

    internal static async Task<ThemePackageExtraction> ValidateFolderAsync(string folder, CancellationToken ct)
    {
        var manifestPath = Path.Combine(folder, ManifestFileName);
        if (!File.Exists(manifestPath))
            return Fail("Could not find theme.json in this theme folder", ManifestFileName);

        var info = new FileInfo(manifestPath);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            return Fail("theme.json cannot be a shortcut or link", ManifestFileName);
        if (info.Length > MaxEntryBytes)
            return Fail("theme.json is too large to load", ManifestFileName);

        ThemeFileDto? dto;
        try
        {
            await using var stream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            dto = await ThemeFileDto.DeserializeAsync(stream, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return Fail("Could not read theme.json. Check that the JSON is valid", ManifestFileName);
        }

        if (dto is null)
            return Fail("theme.json was empty", ManifestFileName);

        var validation = ThemeResolver.Resolve(dto.ToManifest());
        if (validation.HasErrors)
        {
            var firstError = validation.Issues.First(i => i.Severity == ThemeIssueSeverity.Error);
            return new ThemePackageExtraction(
                false,
                null,
                null,
                null,
                validation.Issues,
                firstError.Message);
        }

        return new ThemePackageExtraction(
            true,
            validation.Theme.Id,
            validation.Theme,
            folder,
            validation.Issues,
            $"Ready to import {validation.Theme.Name}");
    }

    private static bool TryParseArchiveSegments(string fullName, out bool isDirectory, out string[] segments)
    {
        isDirectory = false;
        segments = [];

        if (string.IsNullOrEmpty(fullName))
            return false;

        if (fullName.IndexOf('\0') >= 0)
            return false;

        foreach (var ch in fullName)
        {
            if (char.IsControl(ch))
                return false;
        }

        var unified = fullName.Replace('\\', '/');
        if (unified.StartsWith('/') || unified.StartsWith('~') || unified.Contains(':'))
            return false;

        isDirectory = unified.EndsWith('/');
        var trimmed = isDirectory ? unified.TrimEnd('/') : unified;
        if (trimmed.Length == 0)
            return isDirectory;

        var parts = trimmed.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            var seg = parts[i];
            if (seg.Length == 0 || seg is "." or "..")
                return false;
            if (seg.EndsWith(' ') || seg.EndsWith('.'))
                return false;
            if (seg.IndexOfAny(InvalidSegmentChars) >= 0)
                return false;
        }

        segments = parts;
        return true;
    }

    private static bool IsSymlink(ZipArchiveEntry entry) =>
        ((entry.ExternalAttributes >> 16) & UnixFileTypeMask) == UnixSymlinkType;

    private static bool IsIgnoredMetadata(string[] segments)
    {
        if (segments.Length == 0)
            return true;

        if (string.Equals(segments[0], "__MACOSX", StringComparison.OrdinalIgnoreCase))
            return true;

        return string.Equals(segments[^1], ".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    private static ThemePackageExtraction Fail(string message, string path) =>
        new(false, null, null, null, [new ThemeValidationIssue(ThemeIssueSeverity.Error, path, message)], message);

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static void ResetDirectory(string path)
    {
        CleanupDirectory(path);
        Directory.CreateDirectory(path);
    }

    internal static void CleanupDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
