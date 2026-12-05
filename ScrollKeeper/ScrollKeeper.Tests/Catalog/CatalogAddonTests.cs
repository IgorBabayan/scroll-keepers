using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Catalog;

public sealed class CatalogAddonTests
{
    [Fact]
    public void Equals_ComparesListsByContent()
    {
        var a = TestData.Catalog("1", "1.0", 10, "Main", "Lib") with { Thumbnails = ["https://t/1.png"] };
        var b = TestData.Catalog("1", "1.0", 10, "Main", "Lib") with { Thumbnails = ["https://t/1.png"] };

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equals_DetectsChangedValuesAndLists()
    {
        var a = TestData.Catalog("1", "1.0", 10, "Main");

        Assert.NotEqual(a, TestData.Catalog("1", "1.1", 10, "Main"));
        Assert.NotEqual(a, TestData.Catalog("1", "1.0", 11, "Main"));
        Assert.NotEqual(a, TestData.Catalog("1", "1.0", 10, "Main", "Extra"));
        Assert.NotEqual(a, a with { Images = ["https://i/1.png"] });
        Assert.False(a.Equals(null));
    }
}
