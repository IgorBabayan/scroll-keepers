using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ScrollKeeper.Presentation.Services.Notifications;
using ScrollKeeper.Presentation.Services.Toasts;
using ScrollKeeper.Services.Settings;
using ScrollKeeper.Services.Updates;

namespace ScrollKeeper.Presentation.Services;

public sealed partial class AutoUpdater(
    ISettingsService settingsService,
    IUpdateService updateService,
    IToastService toastService,
    INotificationCenter notifications) : ObservableObject, IAutoUpdater
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Action center key of the "new version available" notification.</summary>
    private const string AppUpdateKey = "app-update";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private UpdateInfo? _availableUpdate;

    public bool CanInstall => updateService.IsInstalled;

    public async Task RunOnStartupAsync()
    {
        if (!settingsService.Current.AutoUpdate || !updateService.IsInstalled || IsBusy)
            return;

        UpdateInfo? update;
        IsBusy = true;
        try
        {
            update = await CheckCoreAsync();
        }
        catch (Exception ex) when (IsCheckError(ex))
        {
            // Offline, GitHub unavailable or rate-limited: silently keep the current version.
            Debug.WriteLine($"Update check failed: {ex.Message}");
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (update is null)
        {
            // Up to date: remove installers left over from the previous update.
            updateService.CleanupDownloads();
            return;
        }

        await DownloadAndInstallAsync();
    }

    public async Task<bool> CheckForUpdatesAsync()
    {
        if (IsBusy)
            return AvailableUpdate is not null;

        IsBusy = true;
        try
        {
            var update = await CheckCoreAsync();

            if (update is null)
                toastService.Show("You are up to date", ToastSeverity.Success);
            else
                toastService.Show($"A new version {update.Version.ToString(3)} is available");

            return update is not null;
        }
        catch (Exception ex) when (IsCheckError(ex))
        {
            toastService.Show("Could not check for updates", ToastSeverity.Error).Details = Describe(ex);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task DownloadAndInstallAsync(int? restartDelaySeconds = null)
    {
        var update = AvailableUpdate;
        if (update is null || IsBusy || !updateService.IsInstalled)
            return;

        IsBusy = true;
        using var cancellation = new CancellationTokenSource();
        var version = update.Version.ToString(3);

        var toast = toastService.ShowPersistent("A new version is downloading");
        toast.Details = $"Version {version}";
        toast.Progress = 0;
        toast.SetAction("Cancel", cancellation.Cancel);

        try
        {
            // Progress<T> is created on the UI thread, so reports arrive on the UI thread.
            var progress = new Progress<DownloadProgress>(p =>
            {
                toast.Progress = p.Fraction ?? 0;
                toast.Details = p.TotalBytes > 0
                    ? $"Version {version} · {ToMegabytes(p.BytesReceived):0.0} of {ToMegabytes(p.TotalBytes):0.0} MB"
                    : $"Version {version} · {ToMegabytes(p.BytesReceived):0.0} MB";
            });

            var installerPath = await updateService.DownloadAsync(update, progress, cancellation.Token);
            toastService.Dismiss(toast);

            if (!await CountdownAsync(restartDelaySeconds ?? settingsService.Current.RestartDelaySeconds))
                return;

            updateService.LaunchInstaller(installerPath);

            // Exit now so the installer can replace the files; it starts the new version afterwards.
            App.Shutdown();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            toastService.Show("Update cancelled");
        }
        catch (Exception ex) when (IsInstallError(ex))
        {
            // Network problem, bad download or the UAC prompt was declined: keep running the current version.
            Debug.WriteLine($"Update failed: {ex}");
            toastService.Show("Update failed", ToastSeverity.Error).Details = Describe(ex);
            notifications.Add("Scroll Keeper update failed", ToastSeverity.Error, Describe(ex))
                .SetAction("Try again", () => _ = DownloadAndInstallAsync());
        }
        finally
        {
            toastService.Dismiss(toast);
            IsBusy = false;
        }
    }

    /// <summary>Shows "Application will restart in N seconds" and ticks it down.</summary>
    /// <returns><c>false</c> if the user cancelled the restart.</returns>
    private async Task<bool> CountdownAsync(int restartDelaySeconds)
    {
        var seconds = Math.Clamp(restartDelaySeconds, 0, AppSettings.MaxRestartDelaySeconds);
        if (seconds == 0)
            return true;

        using var cancellation = new CancellationTokenSource();
        var toast = toastService.ShowPersistent(RestartMessage(seconds));
        toast.Details = "Scroll Keeper starts again automatically after installation.";
        toast.SetAction("Cancel", cancellation.Cancel);

        try
        {
            for (var remaining = seconds; remaining > 0; remaining--)
            {
                toast.Message = RestartMessage(remaining);
                toast.Progress = (double)remaining / seconds;
                await Task.Delay(TimeSpan.FromSeconds(1), cancellation.Token);
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            toastService.Show("Restart cancelled. Use \"Download and update\" in Settings to install later.");
            return false;
        }
        finally
        {
            toastService.Dismiss(toast);
        }
    }

    private async Task<UpdateInfo?> CheckCoreAsync()
    {
        using var timeout = new CancellationTokenSource(CheckTimeout);
        var update = await updateService.CheckForUpdateAsync(timeout.Token);
        AvailableUpdate = update;
        UpdateNotification(update);
        return update;
    }

    /// <summary>Keeps "A new version is available" in the action center while an update is pending.</summary>
    private void UpdateNotification(UpdateInfo? update)
    {
        if (update is null)
        {
            notifications.Remove(AppUpdateKey);
            return;
        }

        var version = update.Version.ToString(3);
        if (CanInstall)
        {
            notifications.Set(AppUpdateKey, $"Scroll Keeper {version} is available", ToastSeverity.Info,
                "Download it now; the application restarts into the new version.",
                "Download and update", () => _ = DownloadAndInstallAsync());
        }
        else
        {
            // Not an installed copy (e.g. run from the build folder, or Linux / macOS, where updates are not
            // installed automatically): the update cannot be installed in place.
            notifications.Set(AppUpdateKey, $"Scroll Keeper {version} is available", ToastSeverity.Info,
                OperatingSystem.IsWindows()
                    ? "Install it with the installer from the release page."
                    : "Download it from the release page.",
                "Open release page",
                update.ReleasePageUrl is { } page ? () => OpenUrl(page) : null);
        }
    }

    private static void OpenUrl(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"Could not open {url}: {ex.Message}");
        }
    }

    private static string RestartMessage(int seconds) =>
        seconds == 1
            ? "Application will restart in 1 second"
            : $"Application will restart in {seconds} seconds";

    // CryptographicException: the embedded update public key is unusable, so nothing can be verified or installed.
    private static bool IsCheckError(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or JsonException or IOException
            or CryptographicException;

    private static bool IsInstallError(Exception ex) =>
        ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
            or Win32Exception or CryptographicException;

    private static string Describe(Exception ex) =>
        ex is OperationCanceledException ? "The request timed out." : ex.Message;

    private static double ToMegabytes(long bytes) => bytes / 1024d / 1024d;
}
