namespace ScrollKeeper.Services.Updates;

/// <summary>Checks GitHub Releases for a newer version and installs it.</summary>
public interface IUpdateService
{
    /// <summary>Version of the running application (Major.Minor.Build).</summary>
    Version CurrentVersion { get; }

    /// <summary>
    /// True when this copy can install an update in place (see <see cref="IUpdateInstaller.CanInstall"/>):
    /// installed with the Windows installer, an unpacked Linux package, or a macOS app bundle in a writable folder.
    /// Updates are never applied to development builds.
    /// </summary>
    bool IsInstalled { get; }

    /// <summary>Returns the latest release if it is newer than <see cref="CurrentVersion"/>, otherwise <c>null</c>.</summary>
    Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads (and verifies) the installer, returning the local file path.</summary>
    Task<string> DownloadAsync(UpdateInfo update, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts installing the downloaded file (silent installer on Windows, folder / app bundle swap on Linux and
    /// macOS). The installation waits for this app to exit, then starts the new version, so the caller must shut
    /// the application down right after this returns.
    /// </summary>
    void LaunchInstaller(string installerPath);

    /// <summary>Removes installers downloaded by previous updates. Never throws.</summary>
    void CleanupDownloads();
}
