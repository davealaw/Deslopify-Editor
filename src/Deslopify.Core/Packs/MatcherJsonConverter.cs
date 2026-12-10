using System.Text.Json;
using System.Text.Json.Serialization;
using Deslopify.Core.Models;

namespace Deslopify.Core.Packs;

/// <summary>Polymorphic (de)serialization of <see cref="Matcher"/> discriminated on the "type" property.</summary>
public sealed class MatcherJsonConverter : JsonConverter<Matcher>
{
    public override Matcher Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        if (!root.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            throw new JsonException("Matcher is missing the required string property 'type'.");

        return typeProp.GetString() switch
        {
            "regex" => new RegexMatcher(
                Patterns: ReadStringList(root, "patterns"),
                IgnoreCase: ReadBool(root, "ignoreCase", defaultValue: true)),
            "lexicon" => new LexiconMatcher(
                Entries: ReadStringList(root, "entries"),
                Inflections: ReadBool(root, "inflections", defaultValue: false)),
            "structural" => new StructuralMatcher(
                AnalyzerId: ReadString(root, "analyzerId"),
                Parameters: ReadParameters(root)),
            var t => throw new JsonException($"Unknown matcher type '{t}'. Expected 'regex', 'lexicon', or 'structural'."),
        };
    }

    public override void Write(Utf8JsonWriter writer, Matcher value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        switch (value)
        {
            case RegexMatcher r:
                writer.WriteString("type", "regex");
                WriteStringList(writer, "patterns", r.Patterns);
                writer.WriteBoolean("ignoreCase", r.IgnoreCase);
                break;
            case LexiconMatcher l:
                writer.WriteString("type", "lexicon");
                WriteStringList(writer, "entries", l.Entries);
                writer.WriteBoolean("inflections", l.Inflections);
                break;
            case StructuralMatcher s:
                writer.WriteString("type", "structural");
                writer.WriteString("analyzerId", s.AnalyzerId);
                writer.WriteStartObject("parameters");
                foreach (var (key, val) in s.Parameters)
                    writer.WriteNumber(key, val);
                writer.WriteEndObject();
                break;
            default:
                throw new JsonException($"Unsupported matcher type '{value.GetType().Name}'.");
        }
        writer.WriteEndObject();
    }

    private static IReadOnlyList<string> ReadStringList(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
            throw new JsonException($"Matcher is missing the required array property '{name}'.");
        var list = new List<string>(prop.GetArrayLength());
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new JsonException($"'{name}' must contain only strings.");
            list.Add(item.GetString()!);
        }
        if (list.Count == 0)
            throw new JsonException($"'{name}' must not be empty.");
        return list;
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()!
            : throw new JsonException($"Matcher is missing the required string property '{name}'.");

    private static bool ReadBool(JsonElement root, string name, bool defaultValue) =>
        root.TryGetProperty(name, out var prop) ? prop.GetBoolean() : defaultValue;

    private static IReadOnlyDictionary<string, double> ReadParameters(JsonElement root)
    {
        var result = new Dictionary<string, double>();
        if (root.TryGetProperty("parameters", out var prop))
        {
            if (prop.ValueKind != JsonValueKind.Object)
                throw new JsonException("'parameters' must be an object of numeric values.");
            foreach (var item in prop.EnumerateObject())
            {
                if (item.Value.ValueKind != JsonValueKind.Number)
                    throw new JsonException($"Parameter '{item.Name}' must be a number.");
                result[item.Name] = item.Value.GetDouble();
            }
        }
        return result;
    }

    private static void WriteStringList(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
    {
        writer.WriteStartArray(name);
        foreach (var v in values)
            writer.WriteStringValue(v);
        writer.WriteEndArray();
    }
}
