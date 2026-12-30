using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Lumen.Services.Updates;

namespace Lumen.Services.Tests.Updates;

public sealed class ReadyCopyTests : IDisposable
{
    private static readonly string Commit = new('b', 40);
    private const string Url = "https://github.com/PixelChew/Lumen/releases/download/v9.0.0/Lumen-9.0.0-win-x64.zip";
    private readonly string _folder = Directory.CreateTempSubdirectory("lumen-ready").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task The_ready_built_copy_is_downloaded_and_kept_ready()
    {
        var installer = await InstallerAsync(Zip(), Digest(Zip()));
        await installer.BuildAsync(Commit, (_, _) => { }, CancellationToken.None);
        Assert.True(installer.IsBuilt(Commit));
    }

    [Fact]
    public async Task A_damaged_download_is_not_installed()
    {
        var installer = await InstallerAsync(Zip(), Digest([1, 2, 3]));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.BuildAsync(Commit, (_, _) => { }, CancellationToken.None));
        Assert.False(installer.IsBuilt(Commit));
    }

    [Fact]
    public async Task A_release_without_one_is_left_to_be_built()
    {
        var source = new GitHubSource(new HttpClient(new Web(Zip(), null)));
        await source.CheckAsync(null);
        Assert.False(await source.DownloadAppAsync(Commit, Path.Combine(_folder, "code"), _ => { }));
    }

    private async Task<DeviceInstaller> InstallerAsync(byte[] zip, string digest)
    {
        var source = new GitHubSource(new HttpClient(new Web(zip, digest)));
        await source.CheckAsync(null);
        return new DeviceInstaller(source, Path.Combine(_folder, "updates"), Path.Combine(_folder, "app"), []);
    }

    private static string Digest(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static byte[] Zip()
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("Lumen/Lumen.exe");
            // A fixed time, so that two calls give the same bytes.
            entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var file = entry.Open();
            file.Write("program"u8);
        }
        return bytes.ToArray();
    }

    private sealed class Web(byte[] zip, string? digest) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            HttpContent content;
            if (url == Url) content = new ByteArrayContent(zip);
            else if (url.Contains("/commits/")) content = new StringContent($$"""{"sha":"{{Commit}}"}""", Encoding.UTF8);
            else
            {
                var assets = digest is null ? "" : $$"""{"name":"Lumen-9.0.0-win-x64.zip","browser_download_url":"{{Url}}","digest":"{{digest}}"}""";
                content = new StringContent($$"""{"tag_name":"v9.0.0","name":"9","body":"","assets":[{{assets}}]}""", Encoding.UTF8);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
