using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ScrollKeeper.Services.Addons;

/// <summary>
/// The <c>## Key: Value</c> header of an addon manifest (<c>Folder\Folder.addon</c> or <c>Folder\Folder.txt</c>).
/// </summary>
public sealed partial record AddonManifest(
    string Title,
    string Author,
    string Version,
    int AddOnVersion,
    bool IsLibrary,
    string Description,
    IReadOnlyList<AddonDependency> DependsOn,
    IReadOnlyList<AddonDependency> OptionalDependsOn,
    IReadOnlyList<string> SavedVariables)
{
    /// <summary>Manifest files are small; stop reading suspiciously large ones.</summary>
    private const int MaxLines = 400;

    /// <summary>Value equality, list members included (records compare lists by reference).</summary>
    public bool Equals(AddonManifest? other) =>
        ReferenceEquals(this, other)
        || (other is not null
            && Title == other.Title
            && Author == other.Author
            && Version == other.Version
            && AddOnVersion == other.AddOnVersion
            && IsLibrary == other.IsLibrary
            && Description == other.Description
            && DependsOn.SequenceEqual(other.DependsOn)
            && OptionalDependsOn.SequenceEqual(other.OptionalDependsOn)
            && SavedVariables.SequenceEqual(other.SavedVariables, StringComparer.Ordinal));

    public override int GetHashCode() => HashCode.Combine(Title, Author, Version, AddOnVersion, IsLibrary);

    public static AddonManifest Parse(IEnumerable<string> lines, string fallbackTitle)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dependsOn = new List<AddonDependency>();
        var optionalDependsOn = new List<AddonDependency>();
        var savedVariables = new List<string>();

        foreach (var raw in lines.Take(MaxLines))
        {
            var line = raw.Trim();
            if (!line.StartsWith("##", StringComparison.Ordinal))
                continue;

            var separator = line.IndexOf(':');
            if (separator < 0)
                continue;

            var key = line[2..separator].Trim();
            var value = line[(separator + 1)..].Trim();

            // Unlike other headers, the game reads every dependency line, not only the first.
            // PC* lines apply to the PC client (ScrollKeeper's platform), Console* lines only to consoles.
            if (key.Equals("DependsOn", StringComparison.OrdinalIgnoreCase)
                || key.Equals("PCDependsOn", StringComparison.OrdinalIgnoreCase))
            {
                AddonDependency.ParseList(value, dependsOn);
                continue;
            }

            if (key.Equals("OptionalDependsOn", StringComparison.OrdinalIgnoreCase)
                || key.Equals("PCOptionalDependsOn", StringComparison.OrdinalIgnoreCase))
            {
                AddonDependency.ParseList(value, optionalDependsOn);
                continue;
            }

            // Names of the global tables the game saves to SavedVariables\<Folder>.lua (space separated).
            if (key.Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)
                || key.Equals("PCSavedVariables", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var name in value.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!savedVariables.Contains(name, StringComparer.Ordinal))
                        savedVariables.Add(name);
                }

                continue;
            }

            if (key.StartsWith("Console", StringComparison.OrdinalIgnoreCase)
                && (key.EndsWith("DependsOn", StringComparison.OrdinalIgnoreCase)
                    || key.EndsWith("SavedVariables", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // The first occurrence wins, like in the game.
            if (key.Length > 0)
                headers.TryAdd(key, value);
        }

        var title = StripFormatting(headers.GetValueOrDefault("Title"));
        int.TryParse(headers.GetValueOrDefault("AddOnVersion"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var addOnVersion);

        return new AddonManifest(
            string.IsNullOrWhiteSpace(title) ? fallbackTitle : title,
            StripFormatting(headers.GetValueOrDefault("Author")),
            StripFormatting(headers.GetValueOrDefault("Version")),
            addOnVersion,
            string.Equals(headers.GetValueOrDefault("IsLibrary"), "true", StringComparison.OrdinalIgnoreCase),
            StripFormatting(headers.GetValueOrDefault("Description")),
            dependsOn,
            optionalDependsOn,
            savedVariables);
    }

    /// <summary>Entries kept by <see cref="TryRead"/>; the cache is emptied once it grows past this.</summary>
    private const int MaxCachedManifests = 4096;

    /// <summary>Manifest file path → parsed manifest, valid while the file keeps its size and modification time.</summary>
    private static readonly ConcurrentDictionary<string, CachedManifest> Cache = new(StringComparer.Ordinal);

    private sealed record CachedManifest(DateTime LastWriteTimeUtc, long Length, AddonManifest Manifest);

    /// <summary>Reads the manifest of an addon folder, or returns <c>null</c> if the folder is not an addon.</summary>
    /// <remarks>
    /// Every rescan of AddOns and every dependency check reads hundreds of manifests (bundled libraries included).
    /// Parsed manifests are kept while their file is unchanged (same size and modification time), so a rescan
    /// only checks the files instead of reading and parsing them again; an unchanged manifest is also the same
    /// instance, which makes comparing scans cheap.
    /// </remarks>
    public static AddonManifest? TryRead(string folderPath)
    {
        var name = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        // Since Update 41 the game prefers .addon over .txt when both exist.
        foreach (var extension in (string[])[".addon", ".txt"])
        {
            var path = Path.Combine(folderPath, name + extension);

            try
            {
                var file = new FileInfo(path);
                if (!file.Exists)
                    continue;

                var lastWrite = file.LastWriteTimeUtc;
                var length = file.Length;
                if (Cache.TryGetValue(path, out var cached) && cached.LastWriteTimeUtc == lastWrite && cached.Length == length)
                    return cached.Manifest;

                var manifest = Parse(File.ReadLines(path), name);
                if (Cache.Count >= MaxCachedManifests)
                    Cache.Clear();
                Cache[path] = new CachedManifest(lastWrite, length, manifest);
                return manifest;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Cache.TryRemove(path, out _);
                return null;
            }
        }

        return null;
    }

    /// <summary>Removes ESO markup from manifest values: <c>|cRRGGBB</c> / <c>|r</c> colors and <c>|t...|t</c> textures.</summary>
    public static string StripFormatting(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var text = TextureRegex().Replace(value, string.Empty);
        text = ColorRegex().Replace(text, string.Empty);
        return WhitespaceRegex().Replace(text, " ").Trim();
    }

    [GeneratedRegex(@"\|t[^|]*\|t", RegexOptions.IgnoreCase)]
    private static partial Regex TextureRegex();

    [GeneratedRegex(@"\|c[0-9a-fA-F]{6}|\|r", RegexOptions.IgnoreCase)]
    private static partial Regex ColorRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
