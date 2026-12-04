using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ScrollKeeper.Tests.Build;

/// <summary>
/// Guards against build warnings coming back (deprecated action runtimes, the AVLN3001 XAML warning) and against
/// workflows that depend on several scarce macOS runners, which leaves runs stuck in GitHub's queue until they fail.
/// </summary>
public sealed partial class BuildConfigurationTests
{
    /// <summary>First major version of each action that runs on Node 24 (older majors run on deprecated Node 20).</summary>
    private static readonly Dictionary<string, int> MinimumNode24Major = new(StringComparer.OrdinalIgnoreCase)
    {
        ["actions/checkout"] = 5,
        ["actions/setup-dotnet"] = 5,
        ["actions/upload-artifact"] = 6,
        ["actions/download-artifact"] = 7,
        ["softprops/action-gh-release"] = 3,
        ["nuget/setup-nuget"] = 3,
    };

    [GeneratedRegex(@"uses:\s*(?<action>[\w.-]+/[\w.-]+)@v(?<major>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex UsesRegex();

    [GeneratedRegex(@"\bmacos-[\w.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex MacOsRunnerRegex();

    [GeneratedRegex(@"^  (?<name>[\w-]+):[ \t]*\r?$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobHeaderRegex();

    [GeneratedRegex(@"^jobs:[ \t]*\r?$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobsBlockRegex();

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", ".."));

    public static TheoryData<string> Workflows()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), ".github", "workflows"), "*.yml"))
            data.Add(Path.GetFileName(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Workflow_UsesNode24ActionVersions(string workflow)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", workflow));

        var outdated = UsesRegex().Matches(text)
            .Where(m => MinimumNode24Major.TryGetValue(m.Groups["action"].Value, out var min)
                        && int.Parse(m.Groups["major"].Value) < min)
            .Select(m => m.Value)
            .ToList();

        Assert.Empty(outdated);
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Workflow_UsesASingleMacOsRunner(string workflow)
    {
        var code = WithoutComments(ReadWorkflow(workflow));

        // Only runner declarations count (artifact names such as test-results-macos-latest are not runners).
        var runnerLines = code.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("runs-on:", StringComparison.Ordinal) || line.StartsWith("os:", StringComparison.Ordinal));
        var macOsRunners = runnerLines.SelectMany(line => MacOsRunnerRegex().Matches(line)).Select(m => m.Value).ToList();
        Assert.True(macOsRunners.Count <= 1, $"{workflow} asks for macOS runners {macOsRunners.Count} times: {string.Join(", ", macOsRunners)}");

        // A job pinned to macOS must not fan out into a matrix: every matrix entry would be another macOS runner.
        foreach (var (name, job) in Jobs(code).Where(j => j.Value.Contains("runs-on: macos-", StringComparison.Ordinal)))
            Assert.False(job.Contains("strategy:", StringComparison.Ordinal), $"macOS job '{name}' in {workflow} uses a matrix.");
    }

    [Theory]
    [MemberData(nameof(Workflows))]
    public void Workflow_EveryJobHasATimeout(string workflow)
    {
        var jobs = Jobs(WithoutComments(ReadWorkflow(workflow)));

        Assert.NotEmpty(jobs);
        Assert.All(jobs, job => Assert.Contains("timeout-minutes:", job.Value));
    }

    [Fact]
    public void ReleaseWorkflow_TestsOnMacOsBeforeBuildingTheAppBundles()
    {
        var jobs = Jobs(WithoutComments(ReadWorkflow("release-installer.yml")));

        var macOs = jobs["build-macos"];
        AssertRunsBefore(macOs, "dotnet test", "dotnet publish");
        AssertRunsBefore(macOs, "dotnet test", "installer/macos/package-app.sh");
        Assert.Contains("osx-arm64", macOs);
        Assert.Contains("osx-x64", macOs);

        // Nothing is published unless the Windows/Linux tests and the macOS tests (inside build-macos) passed.
        Assert.Contains("needs: test", jobs["build-linux"]);
        Assert.Contains("needs: test", macOs);
        Assert.Matches(@"needs:\s*\[[^\]]*\bbuild-linux\b[^\]]*\bbuild-macos\b[^\]]*\]", jobs["build-installer"]);
    }

    [Fact]
    public void BuildWorkflow_TestsBeforeBuildingOnEveryPlatform()
    {
        var jobs = Jobs(WithoutComments(ReadWorkflow("build.yml")));

        var build = Assert.Single(jobs).Value;
        AssertRunsBefore(build, "dotnet test", "dotnet build");
        Assert.Contains("fail-fast: true", build);
        foreach (var os in new[] { "windows-latest", "ubuntu-latest", "macos-latest" })
            Assert.Contains(os, build);
    }

    [Fact]
    public void AppProject_SuppressesRuntimeLoaderWarningForDiConstructedWindows()
    {
        var project = File.ReadAllText(Path.Combine(RepositoryRoot(), "ScrollKeeper", "ScrollKeeper", "ScrollKeeper.csproj"));

        Assert.Matches(@"<NoWarn>[^<]*\bAVLN3001\b[^<]*</NoWarn>", project);
    }

    private static string ReadWorkflow(string workflow) =>
        File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", workflow));

    /// <summary>Drops whole-line YAML comments, so prose about macOS or timeouts never counts as configuration.</summary>
    private static string WithoutComments(string yaml) =>
        string.Join('\n', yaml.Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

    /// <summary>Splits the <c>jobs:</c> block into job name -> job text (two-space-indented keys under it).</summary>
    private static Dictionary<string, string> Jobs(string yaml)
    {
        var jobsStart = JobsBlockRegex().Match(yaml);
        Assert.True(jobsStart.Success, "The workflow has no jobs block.");

        var block = yaml[(jobsStart.Index + jobsStart.Length)..];
        var headers = JobHeaderRegex().Matches(block);
        var jobs = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < headers.Count; i++)
        {
            var end = i + 1 < headers.Count ? headers[i + 1].Index : block.Length;
            jobs[headers[i].Groups["name"].Value] = block[headers[i].Index..end];
        }

        return jobs;
    }

    private static void AssertRunsBefore(string job, string first, string then)
    {
        var firstAt = job.IndexOf(first, StringComparison.Ordinal);
        var thenAt = job.IndexOf(then, StringComparison.Ordinal);
        Assert.True(firstAt >= 0, $"'{first}' is missing.");
        Assert.True(thenAt >= 0, $"'{then}' is missing.");
        Assert.True(firstAt < thenAt, $"'{first}' must run before '{then}'.");
    }
}
