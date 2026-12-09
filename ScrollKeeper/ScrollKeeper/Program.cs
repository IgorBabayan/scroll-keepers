using Avalonia;
using ScrollKeeper.Services.SingleInstance;
using ScrollKeeper.Services.Settings;

namespace ScrollKeeper;

internal static class Program
{
    /// <summary>
    /// Entry point. Nothing that touches Avalonia may run before <see cref="AppBuilder"/> is configured.
    /// </summary>
    [STAThread]
    public static void Main(string[] args)
    {
        // Only one instance per user: a second launch brings the running window to the front and exits right away,
        // before any UI is loaded.
        using var instanceGuard = SingleInstanceGuard.AcquireOrActivate(AppPaths.InstanceLockFile, SingleInstanceGuard.DefaultPipeName);
        if (instanceGuard is null)
            return;

        InstanceGuard = instanceGuard;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// The single-instance lock of this process; <c>null</c> when the app is not started through <see cref="Main"/>
    /// (e.g. the IDE previewer).
    /// </summary>
    internal static SingleInstanceGuard? InstanceGuard { get; private set; }

    /// <summary>Also used by the Avalonia previewer of IDEs.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder
        .Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
