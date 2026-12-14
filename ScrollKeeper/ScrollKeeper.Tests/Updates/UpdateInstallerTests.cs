using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using ScrollKeeper.Services.Updates;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Updates;

/// <summary>
/// Download and install on every platform: which copies can update themselves, how the installers are started,
/// and (on Linux) the folder swap end to end.
/// </summary>
public sealed class UpdateInstallerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));

    private GitHubUpdateService CreateService(IUpdateInstaller installer) =>
        new(new HttpClient(new FakeHttpHandler()), new Version(0, 1, 0), installer,
            Path.Combine(_temp.Path, "Updates"), new Lazy<UpdateSignatureVerifier?>(() => null));

    // ===== GitHubUpdateService delegates to the platform installer =====

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsInstalled_FollowsThePlatformInstaller(bool canInstall)
    {
        using var service = CreateService(new FakeUpdateInstaller(canInstall));

        Assert.Equal(canInstall, service.IsInstalled);
    }

    [Fact]
    public void LaunchInstaller_HandsTheDownloadToThePlatformInstaller()
    {
        var installer = new FakeUpdateInstaller();
        using var service = CreateService(installer);

        service.LaunchInstaller("/tmp/ScrollKeeper-0.2.0-linux-x64.tar.gz");

        Assert.Equal(["/tmp/ScrollKeeper-0.2.0-linux-x64.tar.gz"], installer.Launched);
    }

    [Fact]
    public void LaunchInstaller_RefusesACopyThatCannotUpdateItself()
    {
        var installer = new FakeUpdateInstaller(canInstall: false);
        using var service = CreateService(installer);

        Assert.Throws<InvalidOperationException>(() => service.LaunchInstaller("/tmp/package.tar.gz"));
        Assert.Empty(installer.Launched);
    }

    // ===== Windows =====

    [Fact]
    public void Windows_CanInstall_OnlyNextToTheInnoSetupUninstaller()
    {
        Assert.False(new WindowsUpdateInstaller(_temp.Path).CanInstall);

        var installed = Directory.CreateDirectory(Path.Combine(_temp.Path, "installed")).FullName;
        File.WriteAllBytes(Path.Combine(installed, WindowsUpdateInstaller.UninstallerFileName), []);

        Assert.True(new WindowsUpdateInstaller(installed).CanInstall);
    }

    [Fact]
    public void Windows_SilentArguments_InstallQuietlyAndRelaunch()
    {
        var arguments = WindowsUpdateInstaller.SilentArguments(@"C:\Temp\Updates\install.log");

        Assert.Contains("/VERYSILENT", arguments);
        Assert.Contains("/CLOSEAPPLICATIONS", arguments);
        Assert.Contains("/NORESTARTAPPLICATIONS", arguments);
        Assert.Contains("/RELAUNCH=1", arguments);
        Assert.Contains("/LOG=\"C:\\Temp\\Updates\\install.log\"", arguments);
    }

    // ===== Linux =====

    private string CreateLinuxCopy(string name, bool withMarker = true, bool withExecutable = true)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp.Path, name)).FullName;
        if (withExecutable)
            File.WriteAllText(Path.Combine(folder, LinuxUpdateInstaller.ExecutableName), "#!/bin/sh\n");
        if (withMarker)
            File.WriteAllText(Path.Combine(folder, LinuxUpdateInstaller.PackageMarkerFileName), "#!/bin/sh\n");
        return folder;
    }

    [Fact]
    public void Linux_CanInstall_AnUnpackedReleasePackage()
    {
        Assert.True(LinuxUpdateInstaller.IsPackagedCopy(CreateLinuxCopy("ScrollKeeper")));
        Assert.True(new LinuxUpdateInstaller(CreateLinuxCopy("WithSlash") + Path.DirectorySeparatorChar).CanInstall);
    }

    [Fact]
    public void Linux_CannotInstall_ADevelopmentBuild()
    {
        // bin/Debug/net10.0 has the executable but none of the package files.
        Assert.False(LinuxUpdateInstaller.IsPackagedCopy(CreateLinuxCopy("net10.0", withMarker: false)));
        Assert.False(LinuxUpdateInstaller.IsPackagedCopy(CreateLinuxCopy("empty", withExecutable: false)));
    }

    [Fact]
    public void Linux_Launch_RefusesACopyThatCannotUpdateItself()
    {
        var installer = new LinuxUpdateInstaller(CreateLinuxCopy("dev", withMarker: false));

        Assert.Throws<InvalidOperationException>(() => installer.Launch("/tmp/package.tar.gz"));
    }

    [Fact]
    public void Linux_PackageShipsTheMarkerFile()
    {
        // CanInstall relies on install.sh being part of every Linux package.
        var package = File.ReadAllText(Path.Combine(RepositoryRoot(), "installer", "linux", "package.sh"));

        Assert.Contains(LinuxUpdateInstaller.PackageMarkerFileName, package);
    }

    [Fact]
    public void Linux_Script_SwapsTheFolderAndStartsTheNewVersion()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var app = CreateLinuxCopy("ScrollKeeper");
        WriteExecutable(Path.Combine(app, "ScrollKeeper"), "old");
        File.WriteAllText(Path.Combine(app, "settings-left-by-old-version"), "");
        var package = CreatePackage("new");

        var started = RunInstallScript(package, app);

        Assert.Equal("new", started);
        Assert.Contains("echo new", File.ReadAllText(Path.Combine(app, "ScrollKeeper")));
        Assert.True(File.Exists(Path.Combine(app, LinuxUpdateInstaller.PackageMarkerFileName)));
        Assert.False(File.Exists(Path.Combine(app, "settings-left-by-old-version")));
        Assert.False(Directory.Exists(app + ".old"));
        Assert.False(File.Exists(package));
        Assert.Empty(Directory.EnumerateDirectories(_temp.Path, ".scrollkeeper-update.*"));
    }

    [Fact]
    public void Linux_Script_KeepsTheOldVersionWhenThePackageIsBroken()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var app = CreateLinuxCopy("ScrollKeeper");
        WriteExecutable(Path.Combine(app, "ScrollKeeper"), "old");
        var package = Path.Combine(_temp.Path, "broken.tar.gz");
        File.WriteAllText(package, "not a tar.gz");

        var started = RunInstallScript(package, app);

        Assert.Equal("old", started);
        Assert.Contains("echo old", File.ReadAllText(Path.Combine(app, "ScrollKeeper")));
        Assert.False(Directory.Exists(app + ".old"));
        Assert.Empty(Directory.EnumerateDirectories(_temp.Path, ".scrollkeeper-update.*"));
    }

    /// <summary>An executable that writes <paramref name="version"/> to $MARKER, to see which version started.</summary>
    [SupportedOSPlatform("linux")]
    private static void WriteExecutable(string path, string version)
    {
        File.WriteAllText(path, $"#!/bin/sh\necho {version} > \"$MARKER\"\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>ScrollKeeper-&lt;version&gt;-linux-x64.tar.gz as made by installer/linux/package.sh.</summary>
    [SupportedOSPlatform("linux")]
    private string CreatePackage(string version)
    {
        var source = Directory.CreateDirectory(Path.Combine(_temp.Path, "package-source", "ScrollKeeper")).FullName;
        WriteExecutable(Path.Combine(source, "ScrollKeeper"), version);
        File.WriteAllText(Path.Combine(source, LinuxUpdateInstaller.PackageMarkerFileName), "#!/bin/sh\n");

        var package = Path.Combine(_temp.Path, $"ScrollKeeper-{version}-linux-x64.tar.gz");
        using (var file = File.Create(package))
        using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            TarFile.CreateFromDirectory(source, gzip, includeBaseDirectory: true);

        return package;
    }

    /// <summary>Runs the install script for an already exited process; returns what the started version wrote.</summary>
    [SupportedOSPlatform("linux")]
    private string RunInstallScript(string package, string app)
    {
        using var exited = Process.Start("/bin/true")!;
        exited.WaitForExit();

        var marker = Path.Combine(_temp.Path, "started.txt");
        var info = UpdateScript.CreateStartInfo(LinuxUpdateInstaller.InstallScript, exited.Id, package, app);
        info.Environment["MARKER"] = marker;

        using var script = Process.Start(info)!;
        Assert.True(script.WaitForExit(30_000), "The install script did not finish.");

        return File.ReadAllText(marker).Trim();
    }

    // ===== macOS =====

    [Theory]
    [InlineData("/Applications/Scroll Keeper.app/Contents/MacOS/", "/Applications/Scroll Keeper.app")]
    [InlineData("/Users/igor/Apps/Scroll Keeper.app/Contents/MacOS", "/Users/igor/Apps/Scroll Keeper.app")]
    public void Mac_FindBundle_ReturnsTheRunningAppBundle(string appDirectory, string expected) =>
        Assert.Equal(expected, MacUpdateInstaller.FindBundle(appDirectory));

    [Theory]
    [InlineData("/Volumes/Scroll Keeper/Scroll Keeper.app/Contents/MacOS/")] // still on the disk image
    [InlineData("/private/var/folders/x/AppTranslocation/1234/d/Scroll Keeper.app/Contents/MacOS/")] // Gatekeeper copy
    [InlineData("/Users/igor/src/ScrollKeeper/bin/Debug/net10.0/")] // development build
    [InlineData("/Users/igor/Contents/MacOS/")] // not inside a bundle
    public void Mac_FindBundle_IgnoresCopiesThatCannotBeReplaced(string appDirectory) =>
        Assert.Null(MacUpdateInstaller.FindBundle(appDirectory));

    [Fact]
    public void Mac_CannotInstall_OutsideABundle() =>
        Assert.False(new MacUpdateInstaller(_temp.Path).CanInstall);

    [Fact]
    public void Mac_Script_UnpacksWithDittoAndReopensTheApp()
    {
        Assert.Contains("ditto -x -k \"$PACKAGE\"", MacUpdateInstaller.InstallScript);
        Assert.Contains("mv \"$APP.old\" \"$APP\"", MacUpdateInstaller.InstallScript); // rollback
        Assert.Contains("open \"$APP\"", MacUpdateInstaller.InstallScript);
    }

    // ===== Script runner =====

    [Fact]
    public void UpdateScript_PassesPathsAsArgumentsNotAsScriptText()
    {
        const string path = "/home/igor/My \"Apps\"/$HOME/ScrollKeeper";

        var info = UpdateScript.CreateStartInfo("echo \"$3\"", 4242, "/tmp/package.tar.gz", path);

        Assert.Equal("/bin/sh", info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.Equal(["-c", "echo \"$3\"", "scrollkeeper-updater", "4242", "/tmp/package.tar.gz", path],
            info.ArgumentList);
    }
}
