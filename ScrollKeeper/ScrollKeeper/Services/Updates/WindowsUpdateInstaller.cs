using System.Diagnostics;

namespace ScrollKeeper.Services.Updates;

/// <summary>Windows: runs the downloaded Inno Setup installer silently over the existing installation.</summary>
internal sealed class WindowsUpdateInstaller(string appDirectory) : IUpdateInstaller
{
    /// <summary>Inno Setup always names the uninstaller of the first install like this.</summary>
    internal const string UninstallerFileName = "unins000.exe";

    // Checked once: the answer cannot change while the app runs.
    private readonly Lazy<bool> _canInstall = new(() => File.Exists(Path.Combine(appDirectory, UninstallerFileName)));

    public bool CanInstall => _canInstall.Value;

    public void Launch(string packagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);

        var folder = Path.GetDirectoryName(packagePath) ?? Path.GetTempPath();

        Process.Start(new ProcessStartInfo
        {
            FileName = packagePath,
            Arguments = SilentArguments(Path.Combine(folder, "install.log")),
            // Shell execute lets Windows show the UAC prompt if the app was installed for all users.
            UseShellExecute = true,
            WorkingDirectory = folder
        })?.Dispose();
    }

    /// <summary>
    /// /VERYSILENT              no wizard and no progress window
    /// /CLOSEAPPLICATIONS       close this app if it is still running when files are replaced
    /// /NORESTARTAPPLICATIONS   do not let Restart Manager start it again...
    /// /RELAUNCH=1              ...because the installer script starts it itself after installation
    /// </summary>
    internal static string SilentArguments(string logPath) =>
        $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /RELAUNCH=1 /LOG=\"{logPath}\"";
}
