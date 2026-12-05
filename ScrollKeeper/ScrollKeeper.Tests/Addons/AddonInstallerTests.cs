using System.IO.Compression;
using ScrollKeeper.Services.Addons;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.Addons;

public sealed class AddonInstallerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ExtractToStaging_ReportsWholePercentsOnly_ForLargeArchives()
    {
        const int files = 2000;
        var archive = CreateArchive(Enumerable.Range(0, files).Select(i => $"LibBig/file{i}.lua"));
        var progress = new RecordingProgress();

        ExtractToStaging(archive, progress);

        // One report per whole percent (0..90), not one per file.
        Assert.InRange(progress.Reports.Count, 1, 91);
        Assert.All(progress.Reports, p => Assert.Equal(InstallStage.Installing, p.Stage));
        Assert.Equal(0.9, progress.Reports[^1].Fraction!.Value, precision: 6);
        Assert.Equal(progress.Reports.Count, progress.Reports.Select(p => (int)(p.Fraction!.Value * 100)).Distinct().Count());
    }

    [Fact]
    public void ExtractToStaging_ReturnsTopLevelFoldersOnce_InArchiveOrder()
    {
        var archive = CreateArchive(["Main/Main.txt", "lib/a.lua", "Main/sub/b.lua", "LIB/c.lua", "readme.txt"]);

        var folders = ExtractToStaging(archive, progress: null);

        Assert.Equal(new[] { "Main", "lib" }, folders);
    }

    private IReadOnlyList<string> ExtractToStaging(string archive, IProgress<InstallProgress>? progress) =>
        AddonInstaller.ExtractToStaging(archive, Path.Combine(_temp.Path, "staging"), progress, CancellationToken.None);

    private string CreateArchive(IEnumerable<string> entries)
    {
        var path = Path.Combine(_temp.Path, "addon.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
            writer.Write("-- test");
        }

        return path;
    }

    /// <summary>Records reports synchronously (<see cref="Progress{T}"/> would post them to the thread pool).</summary>
    private sealed class RecordingProgress : IProgress<InstallProgress>
    {
        public List<InstallProgress> Reports { get; } = [];

        public void Report(InstallProgress value) => Reports.Add(value);
    }
}
