using System.Text.Json;
using System.Text.Json.Serialization;

namespace Deslopify.Core.Packs;

/// <summary>Shared serializer options for rule pack JSON (camelCase, camelCase enums, matcher polymorphism).</summary>
public static class RulePackJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new MatcherJsonConverter());
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
}
