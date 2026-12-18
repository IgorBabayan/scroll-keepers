using System.Text.Json.Serialization;
using ScrollKeeper.Services.Addons;
using ScrollKeeper.Services.Settings;

namespace ScrollKeeper.Services.Serialization;

/// <summary>
/// Source-generated JSON metadata of the files ScrollKeeper keeps itself (<c>settings.json</c>,
/// <c>installed.json</c>). The serializer never falls back to reflection, which Native AOT does not support:
/// every type written to or read from disk must be listed here.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, InstallRecord>>), TypeInfoPropertyName = "InstallRecordsByFolder")]
internal sealed partial class StorageJsonContext : JsonSerializerContext;
