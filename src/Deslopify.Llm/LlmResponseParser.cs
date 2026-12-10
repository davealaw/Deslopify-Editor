using System.Text.Json;

namespace Deslopify.Llm;

/// <summary>
/// Reads the {verdict, reasoning, rewrites[]} contract out of whatever a model actually
/// returned. Small local models routinely wrap JSON in markdown fences, chat about it
/// first, leave a trailing comma, or hand back a one-element array — all of that is
/// tolerated. Anything genuinely unreadable raises <see cref="LlmResponseFormatException"/>
/// so the UI can show the raw text; it is never silently turned into an empty result.
/// </summary>
public static class LlmResponseParser
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static LlmResult Parse(string raw, string providerName, string model)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new LlmResponseFormatException("The model returned an empty response.", raw ?? string.Empty);

        var candidate = ExtractJson(raw)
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

        using (document)
        {
            var root = document.RootElement;

            // Some models wrap the object in a single-element array.
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0)
                    throw new LlmResponseFormatException("The model returned an empty JSON array.", raw);
                root = root[0];
            }

            if (root.ValueKind != JsonValueKind.Object)
                throw new LlmResponseFormatException(
                    $"Expected a JSON object, got {root.ValueKind}.", raw);

            var verdict = ReadVerdict(root);
            var reasoning = ReadString(root, "reasoning", "reason", "explanation", "analysis") ?? string.Empty;
            var rewrites = ReadRewrites(root);

            if (verdict == Verdict.Unknown && reasoning.Length == 0 && rewrites.Count == 0)
            {
                throw new LlmResponseFormatException(
                    "The model's JSON contained none of verdict, reasoning, or rewrites.", raw);
            }

            return new LlmResult(verdict, reasoning, rewrites, providerName, model, raw);
        }
    }

    /// <summary>
    /// Finds the first balanced JSON object or array, skipping any prose or markdown fence
    /// around it. String literals and escapes are respected so braces inside text don't
    /// terminate the scan early.
    /// </summary>
    internal static string? ExtractJson(string raw)
    {
        var text = StripCodeFences(raw);

        for (var start = 0; start < text.Length; start++)
        {
            var opening = text[start];
            if (opening is not ('{' or '['))
                continue;

            var closing = opening == '{' ? '}' : ']';
            var depth = 0;
            var inString = false;
            var escaped = false;

            for (var i = start; i < text.Length; i++)
            {
                var c = text[i];

                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (inString)
                {
                    if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }

                if (c == opening) depth++;
                else if (c == closing && --depth == 0)
                    return text[start..(i + 1)];
            }
            // Unbalanced from here (truncated output); try the next opening brace.
        }

        return null;
    }

    private static string StripCodeFences(string text)
    {
        var fence = text.IndexOf("```", StringComparison.Ordinal);
        if (fence < 0)
            return text;

        // Drop the opening fence plus any language tag on that line.
        var afterFence = text.IndexOf('\n', fence);
        if (afterFence < 0)
            return text;

        var body = text[(afterFence + 1)..];
        var closing = body.IndexOf("```", StringComparison.Ordinal);
        return closing >= 0 ? body[..closing] : body;
    }

    private static Verdict ReadVerdict(JsonElement root)
    {
        var value = ReadString(root, "verdict", "judgement", "judgment", "result");
        if (value is null)
            return Verdict.Unknown;

        var normalized = new string(value.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return normalized switch
        {
            "problem" or "issue" or "yes" or "slop" or "flag" => Verdict.Problem,
            "borderline" or "maybe" or "unclear" or "mixed" => Verdict.Borderline,
            "falsepositive" or "fine" or "no" or "ok" or "okay" or "acceptable" => Verdict.FalsePositive,
            _ => Verdict.Unknown,
        };
    }

    private static IReadOnlyList<string> ReadRewrites(JsonElement root)
    {
        if (!TryGetProperty(root, out var array, "rewrites", "suggestions", "alternatives", "options"))
            return [];

        // A model that returns a single string instead of an array.
        if (array.ValueKind == JsonValueKind.String)
        {
            var single = array.GetString();
            return string.IsNullOrWhiteSpace(single) ? [] : [single.Trim()];
        }

        if (array.ValueKind != JsonValueKind.Array)
            return [];

        var rewrites = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            var text = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString(),
                // Some models emit [{ "text": "..." }] or [{ "rewrite": "..." }].
                JsonValueKind.Object => ReadString(item, "text", "rewrite", "suggestion", "content", "value"),
                _ => null,
            };

            if (!string.IsNullOrWhiteSpace(text))
                rewrites.Add(text.Trim());
        }
        return rewrites;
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
