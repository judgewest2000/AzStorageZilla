using System.Security.Cryptography;
using System.Text.Json;

namespace AzStorageZilla.Core;

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required Uri DownloadUri { get; init; }
    public required string Sha256 { get; init; }
}

public sealed class UpdateService
{
    public const string Repo = "judgewest2000/AzStorageZilla";
    private readonly HttpClient _http;

    public UpdateService(HttpClient http) => _http = http;

    public async Task<UpdateInfo?> CheckAsync(Version current, string architecture, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        request.Headers.UserAgent.ParseAdd("AzStorageZilla-updater");
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        try { return ReadRelease(document.RootElement, current, architecture); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The latest release has invalid metadata.", ex);
        }
    }

    private static UpdateInfo? ReadRelease(JsonElement root, Version current, string architecture)
    {
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version))
            throw new InvalidDataException("The latest release has an invalid version.");
        version = Normalize(version);
        if (version <= Normalize(current)) return null;

        var expectedName = $"AzStorageZilla-Setup-{architecture}.exe";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != expectedName) continue;
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (digest is null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                digest.Length != 71 || !digest[7..].All(Uri.IsHexDigit))
                throw new InvalidDataException("The update has no valid SHA-256 digest.");
            var url = asset.GetProperty("browser_download_url").GetString();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                !uri.AbsolutePath.StartsWith($"/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update has an unexpected download URL.");
            return new UpdateInfo { Version = version, DownloadUri = uri, Sha256 = digest[7..] };
        }
        throw new InvalidDataException($"Release {version} has no installer for {architecture}.");
    }

    public async Task<string> DownloadAsync(UpdateInfo update, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"AzStorageZilla-Setup-{Guid.NewGuid():N}.exe");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, update.DownloadUri);
            request.Headers.UserAgent.ParseAdd("AzStorageZilla-updater");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(target, cancellationToken);
            await using var file = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
            if (!actual.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded update failed its SHA-256 check.");
            return path;
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            throw;
        }
    }

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
