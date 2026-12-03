using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ScrollKeeper.Tests.Build;

/// <summary>Guards against build warnings coming back: deprecated action runtimes and the AVLN3001 XAML warning.</summary>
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

    [Fact]
    public void AppProject_SuppressesRuntimeLoaderWarningForDiConstructedWindows()
    {
        var project = File.ReadAllText(Path.Combine(RepositoryRoot(), "ScrollKeeper", "ScrollKeeper", "ScrollKeeper.csproj"));

        Assert.Matches(@"<NoWarn>[^<]*\bAVLN3001\b[^<]*</NoWarn>", project);
    }
}
