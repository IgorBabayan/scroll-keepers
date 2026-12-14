using System.Text;
using Avalonia.Platform;

namespace ScrollKeeper.Services.Desktop;

/// <summary>
/// Writes <c>$XDG_DATA_HOME/applications/scrollkeeper.desktop</c> (default <c>~/.local/share</c>) pointing at the
/// running executable, and the icon into the hicolor theme. Uses the same file and icon names as
/// installer/linux/install.sh, so it replaces that entry instead of adding a second one.
/// </summary>
internal sealed class LinuxDesktopEntryService : IDesktopEntryService
{
    internal const string DesktopFileName = "scrollkeeper.desktop";
    internal const string IconName = "scrollkeeper";

    /// <summary>Matches the X11 WM class / Wayland app id, so the dock groups the window under this entry.</summary>
    internal const string StartupWmClass = "ScrollKeeper";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _dataHome;
    private readonly Func<string?> _executablePath;
    private readonly Func<Stream> _openIcon;

    public LinuxDesktopEntryService()
        : this(
            DefaultDataHome(),
            () => Environment.ProcessPath,
            () => AssetLoader.Open(new Uri("avares://ScrollKeeper/Assets/App.png")))
    {
    }

    /// <summary>For tests: a custom data folder, executable path and icon.</summary>
    internal LinuxDesktopEntryService(string dataHome, Func<string?> executablePath, Func<Stream> openIcon)
    {
        _dataHome = dataHome;
        _executablePath = executablePath;
        _openIcon = openIcon;
    }

    public bool IsSupported => true;

    public async Task<string> CreateAsync(CancellationToken cancellationToken = default)
    {
        var executable = _executablePath();
        if (string.IsNullOrWhiteSpace(executable))
            throw new IOException("Cannot determine the application executable path.");

        await WriteIconAsync(cancellationToken).ConfigureAwait(false);

        var directory = Path.Combine(_dataHome, "applications");
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, DesktopFileName);
        var tempPath = path + ".tmp";

        // Written next to the target, then renamed: a menu that rescans the folder never sees half a file.
        await File.WriteAllTextAsync(tempPath, BuildEntry(executable), Utf8NoBom, cancellationToken)
            .ConfigureAwait(false);

        if (!OperatingSystem.IsWindows())
        {
            // rwxr-xr-x: some desktops only launch entries marked executable ("trusted").
            File.SetUnixFileMode(tempPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        File.Move(tempPath, path, overwrite: true);
        return path;
    }

    /// <summary>Content of the desktop file for <paramref name="executablePath"/>.</summary>
    internal static string BuildEntry(string executablePath) =>
        new StringBuilder(384)
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Name=Scroll Keeper\n")
            .Append("Comment=Keeps your Elder Scrolls Online addons organized and updated\n")
            .Append("Exec=").Append(QuoteExecArgument(executablePath)).Append('\n')
            .Append("Icon=").Append(IconName).Append('\n')
            .Append("Terminal=false\n")
            .Append("Categories=Game;Utility;\n")
            .Append("StartupWMClass=").Append(StartupWmClass).Append('\n')
            .ToString();

    /// <summary>
    /// Quotes a path for the Exec key (Desktop Entry Specification, "The Exec key"): inside double quotes
    /// <c>" ` $ \</c> are escaped with a backslash, and because the value itself is unescaped first, every backslash
    /// is written twice more. <c>%</c> starts a field code, so a literal one is <c>%%</c>.
    /// </summary>
    internal static string QuoteExecArgument(string value)
    {
        var builder = new StringBuilder(value.Length + 8).Append('"');

        foreach (var c in value)
        {
            switch (c)
            {
                case '"' or '`' or '$':
                    builder.Append('\\').Append(c);
                    break;
                case '\\':
                    builder.Append(@"\\\\");
                    break;
                case '%':
                    builder.Append("%%");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>Path of the icon in the user's hicolor theme.</summary>
    internal string IconPath => Path.Combine(_dataHome, "icons", "hicolor", "256x256", "apps", IconName + ".png");

    private async Task WriteIconAsync(CancellationToken cancellationToken)
    {
        var path = IconPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var source = _openIcon();
        await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 16384,
            useAsync: true);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }

    private static string DefaultDataHome()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return string.IsNullOrWhiteSpace(dataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : dataHome;
    }
}
