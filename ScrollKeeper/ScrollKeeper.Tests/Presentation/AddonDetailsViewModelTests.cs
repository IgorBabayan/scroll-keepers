using ScrollKeeper.Presentation.Services;
using ScrollKeeper.Presentation.ViewModels.Addons;
using ScrollKeeper.Services.Addons;
using ScrollKeeper.Services.Catalog;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Presentation;

public sealed class AddonDetailsViewModelTests
{
    private const string Thumbnail = "https://cdn.esoui.com/thumb.png";
    private const string Image = "https://cdn.esoui.com/full.png";

    private readonly FakeImageCache _images = new();
    private readonly PendingCatalog _catalog = new();

    [Fact]
    public async Task LoadAsync_AfterClose_DownloadsNothing()
    {
        var viewModel = CreateViewModel();
        viewModel.OnClosed();

        await viewModel.LoadAsync();

        Assert.Empty(_images.Requests);
        Assert.Equal(0, _catalog.Calls);
    }

    [Fact]
    public async Task OnClosed_CancelsTheDetailsRequest_WithoutShowingAnError()
    {
        var viewModel = CreateViewModel();
        var load = viewModel.LoadAsync();
        Assert.True(viewModel.IsLoading);

        viewModel.OnClosed();
        await load.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(_catalog.LastToken.IsCancellationRequested);
        Assert.False(viewModel.IsLoading);
        Assert.Null(viewModel.Error);
    }

    [Fact]
    public async Task OnClosed_SkipsFullSizeScreenshots_NotStartedYet()
    {
        var viewModel = CreateViewModel();
        _ = viewModel.LoadAsync();
        var screenshot = Assert.Single(viewModel.Screenshots);
        Assert.Equal([Thumbnail], _images.Requests);

        viewModel.OnClosed();
        _images.Complete(Thumbnail);
        // Give the screenshot time to continue after its thumbnail (continuations run on the thread pool).
        await Task.Delay(200);

        Assert.Null(screenshot.Image);
        Assert.DoesNotContain(Image, _images.Requests);
    }

    [Fact]
    public async Task ScreenshotLoad_DownloadsFullPicture_WhileOpen()
    {
        var screenshot = new ScreenshotViewModel(Thumbnail, Image);

        var load = screenshot.LoadAsync(_images, 360);
        _images.Complete(Thumbnail);
        await WaitUntil(() => _images.Requests.Contains(Image));
        _images.Complete(Image);
        await load.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([Thumbnail, Image], _images.Requests);
    }

    [Fact]
    public async Task ScreenshotLoad_WithCancelledToken_DownloadsNothing()
    {
        var screenshot = new ScreenshotViewModel(Thumbnail, Image);

        await screenshot.LoadAsync(_images, 360, new CancellationToken(canceled: true));

        Assert.Empty(_images.Requests);
    }

    private AddonDetailsViewModel CreateViewModel()
    {
        var item = new AddonItemViewModel("1", new NoActions(), _images);
        item.SetCatalog(TestData.Catalog("1", "1.0", 0, "Main") with { Thumbnails = [Thumbnail], Images = [Image] }, null);
        return new AddonDetailsViewModel(item, _catalog, _images, new NoWindows());
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    /// <summary>Details requests wait until they are cancelled.</summary>
    private sealed class PendingCatalog : IAddonCatalog
    {
        public int Calls { get; private set; }

        public CancellationToken LastToken { get; private set; }

        public Task<AddonCatalogSnapshot> LoadAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<AddonDetails> GetDetailsAsync(string addonId, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastToken = cancellationToken;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }
    }

    private sealed class NoActions : IAddonActions
    {
        public Task InstallAsync(AddonItemViewModel item) => Task.CompletedTask;

        public Task RemoveAsync(AddonItemViewModel item) => Task.CompletedTask;

        public void OpenDetails(AddonItemViewModel item)
        {
        }
    }

    private sealed class NoWindows : IWindowService
    {
        public Task<bool> ShowSettingsAsync() => Task.FromResult(false);

        public Task ShowAddonDetailsAsync(AddonItemViewModel item) => Task.CompletedTask;

        public Task ShowImageViewerAsync(string title, IReadOnlyList<ScreenshotViewModel> pictures, int index) =>
            Task.CompletedTask;

        public Task<bool> ConfirmRemovalAsync(string addonName, RemovalPlan plan) => Task.FromResult(false);
    }
}
