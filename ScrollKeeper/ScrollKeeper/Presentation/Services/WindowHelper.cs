using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace ScrollKeeper.Presentation.Services;

internal static class WindowHelper
{
    /// <summary>The currently active window, falling back to the main window. Used as dialog owner.</summary>
    public static Window? GetActiveWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        return desktop.Windows.FirstOrDefault(w => w.IsActive) ?? desktop.MainWindow;
    }

    /// <summary>
    /// The state to bring a window back in: a minimized window returns to the state it had before (normal or
    /// maximized); any other state is kept.
    /// </summary>
    public static WindowState GetRestoreState(WindowState current, WindowState beforeMinimized) =>
        current != WindowState.Minimized
            ? current
            : beforeMinimized == WindowState.Minimized ? WindowState.Normal : beforeMinimized;
}
