using System.Text.Json;
using Deslopify.Core.Models;

namespace Deslopify.Llm;

/// <summary>
/// Reads the chapter-review contract out of whatever a model actually returned, on the same
/// terms as <see cref="LlmResponseParser"/>: fences, prose around the JSON, trailing commas,
/// array wrappers, aliased keys and object-keyed-by-item-id are all tolerated, and anything
/// genuinely unreadable raises <see cref="LlmResponseFormatException"/> carrying the raw text
/// rather than becoming a silent empty report.
///
/// One deliberate distinction: an explicit empty observations array is a legitimate answer —
/// the model read the chapter and had nothing to raise — and parses to a report with no
/// observations. Elements that are present but yield no text are a parse failure, not silence.
/// </summary>
public static class DiscourseResponseParser
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly string[] ContainerNames =
        ["observations", "items", "findings", "report", "results", "checklist", "answers"];

    private static readonly string[] IdNames = ["itemId", "id", "item", "checklistItem"];

    private static readonly string[] TextNames =
        ["observation", "text", "note", "answer", "comment", "response", "summary", "notes"];

    private static readonly string[] CitationNames =
        ["citations", "citation", "quotes", "quote", "passages", "passage", "evidence", "examples"];

    private static readonly string[] CitationTextNames =
        ["text", "quote", "passage", "excerpt", "citation", "content", "value"];

    public static DiscourseReport Parse(
        string raw,
        IReadOnlyList<DiscourseItem> items,
        string providerName,
        string model)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (string.IsNullOrWhiteSpace(raw))
            throw new LlmResponseFormatException("The model returned an empty response.", raw ?? string.Empty);

        var candidate = LlmResponseParser.ExtractJson(raw)
            ?? throw new LlmResponseFormatException(
                "No JSON object was found in the model's response.", raw);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(candidate, Options);
        }
        catch (JsonException ex)
        {
            throw new LlmResponseFormatException(
                $"The model's response was not valid JSON: {ex.Message}", raw);
        }

        var names = items.ToDictionary(i => i.Id, i => i.Name, StringComparer.OrdinalIgnoreCase);

        using (document)
        {
            var observations = ReadObservations(document.RootElement, names, raw);
            return new DiscourseReport(observations, providerName, model, raw);
        }
    }

    private static IReadOnlyList<DiscourseObservation> ReadObservations(
        JsonElement root, Dictionary<string, string> names, string raw)
    {
        // A bare array of observations, or the whole reply wrapped in one.
        if (root.ValueKind == JsonValueKind.Array)
            return FromArray(root, names, raw);

        if (root.ValueKind != JsonValueKind.Object)
            throw new LlmResponseFormatException(
                $"Expected a JSON object or array, got {root.ValueKind}.", raw);

        if (TryGetProperty(root, out var container, ContainerNames))
        {
            return container.ValueKind switch
            {
                JsonValueKind.Array => FromArray(container, names, raw),
                JsonValueKind.Object => FromKeyedObject(container, names, raw),
                _ => throw new LlmResponseFormatException(
                    $"The model's \"observations\" was {container.ValueKind}, not a list.", raw),
            };
        }

        // Some models answer with one object per checklist item, keyed by the item id.
        if (root.EnumerateObject().Any(p => names.ContainsKey(p.Name)))
            return FromKeyedObject(root, names, raw);

        // A single observation returned unwrapped.
        if (ReadOne(root, names, fallbackId: null) is { } single)
            return [single];

        throw new LlmResponseFormatException(
            "The model's JSON contained no observations.", raw);
    }

    private static IReadOnlyList<DiscourseObservation> FromArray(
        JsonElement array, Dictionary<string, string> names, string raw)
    {
        var observations = new List<DiscourseObservation>();
        var elements = 0;

        foreach (var element in array.EnumerateArray())
        {
            elements++;
            if (ReadOne(element, names, fallbackId: null) is { } observation)
                observations.Add(observation);
        }

        // Zero elements is an answer: "nothing to raise". Elements that yielded nothing are a
        // response we failed to read, and saying nothing about it would hide that.
        if (elements > 0 && observations.Count == 0)
        {
            throw new LlmResponseFormatException(
                $"The model returned {elements} observation(s) that could not be read.", raw);
        }

        return observations;
    }

    private static IReadOnlyList<DiscourseObservation> FromKeyedObject(
        JsonElement element, Dictionary<string, string> names, string raw)
    {
        var observations = new List<DiscourseObservation>();
        var properties = 0;

        foreach (var property in element.EnumerateObject())
        {
            properties++;
            if (ReadOne(property.Value, names, fallbackId: property.Name) is { } observation)
                observations.Add(observation);
        }

        if (properties > 0 && observations.Count == 0)
        {
            throw new LlmResponseFormatException(
                $"The model returned {properties} checklist answer(s) that could not be read.", raw);
        }

        return observations;
    }

    /// <summary>
    /// Reads one observation. Returns null when the element carries no usable text — the
    /// caller decides whether that is silence or a failure, since only it knows how many
    /// siblings there were.
    /// </summary>
    private static DiscourseObservation? ReadOne(
        JsonElement element, Dictionary<string, string> names, string? fallbackId)
    {
        string? id;
        string? text;
        IReadOnlyList<string> citations;

        if (element.ValueKind == JsonValueKind.String)
        {
            // { "disc.plot-tidiness": "the answer" }
            id = fallbackId;
            text = element.GetString();
            citations = [];
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            id = ReadString(element, IdNames) ?? fallbackId;
            text = ReadString(element, TextNames);
            citations = ReadCitations(element);

            // An entry with quotations but no prose is still worth showing.
            if (string.IsNullOrWhiteSpace(text) && citations.Count > 0)
                text = string.Empty;
        }
        else
        {
            return null;
        }

        if (text is null || (text.Length == 0 && citations.Count == 0))
            return null;

        id = string.IsNullOrWhiteSpace(id) ? "(unattributed)" : id.Trim();
        var known = names.TryGetValue(id, out var name);

        return new DiscourseObservation(id, known ? name! : id, text.Trim(), citations, known);
    }

    private static IReadOnlyList<string> ReadCitations(JsonElement element)
    {
        if (!TryGetProperty(element, out var value, CitationNames))
            return [];

        if (value.ValueKind == JsonValueKind.String)
        {
            var single = value.GetString();
            return string.IsNullOrWhiteSpace(single) ? [] : [single.Trim()];
        }

        if (value.ValueKind != JsonValueKind.Array)
            return [];

        var citations = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            var text = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString(),
                JsonValueKind.Object => ReadString(item, CitationTextNames),
                _ => null,
            };

            if (!string.IsNullOrWhiteSpace(text))
                citations.Add(text.Trim());
        }
        return citations;
    }

    private static string? ReadString(JsonElement element, params string[] names) =>
        TryGetProperty(element, out var property, names) && property.ValueKind == JsonValueKind.String
            ? property.GetString()?.Trim()
            : null;

    /// <summary>Property lookup that tolerates the casing models actually produce.</summary>
    private static bool TryGetProperty(JsonElement element, out JsonElement value, params string[] names)
    {
        foreach (var name in names)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }
}
