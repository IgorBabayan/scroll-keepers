using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScrollKeeper.Presentation.Services;
using ScrollKeeper.Presentation.Services.Toasts;
using ScrollKeeper.Presentation.ViewModels.Settings;
using ScrollKeeper.Services.Desktop;
using ScrollKeeper.Services.Settings;
using ScrollKeeper.Services.Updates;

namespace ScrollKeeper.Tests.Presentation;

/// <summary>The "Create desktop file" button in Settings.</summary>
public sealed class SettingsViewModelDesktopEntryTests
{
    private readonly FakeToastService _toasts = new();

    private SettingsViewModel CreateViewModel(IDesktopEntryService desktopEntry) =>
        new(new FakeSettingsService(), new FakeFolderPicker(), new FakeUpdateService(), new FakeAutoUpdater(),
            desktopEntry, _toasts);

    [Fact]
    public void Command_IsAvailableOnlyWhereDesktopFilesAreSupported()
    {
        Assert.True(CreateViewModel(new FakeDesktopEntry { IsSupported = true }).CanCreateDesktopEntry);

        var unsupported = CreateViewModel(new FakeDesktopEntry { IsSupported = false });
        Assert.False(unsupported.CanCreateDesktopEntry);
        Assert.False(unsupported.CreateDesktopEntryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Command_CreatesTheEntryAndReportsWhereItIs()
    {
        var desktopEntry = new FakeDesktopEntry { Path = "/home/igor/.local/share/applications/scrollkeeper.desktop" };

        await CreateViewModel(desktopEntry).CreateDesktopEntryCommand.ExecuteAsync(null);

        Assert.Equal(1, desktopEntry.Calls);
        var toast = Assert.Single(_toasts.Shown);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.Equal(desktopEntry.Path, toast.Details);
    }

    [Fact]
    public async Task Command_ReportsAFailureInsteadOfThrowing()
    {
        var desktopEntry = new FakeDesktopEntry { Error = new UnauthorizedAccessException("Access denied.") };

        await CreateViewModel(desktopEntry).CreateDesktopEntryCommand.ExecuteAsync(null);

        var toast = Assert.Single(_toasts.Shown);
        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Equal("Access denied.", toast.Details);
    }

    // ===== Fakes =====

    private sealed class FakeDesktopEntry : IDesktopEntryService
    {
        public bool IsSupported { get; init; } = true;
        public string Path { get; init; } = "/tmp/scrollkeeper.desktop";
        public Exception? Error { get; init; }
        public int Calls { get; private set; }

        public Task<string> CreateAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Error is null ? Task.FromResult(Path) : Task.FromException<string>(Error);
        }
    }

    private sealed class FakeToastService : IToastService
    {
        private readonly ObservableCollection<Toast> _toasts = [];

        public FakeToastService() => Toasts = new ReadOnlyObservableCollection<Toast>(_toasts);

        public List<Toast> Shown { get; } = [];
        public ReadOnlyObservableCollection<Toast> Toasts { get; }
        public IRelayCommand<Toast> DismissCommand { get; } = new RelayCommand<Toast>(_ => { });

        public Toast Show(string message, ToastSeverity severity = ToastSeverity.Info, TimeSpan? duration = null)
        {
            var toast = new Toast(message, severity, isClosable: true);
            Shown.Add(toast);
            return toast;
        }

        public Toast ShowPersistent(string message, ToastSeverity severity = ToastSeverity.Info, bool isClosable = false) =>
            Show(message, severity);

        public void Dismiss(Toast toast)
        {
        }
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public string AddonsFolder => "/tmp/AddOns";
        public event EventHandler<AppSettings>? SettingsChanged { add { } remove { } }

        public void Save(AppSettings settings)
        {
        }
    }

    private sealed class FakeFolderPicker : IFolderPickerService
    {
        public Task<string?> PickFolderAsync(string title, string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    private sealed class FakeUpdateService : IUpdateService
    {
        public Version CurrentVersion { get; } = new(0, 1, 0);
        public bool IsInstalled => true;

        public Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<UpdateInfo?>(null);

        public Task<string> DownloadAsync(UpdateInfo update, IProgress<DownloadProgress>? progress,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void LaunchInstaller(string installerPath) => throw new NotSupportedException();

        public void CleanupDownloads()
        {
        }
    }

    private sealed class FakeAutoUpdater : IAutoUpdater
    {
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public bool IsBusy => false;
        public UpdateInfo? AvailableUpdate => null;
        public bool CanInstall => true;
        public Task RunOnStartupAsync() => Task.CompletedTask;
        public Task<bool> CheckForUpdatesAsync() => Task.FromResult(false);
        public Task DownloadAndInstallAsync(int? restartDelaySeconds = null) => Task.CompletedTask;
    }
}
