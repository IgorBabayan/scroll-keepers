using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScrollKeeper.Services.Updates;

/// <summary>
/// Uses the latest published GitHub Release of <c>IgorBabayan/scroll-keepers</c>
/// (created by <c>.github/workflows/release-installer.yml</c>) as the update source.
/// The release carries the Windows installer and the Linux packages; each platform picks its own asset.
/// The platform's <see cref="IUpdateInstaller"/> installs the downloaded file in place: the Windows installer runs
/// silently, the Linux folder is swapped after the app exits; either way the app restarts.
/// Every release file has a detached signature (<c>&lt;file&gt;.sig</c>, made with <c>UPDATE_SIGNING_KEY</c>).
/// When the app was published with <c>UPDATE_PUBLIC_KEY</c>, unsigned releases are ignored and a download is
/// accepted only if its signature verifies; builds without a key (local development) skip the check.
/// </summary>
public sealed class GitHubUpdateService : IUpdateService, IDisposable
{
    private const string Owner = "IgorBabayan";
    private const string Repository = "scroll-keepers";
    private const string InstallerPrefix = "ScrollKeeper-Setup";
    private const string SignatureExtension = ".sig";
    private const int BufferSize = 81920;

    public const string RateLimitedMessage = "GitHub's request limit was reached, please try again later.";

    private const string ReleaseTagPathMarker = "/releases/tag/";

    /// <summary>Redirects to <c>.../releases/tag/&lt;tag&gt;</c>; not counted against the GitHub API rate limit.</summary>
    internal static readonly Uri LatestReleasePageUri =
        new($"https://github.com/{Owner}/{Repository}/releases/latest");

    private readonly HttpClient _http;
    private readonly string _downloadFolder;
    private readonly IUpdateInstaller _installer;

    /// <summary>The embedded <c>UPDATE_PUBLIC_KEY</c>; read on first use so it costs nothing at startup.</summary>
    private readonly Lazy<UpdateSignatureVerifier?> _verifier;

    public GitHubUpdateService()
        : this(
            // Timeouts are controlled per call with cancellation tokens (downloads may take a while).
            new HttpClient { Timeout = Timeout.InfiniteTimeSpan },
            Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0),
            UpdateInstallers.ForCurrentPlatform(),
            Path.Combine(Path.GetTempPath(), "ScrollKeeper", "Updates"),
            new Lazy<UpdateSignatureVerifier?>(UpdateSignatureVerifier.TryLoadEmbedded))
    {
    }

    /// <summary>For tests: a custom HTTP client, version, installer, download folder and (optional) public key.</summary>
    internal GitHubUpdateService(
        HttpClient http,
        Version currentVersion,
        IUpdateInstaller installer,
        string downloadFolder,
        Lazy<UpdateSignatureVerifier?> verifier)
    {
        CurrentVersion = Normalize(currentVersion);
        _installer = installer;
        _downloadFolder = downloadFolder;
        _verifier = verifier;
        _http = http;

        // GitHub rejects API requests without a User-Agent.
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ScrollKeeper", CurrentVersion.ToString()));
    }

    /// <summary>True when the app was published with <c>UPDATE_PUBLIC_KEY</c> and therefore requires signed updates.</summary>
    public bool RequiresSignature => _verifier.Value is not null;

    public Version CurrentVersion { get; }

    public bool IsInstalled => _installer.CanInstall;

    public async Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        // github.com/<repo>/releases/latest redirects to .../releases/tag/<tag>. Unlike api.github.com it has no
        // 60 requests/hour limit, so the usual "nothing new" answer costs one HEAD request and no API quota.
        var tag = await FindLatestTagAsync(cancellationToken).ConfigureAwait(false);
        if (tag is null || !TryParseVersion(tag, out var tagVersion) || tagVersion <= CurrentVersion)
            return null;

        // Only a real update needs the asset list (names, sizes, digests, download URLs) from the API.
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseApiUri(tag));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);

        // Deleted between the two requests.
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        ThrowIfRateLimited(response);
        response.EnsureSuccessStatusCode();

        await using var json = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var release = await JsonSerializer.DeserializeAsync(json, GitHubJsonContext.Default.ReleaseDto, cancellationToken)
            .ConfigureAwait(false);

        if (release is null || release.Draft || release.Prerelease || !TryParseVersion(release.TagName, out var latest))
            return null;

        if (latest <= CurrentVersion)
            return null;

        var asset = SelectAsset(release.Assets);
        if (asset is null || !Uri.TryCreate(asset.BrowserDownloadUrl, UriKind.Absolute, out var downloadUrl))
            return null;

        var signatureUrl = FindSignatureUrl(release.Assets!, asset);

        // A signed app never offers an unsigned (possibly forged) release.
        if (signatureUrl is null && RequiresSignature)
            return null;

        Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var pageUrl);

        return new UpdateInfo(
            latest,
            Path.GetFileName(asset.Name!),
            downloadUrl,
            asset.Size,
            ParseSha256(asset.Digest),
            pageUrl,
            signatureUrl);
    }

    internal static Uri ReleaseApiUri(string tag) =>
        new($"https://api.github.com/repos/{Owner}/{Repository}/releases/tags/{Uri.EscapeDataString(tag)}");

    /// <summary>The tag <c>/releases/latest</c> redirects to, or <c>null</c> when nothing is published.</summary>
    private async Task<string?> FindLatestTagAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, LatestReleasePageUri);
        // For JSON github.com answers this URL itself instead of redirecting.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        ThrowIfRateLimited(response);

        if ((int)response.StatusCode is >= 300 and < 400)
            return ParseReleaseTag(response.Headers.Location);

        response.EnsureSuccessStatusCode();

        // HttpClient follows the redirect: the final URL is the tag page (or /releases when nothing is published).
        return ParseReleaseTag(response.RequestMessage?.RequestUri);
    }

    /// <summary><c>https://github.com/o/r/releases/tag/v1.2.3</c> → <c>v1.2.3</c>; anything else → <c>null</c>.</summary>
    internal static string? ParseReleaseTag(Uri? location)
    {
        if (location is null)
            return null;

        var path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        var index = path.LastIndexOf(ReleaseTagPathMarker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;

        var tag = Uri.UnescapeDataString(path[(index + ReleaseTagPathMarker.Length)..].TrimEnd('/'));
        return tag.Length == 0 || tag.Contains('/') ? null : tag;
    }

    /// <summary>GitHub's anonymous limit is 60 API requests an hour: say so instead of "403 (rate limit exceeded)".</summary>
    private static void ThrowIfRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new HttpRequestException(RateLimitedMessage, null, response.StatusCode);
    }

    public async Task<string> DownloadAsync(
        UpdateInfo update,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        var verifier = _verifier.Value;
        byte[]? signature = null;
        if (verifier is not null)
        {
            if (update.SignatureUrl is null)
                throw new InvalidDataException("The update is not signed.");

            // Tiny and fetched first: a missing or oversized signature fails before the large download starts.
            signature = await DownloadSignatureAsync(update.SignatureUrl, cancellationToken).ConfigureAwait(false);
        }

        Directory.CreateDirectory(_downloadFolder);
        var targetPath = Path.Combine(_downloadFolder, update.InstallerName);
        var partialPath = targetPath + ".part";

        try
        {
            // The digest is computed while the file downloads, so it is never read back from disk.
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;

            using (var response = await _http
                       .GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? update.InstallerSize;
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(
                    partialPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);

                var buffer = new byte[BufferSize];
                int read;
                progress?.Report(new DownloadProgress(0, total));

                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    sha256.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    received += read;
                    progress?.Report(new DownloadProgress(received, total));
                }
            }

            Verify(update, received, sha256.GetHashAndReset(), verifier, signature);

            File.Move(partialPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
    }

    public void LaunchInstaller(string installerPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installerPath);
        if (!IsInstalled)
            throw new InvalidOperationException("This copy of Scroll Keeper cannot be updated in place.");

        _installer.Launch(installerPath);
    }

    public void CleanupDownloads()
    {
        try
        {
            if (Directory.Exists(_downloadFolder))
                Directory.Delete(_downloadFolder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file may still be locked by a finishing installer; it will be removed next time.
            Debug.WriteLine($"Update cleanup failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        if (_verifier.IsValueCreated)
            _verifier.Value?.Dispose();
    }

    /// <summary>Size, then the SHA-256 published by GitHub, then the release signature.</summary>
    private static void Verify(
        UpdateInfo update,
        long length,
        byte[] sha256,
        UpdateSignatureVerifier? verifier,
        byte[]? signature)
    {
        if (update.InstallerSize > 0 && length != update.InstallerSize)
            throw new InvalidDataException(
                $"Downloaded installer has {length} bytes, expected {update.InstallerSize}.");

        if (update.InstallerSha256 is not null
            && !string.Equals(Convert.ToHexStringLower(sha256), update.InstallerSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Downloaded installer failed the SHA-256 check.");

        if (verifier is not null && !verifier.VerifySha256(sha256, signature))
            throw new InvalidDataException("Downloaded installer failed the signature check.");
    }

    /// <summary>Reads the <c>.sig</c> asset, refusing anything larger than a signature can be.</summary>
    private async Task<byte[]> DownloadSignatureAsync(Uri url, CancellationToken cancellationToken)
    {
        using var response = await _http
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength > UpdateSignatureVerifier.MaxSignatureBytes)
            throw new InvalidDataException("The update signature is too large.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        // One byte more than allowed tells an oversized body apart without reading it all.
        var buffer = new byte[UpdateSignatureVerifier.MaxSignatureBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length
               && (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
            total += read;

        if (total > UpdateSignatureVerifier.MaxSignatureBytes)
            throw new InvalidDataException("The update signature is too large.");
        if (total == 0)
            throw new InvalidDataException("The update signature is empty.");

        return buffer[..total];
    }

    /// <summary>The <c>&lt;asset&gt;.sig</c> published next to <paramref name="asset"/>, if any.</summary>
    private static Uri? FindSignatureUrl(IReadOnlyList<AssetDto> assets, AssetDto asset)
    {
        var name = asset.Name + SignatureExtension;
        foreach (var candidate in assets)
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(candidate.BrowserDownloadUrl, UriKind.Absolute, out var url))
                return url;
        }

        return null;
    }

    private static bool IsSignature(AssetDto asset) =>
        asset.Name?.EndsWith(SignatureExtension, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The asset for this platform: the Windows installer, or the Linux package of this CPU.</summary>
    private static AssetDto? SelectAsset(IReadOnlyList<AssetDto>? assets)
    {
        if (assets is null)
            return null;

        if (OperatingSystem.IsWindows())
        {
            var installers = assets
                .Where(a => a.Name?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            return installers.FirstOrDefault(a => a.Name!.StartsWith(InstallerPrefix, StringComparison.OrdinalIgnoreCase))
                   ?? (installers.Count == 1 ? installers[0] : null);
        }

        // ScrollKeeper-<version>-linux-x64.tar.gz or ScrollKeeper-<version>-linux-arm64.tar.gz
        var architecture = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var suffix = $"-linux-{architecture}.";

        // "...-linux-x64.tar.gz.sig" also contains the suffix: signatures are never the package.
        return assets.FirstOrDefault(a =>
            !IsSignature(a)
            && a.Name?.StartsWith("ScrollKeeper", StringComparison.OrdinalIgnoreCase) == true
            && a.Name.Contains(suffix, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag))
            return false;

        var text = tag.Trim().TrimStart('v', 'V');
        // Ignore any suffix such as "-beta" or "+build".
        var end = text.IndexOfAny(['-', '+', ' ']);
        if (end >= 0)
            text = text[..end];

        if (!Version.TryParse(text, out var parsed))
            return false;

        version = Normalize(parsed);
        return true;
    }

    /// <summary>Compares only Major.Minor.Build so 0.1.12 and 0.1.12.0 are equal.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>GitHub publishes asset digests as <c>sha256:&lt;hex&gt;</c>.</summary>
    private static string? ParseSha256(string? digest)
    {
        const string prefix = "sha256:";
        return digest is not null && digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? digest[prefix.Length..]
            : null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Could not delete {path}: {ex.Message}");
        }
    }

    // ===== GitHub API payload (only the fields we use; internal for GitHubJsonContext) =====

    internal sealed record ReleaseDto(
        string? TagName,
        string? HtmlUrl,
        bool Draft,
        bool Prerelease,
        IReadOnlyList<AssetDto>? Assets);

    internal sealed record AssetDto(
        string? Name,
        string? BrowserDownloadUrl,
        long Size,
        string? Digest);
}

/// <summary>Source-generated JSON metadata of the GitHub payload (snake_case names): no reflection, as Native AOT requires.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(GitHubUpdateService.ReleaseDto))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;
