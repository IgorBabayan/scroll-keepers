using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScrollKeeper.Services.Updates;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Updates;

public sealed class GitHubUpdateServiceTests : IDisposable
{
    private const string LatestPageUrl = "https://github.com/IgorBabayan/scroll-keepers/releases/latest";
    private const string LatestReleaseUrl = "https://api.github.com/repos/IgorBabayan/scroll-keepers/releases/tags/v0.2.7";
    private const string DownloadBase = "https://github.com/IgorBabayan/scroll-keepers/releases/download/v0.2.7/";

    /// <summary>Every platform's package, so the asset of whichever OS runs the tests is present.</summary>
    private static readonly string[] Packages =
    [
        "ScrollKeeper-Setup-0.2.7.exe",
        "ScrollKeeper-0.2.7-linux-x64.tar.gz",
        "ScrollKeeper-0.2.7-linux-arm64.tar.gz",
        "ScrollKeeper-0.2.7-osx-x64.zip",
        "ScrollKeeper-0.2.7-osx-arm64.zip"
    ];

    private static readonly byte[] Package = RandomNumberGenerator.GetBytes(200_000);

    private readonly TempDirectory _temp = new();
    private readonly FakeHttpHandler _http = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _key.Dispose();
        _temp.Dispose();
    }

    private GitHubUpdateService CreateService(bool signed = true) =>
        new(
            new HttpClient(_http),
            new Version(0, 2, 1),
            new FakeUpdateInstaller(),
            Path.Combine(_temp.Path, "Updates"),
            new Lazy<UpdateSignatureVerifier?>(() =>
                signed ? UpdateSignatureVerifier.FromPem(_key.ExportSubjectPublicKeyInfoPem()) : null));

    private byte[] Sign(byte[] data) =>
        _key.SignHash(SHA256.HashData(data), DSASignatureFormat.Rfc3279DerSequence);

    /// <summary>Latest release JSON; signatures are listed before the packages to catch a wrong asset match.</summary>
    private void PublishRelease(bool withSignatures)
    {
        var assets = new List<object>();
        if (withSignatures)
            assets.AddRange(Packages.Select(name => Asset(name + ".sig", 72)));
        assets.AddRange(Packages.Select(name => Asset(name, Package.Length)));

        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["tag_name"] = "v0.2.7",
            ["html_url"] = "https://github.com/IgorBabayan/scroll-keepers/releases/tag/v0.2.7",
            ["draft"] = false,
            ["prerelease"] = false,
            ["assets"] = assets
        });
        _http.Redirect(LatestPageUrl, "https://github.com/IgorBabayan/scroll-keepers/releases/tag/v0.2.7");
        _http.Add(LatestReleaseUrl, Encoding.UTF8.GetBytes(json));

        static object Asset(string name, long size) => new Dictionary<string, object>
        {
            ["name"] = name,
            ["browser_download_url"] = DownloadBase + name,
            ["size"] = size
        };
    }

    private UpdateInfo Update(byte[]? signature, string? sha256 = null)
    {
        const string name = "ScrollKeeper-Setup-0.2.7.exe";
        _http.Add(DownloadBase + name, Package);
        if (signature is not null)
            _http.Add(DownloadBase + name + ".sig", signature);

        return new UpdateInfo(
            new Version(0, 2, 7),
            name,
            new Uri(DownloadBase + name),
            Package.Length,
            sha256,
            null,
            new Uri(DownloadBase + name + ".sig"));
    }

    [Fact]
    public async Task CheckForUpdateAsync_ReturnsSignatureOfThePlatformPackage()
    {
        PublishRelease(withSignatures: true);
        using var service = CreateService();

        var update = await service.CheckForUpdateAsync();

        Assert.NotNull(update);
        Assert.Contains(update.InstallerName, Packages);
        Assert.Equal(new Uri(update.InstallerUrl.AbsoluteUri + ".sig"), update.SignatureUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_IgnoresUnsignedRelease_WhenAPublicKeyIsEmbedded()
    {
        PublishRelease(withSignatures: false);
        using var service = CreateService();

        Assert.Null(await service.CheckForUpdateAsync());
    }

    [Fact]
    public async Task CheckForUpdateAsync_OffersUnsignedRelease_WhenBuiltWithoutPublicKey()
    {
        PublishRelease(withSignatures: false);
        using var service = CreateService(signed: false);

        var update = await service.CheckForUpdateAsync();

        Assert.NotNull(update);
        Assert.Null(update.SignatureUrl);
        Assert.False(service.RequiresSignature);
    }

    [Fact]
    public async Task DownloadAsync_ReturnsFile_WhenSignatureIsValid()
    {
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Package));
        using var service = CreateService();

        var path = await service.DownloadAsync(Update(Sign(Package), sha256), progress: null);

        Assert.Equal(Package, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task DownloadAsync_FetchesSignatureBeforeThePackage()
    {
        using var service = CreateService();

        await service.DownloadAsync(Update(Sign(Package)), progress: null);

        Assert.EndsWith(".sig", _http.Requests[0].AbsoluteUri);
    }

    [Fact]
    public async Task DownloadAsync_Throws_WhenSignatureIsForged()
    {
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged = attacker.SignHash(SHA256.HashData(Package), DSASignatureFormat.Rfc3279DerSequence);
        using var service = CreateService();

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(forged), progress: null));

        Assert.Contains("signature", error.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(_temp.Path, "Updates")));
    }

    [Fact]
    public async Task DownloadAsync_Throws_WhenSignatureIsMissing()
    {
        using var service = CreateService();

        await Assert.ThrowsAsync<HttpRequestException>(() => service.DownloadAsync(Update(signature: null), progress: null));
        // The package itself is never requested.
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task DownloadAsync_Throws_WhenUpdateHasNoSignatureUrl()
    {
        using var service = CreateService();
        var update = Update(Sign(Package)) with { SignatureUrl = null };

        await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync(update, progress: null));
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task DownloadAsync_Throws_WhenSignatureIsTooLarge()
    {
        using var service = CreateService();

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(new byte[UpdateSignatureVerifier.MaxSignatureBytes + 1]), progress: null));
        Assert.Single(_http.Requests);
    }

    [Fact]
    public async Task DownloadAsync_Throws_WhenSha256DoesNotMatch()
    {
        using var service = CreateService();

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.DownloadAsync(Update(Sign(Package), sha256: new string('0', 64)), progress: null));

        Assert.Contains("SHA-256", error.Message);
    }

    [Fact]
    public async Task DownloadAsync_SkipsSignature_WhenBuiltWithoutPublicKey()
    {
        using var service = CreateService(signed: false);

        var path = await service.DownloadAsync(Update(signature: null) with { SignatureUrl = null }, progress: null);

        Assert.Equal(Package, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task DownloadAsync_ReportsProgressUpToTheFullSize()
    {
        var reports = new List<DownloadProgress>();
        using var service = CreateService();

        await service.DownloadAsync(Update(Sign(Package)), new SyncProgress(reports.Add));

        Assert.Equal(Package.Length, reports[^1].BytesReceived);
    }

    /// <summary>Unlike <see cref="Progress{T}"/>, reports synchronously so the test sees every value.</summary>
    private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }
}
