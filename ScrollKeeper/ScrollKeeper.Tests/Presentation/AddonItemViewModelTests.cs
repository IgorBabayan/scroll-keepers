using System.ComponentModel;
using ScrollKeeper.Presentation.ViewModels.Addons;
using ScrollKeeper.Services.Addons;
using ScrollKeeper.Services.Catalog;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Presentation;

public sealed class AddonItemViewModelTests
{
    private static readonly CatalogCategory Category = new("1", "Utilities", null, []);

    [Fact]
    public void SetCatalog_RaisesChanges_WhenEntryChanges()
    {
        var item = CreateItem();
        var changes = Record(item);

        item.SetCatalog(TestData.Catalog("1", "1.0", 0, "Main"), Category);

        Assert.Contains(nameof(AddonItemViewModel.Name), changes);
        Assert.Contains(nameof(AddonItemViewModel.Details), changes);
    }

    [Fact]
    public void SetCatalog_RaisesNothing_ForEqualEntry_ButKeepsTheNewInstance()
    {
        var item = CreateItem();
        item.SetCatalog(TestData.Catalog("1", "1.0", 0, "Main"), Category);
        var changes = Record(item);

        var refreshed = TestData.Catalog("1", "1.0", 0, "Main");
        item.SetCatalog(refreshed, new CatalogCategory("1", "Utilities", null, []));

        Assert.Empty(changes);
        Assert.Same(refreshed, item.Catalog);
    }

    [Fact]
    public void SetCatalog_RaisesChanges_WhenOnlyTheCategoryChanges()
    {
        var item = CreateItem();
        item.SetCatalog(TestData.Catalog("1", "1.0", 0, "Main"), Category);
        var changes = Record(item);

        item.SetCatalog(TestData.Catalog("1", "1.0", 0, "Main"), Category with { Title = "Libraries" });

        Assert.Contains(nameof(AddonItemViewModel.Byline), changes);
        Assert.Equal("Libraries", item.CategoryTitle);
    }

    [Fact]
    public void SetInstalled_RaisesNothing_ForEqualRescan_ButKeepsTheNewInstance()
    {
        var item = CreateItem();
        item.SetInstalled(Installed("1.0"));
        var changes = Record(item);

        var rescan = Installed("1.0");
        item.SetInstalled(rescan);

        Assert.Empty(changes);
        Assert.Same(rescan, item.Installed);
    }

    [Fact]
    public void SetInstalled_RaisesChanges_WhenInstalledVersionChanges()
    {
        var item = CreateItem();
        item.SetInstalled(Installed("1.0"));
        var changes = Record(item);

        item.SetInstalled(Installed("2.0"));

        Assert.Contains(nameof(AddonItemViewModel.InstalledVersion), changes);
        Assert.Equal("2.0", item.InstalledVersion);
    }

    [Fact]
    public void SetInstalled_RaisesChanges_WhenUninstalled()
    {
        var item = CreateItem();
        item.SetInstalled(Installed("1.0"));
        var changes = Record(item);

        item.SetInstalled(null);

        Assert.Contains(nameof(AddonItemViewModel.IsInstalled), changes);
        Assert.False(item.IsInstalled);
    }

    private static InstalledAddon Installed(string version) =>
        Assert.Single(AddonMatcher.Match([TestData.Local("Main", version)], [], new Dictionary<string, InstallRecord>()));

    private static AddonItemViewModel CreateItem() => new("1", new NoActions(), new FakeImageCache());

    private static List<string?> Record(INotifyPropertyChanged source)
    {
        var changes = new List<string?>();
        source.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        return changes;
    }

    private sealed class NoActions : IAddonActions
    {
        public Task InstallAsync(AddonItemViewModel item) => Task.CompletedTask;

        public Task RemoveAsync(AddonItemViewModel item) => Task.CompletedTask;

        public void OpenDetails(AddonItemViewModel item)
        {
        }
    }
}
