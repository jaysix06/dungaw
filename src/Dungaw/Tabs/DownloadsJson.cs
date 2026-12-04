using System.Text.Json.Serialization;
using Dungaw.Store;

namespace Dungaw.Tabs;

/// downloads.json, written the same way as the other files (StoreJson).
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(CamelCaseEnum<DownloadState>)])]
[JsonSerializable(typeof(List<DownloadRecord>))]
partial class DownloadsJson : JsonSerializerContext;
