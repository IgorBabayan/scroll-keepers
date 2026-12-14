namespace ScrollKeeper.Services.Updates;

/// <summary>
/// Linux: swaps the application folder (e.g. <c>~/.local/share/ScrollKeeper</c> made by install.sh) for the one in the
/// downloaded <c>ScrollKeeper-&lt;version&gt;-linux-&lt;arch&gt;.tar.gz</c>, then starts the new version.
/// The folder keeps its path, so the applications menu entry and the desktop file keep working.
/// </summary>
internal sealed class LinuxUpdateInstaller : IUpdateInstaller
{
    internal const string ExecutableName = "ScrollKeeper";

    /// <summary>Shipped in every Linux package (installer/linux/package.sh); never in a development build.</summary>
    internal const string PackageMarkerFileName = "install.sh";

    /// <summary>
    /// $1 = PID to wait for, $2 = package (.tar.gz), $3 = application folder.
    /// The package is unpacked next to the application folder (same file system, so both renames are atomic);
    /// if anything fails the old folder is put back. The application is started again in every case.
    /// </summary>
    internal const string InstallScript = """
        trap '' HUP
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        PACKAGE="$2"; DIR="$3"
        PARENT="$(dirname "$DIR")"
        if STAGE="$(mktemp -d "$PARENT/.scrollkeeper-update.XXXXXX")"; then
            if tar -xzf "$PACKAGE" -C "$STAGE" && [ -x "$STAGE/ScrollKeeper/ScrollKeeper" ]; then
                rm -rf "$DIR.old"
                if mv "$DIR" "$DIR.old"; then
                    if mv "$STAGE/ScrollKeeper" "$DIR"; then rm -rf "$DIR.old"; else mv "$DIR.old" "$DIR"; fi
                fi
            fi
            rm -rf "$STAGE"
        fi
        rm -f "$PACKAGE"
        cd "$DIR" 2>/dev/null || cd /
        exec "$DIR/ScrollKeeper" >/dev/null 2>&1
        """;

    private readonly string _appDirectory;
    private readonly Lazy<bool> _canInstall;

    public LinuxUpdateInstaller(string appDirectory)
    {
        _appDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory));
        _canInstall = new Lazy<bool>(() => IsPackagedCopy(_appDirectory));
    }

    public bool CanInstall => _canInstall.Value;

    public void Launch(string packagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        if (!CanInstall)
            throw new InvalidOperationException("This copy of Scroll Keeper cannot be updated in place.");

        UpdateScript.RunAfterExit(InstallScript, packagePath, _appDirectory);
    }

    /// <summary>An unpacked release package whose folder can be replaced (its parent is writable).</summary>
    internal static bool IsPackagedCopy(string appDirectory)
    {
        if (!File.Exists(Path.Combine(appDirectory, ExecutableName))
            || !File.Exists(Path.Combine(appDirectory, PackageMarkerFileName)))
            return false;

        var parent = Path.GetDirectoryName(appDirectory);
        return parent is not null && UpdateInstallers.IsWritable(parent);
    }
}
