namespace ScrollKeeper.Services.Desktop;

/// <summary>Adds Scroll Keeper to the Linux applications menu (a freedesktop.org <c>.desktop</c> file and icon).</summary>
public interface IDesktopEntryService
{
    /// <summary>True on Linux; elsewhere the operating system has its own shortcuts.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Writes (or replaces) the desktop file that starts the running executable, and its icon.
    /// </summary>
    /// <returns>Path of the desktop file.</returns>
    /// <exception cref="IOException">The file or the icon could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The applications folder is not writable.</exception>
    Task<string> CreateAsync(CancellationToken cancellationToken = default);
}

/// <summary>Windows and macOS: no desktop files.</summary>
internal sealed class NullDesktopEntryService : IDesktopEntryService
{
    public bool IsSupported => false;

    public Task<string> CreateAsync(CancellationToken cancellationToken = default) =>
        throw new PlatformNotSupportedException("Desktop files are created on Linux only.");
}
