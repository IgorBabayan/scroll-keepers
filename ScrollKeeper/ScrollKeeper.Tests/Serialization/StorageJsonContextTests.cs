using System.Text.Json;
using ScrollKeeper.Services.Addons;
using ScrollKeeper.Services.Serialization;
using ScrollKeeper.Services.Settings;

namespace ScrollKeeper.Tests.Serialization;

/// <summary>
/// The published app is compiled ahead of time and has no reflection-based JSON: <see cref="StorageJsonContext"/>
/// is the only way settings.json and installed.json are read and written. These tests pin the file format, so
/// files written by earlier (reflection-based) versions keep loading.
/// </summary>
public sealed class StorageJsonContextTests
{
    [Fact]
    public void AppSettings_MissingProperties_KeepTheirDefaults()
    {
        // A settings file written before a setting existed must not turn that setting off or zero it.
        var settings = JsonSerializer.Deserialize("{}", StorageJsonContext.Default.AppSettings);

        Assert.Equal(new AppSettings(), settings);
        Assert.True(settings!.AutoUpdate);
        Assert.Equal(5, settings.RestartDelaySeconds);
        Assert.Null(settings.AddonsFolderPath);
    }

    [Fact]
    public void AppSettings_PartialFile_OverridesOnlyWhatItContains()
    {
        var settings = JsonSerializer.Deserialize(
            """{ "AddonsFolderPath": "/games/eso/AddOns" }""", StorageJsonContext.Default.AppSettings);

        Assert.Equal(new AppSettings { AddonsFolderPath = "/games/eso/AddOns" }, settings);
    }

    [Fact]
    public void AppSettings_ReadsAFileWrittenByEarlierVersions()
    {
        const string json = """
            {
              "AddonsFolderPath": "C:\\Users\\me\\Documents\\Elder Scrolls Online\\live\\AddOns",
              "AutoUpdate": false,
              "RestartDelaySeconds": 30
            }
            """;

        var settings = JsonSerializer.Deserialize(json, StorageJsonContext.Default.AppSettings);

        Assert.Equal(
            new AppSettings
            {
                AddonsFolderPath = @"C:\Users\me\Documents\Elder Scrolls Online\live\AddOns",
                AutoUpdate = false,
                RestartDelaySeconds = 30
            },
            settings);
    }

    [Fact]
    public void AppSettings_IsWrittenIndentedWithTheSamePropertyNames()
    {
        var json = JsonSerializer.Serialize(
            new AppSettings { AddonsFolderPath = "/a", AutoUpdate = false, RestartDelaySeconds = 7 },
            StorageJsonContext.Default.AppSettings);

        Assert.Equal(
            """
            {
              "AddonsFolderPath": "/a",
              "AutoUpdate": false,
              "RestartDelaySeconds": 7
            }
            """.ReplaceLineEndings(),
            json.ReplaceLineEndings());
    }

    [Fact]
    public void AppSettings_RoundTrips()
    {
        var settings = new AppSettings { AddonsFolderPath = "/x/AddOns", AutoUpdate = false, RestartDelaySeconds = 120 };

        var json = JsonSerializer.Serialize(settings, StorageJsonContext.Default.AppSettings);

        Assert.Equal(settings, JsonSerializer.Deserialize(json, StorageJsonContext.Default.AppSettings));
    }

    [Fact]
    public void InstallRecords_ReadAFileWrittenByEarlierVersions()
    {
        // The second record predates IsDependency.
        const string json = """
            {
              "/games/eso/AddOns": {
                "7": {
                  "AddonId": "7",
                  "Version": "2.1",
                  "Directories": [ "LibAddonMenu-2.0" ],
                  "InstalledAt": "2025-03-04T05:06:07+02:00",
                  "IsDependency": true
                },
                "9": {
                  "AddonId": "9",
                  "Version": "1.0",
                  "Directories": [ "Main", "Extra" ],
                  "InstalledAt": "1970-01-01T00:00:00+00:00"
                }
              }
            }
            """;

        var data = JsonSerializer.Deserialize(json, StorageJsonContext.Default.InstallRecordsByFolder);

        var records = Assert.Single(data!).Value;
        Assert.Equal("/games/eso/AddOns", data!.Keys.Single());

        var library = records["7"];
        Assert.Equal("2.1", library.Version);
        Assert.Equal(["LibAddonMenu-2.0"], library.Directories);
        Assert.Equal(new DateTimeOffset(2025, 3, 4, 5, 6, 7, TimeSpan.FromHours(2)), library.InstalledAt);
        Assert.True(library.IsDependency);

        var addon = records["9"];
        Assert.Equal(["Main", "Extra"], addon.Directories);
        Assert.Equal(DateTimeOffset.UnixEpoch, addon.InstalledAt);
        Assert.False(addon.IsDependency);
    }

    [Fact]
    public void InstallRecords_RoundTripIndented()
    {
        var data = new Dictionary<string, Dictionary<string, InstallRecord>>
        {
            ["/a"] = new() { ["1"] = new InstallRecord("1", "3.2", ["One"], DateTimeOffset.UnixEpoch, IsDependency: true) }
        };

        var json = JsonSerializer.Serialize(data, StorageJsonContext.Default.InstallRecordsByFolder);
        var loaded = JsonSerializer.Deserialize(json, StorageJsonContext.Default.InstallRecordsByFolder);

        Assert.Contains(Environment.NewLine + "  \"/a\": {", json);
        var record = Assert.Single(Assert.Single(loaded!).Value).Value;
        Assert.Equal("1", record.AddonId);
        Assert.Equal("3.2", record.Version);
        Assert.Equal(["One"], record.Directories);
        Assert.Equal(DateTimeOffset.UnixEpoch, record.InstalledAt);
        Assert.True(record.IsDependency);
    }
}
