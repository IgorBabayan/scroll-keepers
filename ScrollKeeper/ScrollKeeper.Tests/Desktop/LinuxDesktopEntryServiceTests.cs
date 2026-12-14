using System.Runtime.CompilerServices;
using ScrollKeeper.Services.Desktop;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Desktop;

public sealed class LinuxDesktopEntryServiceTests : IDisposable
{
    private const string Executable = "/home/igor/.local/share/ScrollKeeper/ScrollKeeper";
    private static readonly byte[] Icon = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private LinuxDesktopEntryService CreateService(string? executable = Executable) =>
        new(_temp.Path, () => executable, () => new MemoryStream(Icon, writable: false));

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));

    private static Dictionary<string, string> ParseEntry(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains('=') && !line.StartsWith('#'))
            .Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts[1]);

    [Fact]
    public void BuildEntry_StartsTheExecutable()
    {
        var entry = LinuxDesktopEntryService.BuildEntry(Executable);

        Assert.StartsWith("[Desktop Entry]\n", entry);
        var keys = ParseEntry(entry);
        Assert.Equal("Application", keys["Type"]);
        Assert.Equal("Scroll Keeper", keys["Name"]);
        Assert.Equal($"\"{Executable}\"", keys["Exec"]);
        Assert.Equal("scrollkeeper", keys["Icon"]);
        Assert.Equal("false", keys["Terminal"]);
        Assert.Equal("ScrollKeeper", keys["StartupWMClass"]);
    }

    [Fact]
    public void BuildEntry_MatchesTheEntryInstalledByInstallSh()
    {
        // Same file name, icon and keys: creating the entry replaces the one install.sh made instead of adding another.
        var installed = ParseEntry(File.ReadAllText(Path.Combine(RepositoryRoot(), "installer", "linux", "scrollkeeper.desktop")));
        var generated = ParseEntry(LinuxDesktopEntryService.BuildEntry(Executable));

        foreach (var key in new[] { "Type", "Name", "Comment", "Icon", "Terminal", "Categories", "StartupWMClass" })
            Assert.Equal(installed[key], generated[key]);

        Assert.True(File.Exists(Path.Combine(RepositoryRoot(), "installer", "linux", LinuxDesktopEntryService.DesktopFileName)));
    }

    [Theory]
    [InlineData("/opt/ScrollKeeper/ScrollKeeper", "\"/opt/ScrollKeeper/ScrollKeeper\"")]
    [InlineData("/home/igor/My Apps/ScrollKeeper", "\"/home/igor/My Apps/ScrollKeeper\"")]
    [InlineData("/home/igor/$HOME/a\"b`c", "\"/home/igor/\\$HOME/a\\\"b\\`c\"")]
    [InlineData("/home/igor/back\\slash", "\"/home/igor/back\\\\\\\\slash\"")]
    [InlineData("/home/igor/100%/ScrollKeeper", "\"/home/igor/100%%/ScrollKeeper\"")]
    public void QuoteExecArgument_FollowsTheDesktopEntrySpecification(string path, string expected) =>
        Assert.Equal(expected, LinuxDesktopEntryService.QuoteExecArgument(path));

    [Fact]
    public async Task CreateAsync_WritesTheEntryAndTheIcon()
    {
        var service = CreateService();

        var path = await service.CreateAsync();

        Assert.Equal(Path.Combine(_temp.Path, "applications", "scrollkeeper.desktop"), path);
        Assert.Equal(LinuxDesktopEntryService.BuildEntry(Executable), await File.ReadAllTextAsync(path));
        Assert.Equal(Icon, await File.ReadAllBytesAsync(service.IconPath));
        Assert.Equal(Path.Combine(_temp.Path, "icons", "hicolor", "256x256", "apps", "scrollkeeper.png"), service.IconPath);
        Assert.False(File.Exists(path + ".tmp"));

        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task CreateAsync_ReplacesAnExistingEntry()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_temp.Path, "applications")).FullName;
        await File.WriteAllTextAsync(Path.Combine(directory, "scrollkeeper.desktop"), "[Desktop Entry]\nExec=/old/path\n");

        var path = await CreateService("/new/path/ScrollKeeper").CreateAsync();

        Assert.Contains("Exec=\"/new/path/ScrollKeeper\"", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.EnumerateFiles(directory));
    }

    [Fact]
    public async Task CreateAsync_FailsWithoutAnExecutablePath()
    {
        await Assert.ThrowsAsync<IOException>(() => CreateService(executable: null).CreateAsync());
        Assert.False(Directory.Exists(Path.Combine(_temp.Path, "applications")));
    }

    [Fact]
    public void LinuxService_IsSupported_NullServiceIsNot()
    {
        Assert.True(CreateService().IsSupported);
        Assert.False(new NullDesktopEntryService().IsSupported);
    }

    [Fact]
    public async Task NullService_Create_IsNotSupported() =>
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => new NullDesktopEntryService().CreateAsync());
}
