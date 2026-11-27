using System.Net;
using System.Security.Cryptography;
using System.Text;
using AzStorageZilla.Core;

namespace AzStorageZilla.Tests;

public sealed class UpdateServiceTests
{
    private const string Url = "https://github.com/judgewest2000/AzStorageZilla/releases/download/v1.1.0/AzStorageZilla-Setup-x64.exe";
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("1.0.0", "1.0", false)]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("0.9.9", "1.0.0", false)]
    public async Task ChecksReleaseVersion(string release, string current, bool expected)
    {
        var service = Service(Release(release, "sha256:" + Hash, Url));
        var update = await service.CheckAsync(Version.Parse(current), "x64", CancellationToken.None);
        Assert.Equal(expected, update is not null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sha256:1234")]
    [InlineData("sha256:zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public async Task RejectsInvalidDigest(string digest)
    {
        var service = Service(Release("1.1.0", digest, Url));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CheckAsync(new Version(1, 0), "x64", CancellationToken.None));
    }

    [Theory]
    [InlineData("http://github.com/judgewest2000/AzStorageZilla/releases/download/v1.1.0/file.exe")]
    [InlineData("https://evil.example/judgewest2000/AzStorageZilla/releases/download/v1.1.0/file.exe")]
    [InlineData("https://github.com/other/AzStorageZilla/releases/download/v1.1.0/file.exe")]
    [InlineData("https://github.com:444/judgewest2000/AzStorageZilla/releases/download/v1.1.0/file.exe")]
    public async Task RejectsUntrustedUrls(string url)
    {
        var service = Service(Release("1.1.0", "sha256:" + Hash, url));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CheckAsync(new Version(1, 0), "x64", CancellationToken.None));
    }

    [Fact]
    public async Task RejectsMissingArchitectureAndMalformedMetadata()
    {
        var service = Service(Release("1.1.0", "sha256:" + Hash, Url));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CheckAsync(new Version(1, 0), "arm64", CancellationToken.None));
        service = Service("{\"tag_name\":\"v1.1.0\"}");
        await Assert.ThrowsAsync<InvalidDataException>(() => service.CheckAsync(new Version(1, 0), "x64", CancellationToken.None));
    }

    [Fact]
    public async Task VerifiesDownloadedInstallerAndCleansUpMismatch()
    {
        var content = "installer data";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        var service = Service(content);
        var update = new UpdateInfo { Version = new Version(1, 1, 0), DownloadUri = new Uri(Url), Sha256 = hash };
        var path = await service.DownloadAsync(update, CancellationToken.None);
        try { Assert.Equal(content, await File.ReadAllTextAsync(path)); }
        finally { File.Delete(path); }

        var before = Directory.GetFiles(Path.GetTempPath(), "AzStorageZilla-Setup-*.exe").ToHashSet(StringComparer.OrdinalIgnoreCase);
        update = new UpdateInfo { Version = update.Version, DownloadUri = update.DownloadUri, Sha256 = Hash };
        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(update, CancellationToken.None));
        var after = Directory.GetFiles(Path.GetTempPath(), "AzStorageZilla-Setup-*.exe").ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(before.SetEquals(after), "A failed download left a temporary installer behind.");
    }

    private static string Release(string version, string digest, string url) =>
        $$"""{"tag_name":"v{{version}}","assets":[{"name":"AzStorageZilla-Setup-x64.exe","digest":"{{digest}}","browser_download_url":"{{url}}"}]}""";

    private static UpdateService Service(string content) => new(new HttpClient(new StubHandler(content)));

    private sealed class StubHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) });
    }
}
