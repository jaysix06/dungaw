using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dungaw.Store;

/// The JSON Dungaw keeps and passes to pages, worked out when the app is built
/// rather than as it runs, so the app can be compiled ahead of time. The files
/// come out as they always have: camelCase names and enum values, nulls left
/// out, indented (StoreJsonTests holds it to that).
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(CamelCaseEnum<Theme>), typeof(CamelCaseEnum<WallKind>),
                  typeof(CamelCaseEnum<SiteDecision>), typeof(CamelCaseEnum<SiteBackground>),
                  typeof(CamelCaseEnum<Wall.Effect>)])]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(SessionState))]
[JsonSerializable(typeof(List<Visit>))]
[JsonSerializable(typeof(Dictionary<string, List<HiddenEntry>>))]
[JsonSerializable(typeof(List<Bookmark>))]
[JsonSerializable(typeof(Dictionary<string, SitePrefs>))]
[JsonSerializable(typeof(ReaderPrefs))]
[JsonSerializable(typeof(Transfers.ResumeState))]
public partial class StoreJson : JsonSerializerContext;

/// Values written into pages' scripts, and read back from them: compact, with
/// the serializer's defaults, as before.
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(double[]))]
[JsonSerializable(typeof(Dictionary<string, List<string[]>>))]
public partial class ScriptJson : JsonSerializerContext;

/// An enum written by name in camelCase ("dark", not 2), as the files always had it.
public sealed class CamelCaseEnum<T>() : JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase)
    where T : struct, Enum;

/// Text as a JavaScript string literal, for scripts Dungaw writes into pages.
public static class JsText
{
    public static string Of(string? text) => JsonSerializer.Serialize(text ?? "", ScriptJson.Default.String);
    public static string Of(string[] texts) => JsonSerializer.Serialize(texts, ScriptJson.Default.StringArray);
}
