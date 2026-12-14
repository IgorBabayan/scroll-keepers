namespace ScrollKeeper.Services.Updates;

/// <summary>
/// Platform part of an update: whether this copy can replace itself and how the downloaded package is installed.
/// </summary>
public interface IUpdateInstaller
{
    /// <summary>
    /// True when this copy can install an update in place: the Windows installer was used, the Linux package was
    /// unpacked (install.sh) into a writable folder, or the macOS app bundle sits in a writable folder.
    /// Development builds, copies run from a read-only place or a mounted image are never updated.
    /// </summary>
    bool CanInstall { get; }

    /// <summary>
    /// Starts installing <paramref name="packagePath"/> (installer, .tar.gz or .zip). The installation waits for this
    /// process to exit and starts the new version afterwards, so the caller must shut down right after this returns.
    /// </summary>
    void Launch(string packagePath);
}

internal static class UpdateInstallers
{
    /// <summary>The installer for the running operating system.</summary>
    public static IUpdateInstaller ForCurrentPlatform()
    {
        var baseDirectory = AppContext.BaseDirectory;

        if (OperatingSystem.IsWindows())
            return new WindowsUpdateInstaller(baseDirectory);
        if (OperatingSystem.IsLinux())
            return new LinuxUpdateInstaller(baseDirectory);
        if (OperatingSystem.IsMacOS())
            return new MacUpdateInstaller(baseDirectory);

        return new NullUpdateInstaller();
    }

    /// <summary>
    /// True when files can be created in <paramref name="directory"/> (and so the folders inside it can be renamed).
    /// A probe file is the only check that is reliable on every OS (ACLs, read-only mounts, sandboxes).
    /// </summary>
    internal static bool IsWritable(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".scrollkeeper-write-test-{Environment.ProcessId}");
            using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>Unknown operating system: updates are announced, never installed.</summary>
internal sealed class NullUpdateInstaller : IUpdateInstaller
{
    public bool CanInstall => false;

    public void Launch(string packagePath) =>
        throw new PlatformNotSupportedException("Updates cannot be installed on this operating system.");
}
