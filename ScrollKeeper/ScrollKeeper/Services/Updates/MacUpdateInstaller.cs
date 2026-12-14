namespace ScrollKeeper.Services.Updates;

/// <summary>
/// macOS: replaces the running <c>Scroll Keeper.app</c> with the bundle from the downloaded
/// <c>ScrollKeeper-&lt;version&gt;-osx-&lt;arch&gt;.zip</c>, then opens it again.
/// </summary>
internal sealed class MacUpdateInstaller : IUpdateInstaller
{
    private const string MacOsFolderSuffix = "/Contents/MacOS";

    /// <summary>
    /// $1 = PID to wait for, $2 = package (.zip made by ditto), $3 = current .app bundle.
    /// ditto keeps the bundle's permissions and ad-hoc signature; the old bundle is restored if the copy fails.
    /// </summary>
    internal const string InstallScript = """
        trap '' HUP
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        PACKAGE="$2"; APP="$3"
        STAGE="$(mktemp -d /tmp/scrollkeeper-update.XXXXXX)"
        if [ -n "$STAGE" ] && ditto -x -k "$PACKAGE" "$STAGE"; then
            SRC="$(find "$STAGE" -maxdepth 1 -name '*.app' | head -n 1)"
            if [ -n "$SRC" ] && mv "$APP" "$APP.old"; then
                if ditto "$SRC" "$APP"; then rm -rf "$APP.old"; else rm -rf "$APP"; mv "$APP.old" "$APP"; fi
                xattr -dr com.apple.quarantine "$APP" 2>/dev/null
            fi
        fi
        [ -n "$STAGE" ] && rm -rf "$STAGE"
        rm -f "$PACKAGE"
        open "$APP"
        """;

    private readonly string? _bundle;
    private readonly Lazy<bool> _canInstall;

    public MacUpdateInstaller(string appDirectory)
    {
        _bundle = FindBundle(appDirectory);
        _canInstall = new Lazy<bool>(() =>
            _bundle is not null && Path.GetDirectoryName(_bundle) is { } parent && UpdateInstallers.IsWritable(parent));
    }

    public bool CanInstall => _canInstall.Value;

    public void Launch(string packagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        if (!CanInstall || _bundle is null)
            throw new InvalidOperationException("This copy of Scroll Keeper cannot be updated in place.");

        UpdateScript.RunAfterExit(InstallScript, packagePath, _bundle);
    }

    /// <summary>
    /// <c>/Applications/Scroll Keeper.app/Contents/MacOS/</c> → <c>/Applications/Scroll Keeper.app</c>.
    /// <c>null</c> for a publish folder, a bundle still on the mounted disk image (/Volumes) or one that Gatekeeper
    /// runs from a randomized read-only copy (App Translocation).
    /// </summary>
    internal static string? FindBundle(string appDirectory)
    {
        var path = appDirectory.Replace('\\', '/').TrimEnd('/');
        if (!path.EndsWith(MacOsFolderSuffix, StringComparison.Ordinal))
            return null;

        var bundle = path[..^MacOsFolderSuffix.Length];
        if (!bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            || bundle.StartsWith("/Volumes/", StringComparison.Ordinal)
            || bundle.Contains("/AppTranslocation/", StringComparison.Ordinal))
            return null;

        return bundle;
    }
}
