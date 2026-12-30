using System.IO.Compression;
using System.Text;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Theming;

public sealed class ThemePackageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumen-theme-package-tests", Guid.NewGuid().ToString("N"));

    public ThemePackageTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task ExtractAndValidate_RootManifestAndMacMetadata_Succeeds()
    {
        using var zip = BuildZip(
            ("theme.json", ValidManifest("root-theme")),
            ("assets/bg.png", "fake-png"),
            ("__MACOSX/._theme.json", "junk"),
            (".DS_Store", "junk"));

        var staging = Path.Combine(_folder, "root");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Theme);
        Assert.Equal("root-theme", result.Theme!.Id);
        Assert.True(File.Exists(Path.Combine(staging, "theme.json")));
        Assert.True(File.Exists(Path.Combine(staging, "assets", "bg.png")));
        Assert.False(Directory.Exists(Path.Combine(staging, "__MACOSX")));
    }

    [Fact]
    public async Task ExtractAndValidate_SingleWrapperFolder_StripsWrapper()
    {
        using var zip = BuildZip(
            ("my-pack/theme.json", ValidManifest("wrapped-theme")),
            ("my-pack/preview.png", "preview"),
            ("__MACOSX/my-pack/._preview.png", "junk"));

        var staging = Path.Combine(_folder, "wrapped");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.True(result.Succeeded);
        Assert.Equal("wrapped-theme", result.Theme?.Id);
        Assert.True(File.Exists(Path.Combine(staging, "theme.json")));
        Assert.True(File.Exists(Path.Combine(staging, "preview.png")));
        Assert.False(Directory.Exists(Path.Combine(staging, "my-pack")));
    }

    [Theory]
    [InlineData("../evil.png")]
    [InlineData("assets/../../evil.png")]
    [InlineData("/abs.png")]
    [InlineData("C:/abs.png")]
    [InlineData(@"sub\..\evil.png")]
    public async Task ExtractAndValidate_ZipSlip_Rejected(string badPath)
    {
        using var zip = BuildZip(
            ("theme.json", ValidManifest("slip-theme")),
            (badPath, "bad"));

        var staging = Path.Combine(_folder, "slip");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public async Task ExtractAndValidate_SymlinkEntry_Rejected()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "theme.json", ValidManifest("symlink-theme"));
            var link = archive.CreateEntry("assets/link.png");
            link.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
            using var s = link.Open();
            s.Write(Encoding.UTF8.GetBytes("/etc/passwd"));
        }

        zip.Position = 0;
        var staging = Path.Combine(_folder, "symlink");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public async Task ExtractAndValidate_DisallowedExtension_Rejected()
    {
        using var zip = BuildZip(
            ("theme.json", ValidManifest("exe-theme")),
            ("payload.ps1", "Write-Host hi"));

        var result = await ThemePackage.ExtractAndValidateAsync(zip, Path.Combine(_folder, "ext"));
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task ExtractAndValidate_TooManyEntries_Rejected()
    {
        var entries = new List<(string, string)> { ("theme.json", ValidManifest("many-files")) };
        for (var i = 0; i < ThemePackage.MaxEntries; i++)
            entries.Add(($"assets/f{i}.png", "x"));

        using var zip = BuildZip([.. entries]);
        var result = await ThemePackage.ExtractAndValidateAsync(zip, Path.Combine(_folder, "many"));
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task ExtractAndValidate_SingleEntryExceedsLimit_Rejected()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "theme.json", ValidManifest("big-entry"));
            var big = archive.CreateEntry("assets/big.png", CompressionLevel.SmallestSize);
            using var s = big.Open();
            var chunk = new byte[1024 * 1024];
            for (var i = 0; i < 11; i++)
                s.Write(chunk);
        }

        zip.Position = 0;
        var staging = Path.Combine(_folder, "big-entry");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public async Task ExtractAndValidate_TotalBytesExceedLimit_Rejected()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "theme.json", ValidManifest("big-total"));
            var chunk = new byte[1024 * 1024];
            for (var f = 0; f < 3; f++)
            {
                var entry = archive.CreateEntry($"assets/part{f}.png", CompressionLevel.SmallestSize);
                using var s = entry.Open();
                for (var i = 0; i < 9; i++)
                    s.Write(chunk);
            }
        }

        zip.Position = 0;
        var staging = Path.Combine(_folder, "big-total");
        var result = await ThemePackage.ExtractAndValidateAsync(zip, staging);

        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public async Task ExtractAndValidate_InvalidStructures_Rejected()
    {
        using var badZip = new MemoryStream(Encoding.UTF8.GetBytes("not a zip"));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(badZip, Path.Combine(_folder, "bad"))).Succeeded);

        using var noManifest = BuildZip(("assets/bg.png", "x"));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(noManifest, Path.Combine(_folder, "no-manifest"))).Succeeded);

        using var twoManifests = BuildZip(("theme.json", ValidManifest("one")), ("sub/theme.json", ValidManifest("two")));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(twoManifests, Path.Combine(_folder, "two"))).Succeeded);

        using var deepManifest = BuildZip(("a/b/theme.json", ValidManifest("deep")));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(deepManifest, Path.Combine(_folder, "deep"))).Succeeded);

        using var stray = BuildZip(("wrap/theme.json", ValidManifest("wrap")), ("stray.png", "x"));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(stray, Path.Combine(_folder, "stray"))).Succeeded);

        using var badJson = BuildZip(("theme.json", "{ broken"));
        Assert.False((await ThemePackage.ExtractAndValidateAsync(badJson, Path.Combine(_folder, "bad-json"))).Succeeded);

        using var invalidId = BuildZip(("theme.json", """{"id":"BAD ID"}"""));
        var invalidResult = await ThemePackage.ExtractAndValidateAsync(invalidId, Path.Combine(_folder, "bad-id"));
        Assert.False(invalidResult.Succeeded);
        Assert.False(Directory.Exists(Path.Combine(_folder, "bad-id")));
    }

    [Fact]
    public async Task PackFolderAndLoadFromPath_RoundTrip()
    {
        var sourceDir = Path.Combine(_folder, "source");
        Directory.CreateDirectory(Path.Combine(sourceDir, "assets"));
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "theme.json"), ValidManifest("packed-theme"));
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "assets", "bg.png"), "img");
        await File.WriteAllTextAsync(Path.Combine(sourceDir, "notes.txt"), "skip-me");

        var packagePath = Path.Combine(_folder, "out", "packed.lumenskin");
        await ThemePackage.PackFolderAsync(sourceDir, packagePath);

        var fromDir = await ThemePackage.LoadFromPathAsync(sourceDir);
        Assert.NotNull(fromDir);
        Assert.Equal("packed-theme", fromDir!.Theme.Id);
        Assert.NotNull(fromDir.ResolveAssetPath("assets/bg.png"));

        var fromZip = await ThemePackage.LoadFromPathAsync(packagePath);
        Assert.NotNull(fromZip);
        try
        {
            Assert.Equal("packed-theme", fromZip!.Theme.Id);
            Assert.NotNull(fromZip.ResolveAssetPath("assets/bg.png"));
            Assert.False(File.Exists(Path.Combine(fromZip.RootFolder!, "notes.txt")));
        }
        finally
        {
            if (fromZip.RootFolder is not null && Directory.Exists(fromZip.RootFolder))
                Directory.Delete(fromZip.RootFolder, recursive: true);
        }

        Assert.Null(await ThemePackage.LoadFromPathAsync(Path.Combine(_folder, "missing.lumenskin")));
    }

    private static string ValidManifest(string id) => $$"""
        {
          "schemaVersion": 1,
          "id": "{{id}}",
          "name": "Test {{id}}",
          "base": "default",
          "colours": { "accent": "#FFAA33" }
        }
        """;

    private static MemoryStream BuildZip(params (string Path, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
                WriteEntry(archive, path, content);
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var s = entry.Open();
        s.Write(Encoding.UTF8.GetBytes(content));
    }
}
