using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Deslopify.Core.Models;
using Deslopify.Core.Structural;
using Json.Schema;

namespace Deslopify.Core.Packs;

/// <summary>
/// Loads rule packs: JSON Schema validation first (pointer-based errors), then strict
/// deserialization, then post-validation of what the schema cannot express.
/// </summary>
public static class RulePackLoader
{
    /// <summary>
    /// Match timeout applied when test-compiling patterns and at analysis time. Generous on
    /// purpose: it exists to stop catastrophic backtracking, not to enforce the performance
    /// budget — a tight value trips under CPU contention and silently drops findings.
    /// </summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static readonly Lazy<JsonSchema> Schema = new(LoadSchema);

    public static RulePack LoadEmbedded(string packId)
    {
        var assembly = typeof(RulePackLoader).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith($".{packId}.json", StringComparison.Ordinal)
                                 && !n.EndsWith(".schema.json", StringComparison.Ordinal))
            ?? throw new FileNotFoundException($"No embedded rule pack '{packId}'.");
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return LoadFromJson(reader.ReadToEnd(), $"embedded:{packId}");
    }

    public static RulePack LoadFromFile(string path) =>
        LoadFromJson(File.ReadAllText(path), path);

    public static RulePack LoadFromJson(string json, string source = "<memory>")
    {
        using var document = ParseDocument(json, source);

        var evaluation = Schema.Value.Evaluate(document.RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!evaluation.IsValid)
        {
            var errors = (evaluation.Details ?? [])
                .Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))
                .Distinct()
                .ToList();
            if (errors.Count == 0)
                errors.Add("Failed JSON Schema validation (no detail available).");
            throw new PackValidationException(source, errors);
        }

        RulePack pack;
        try
        {
            pack = JsonSerializer.Deserialize<RulePack>(json, RulePackJson.Options)
                ?? throw new PackValidationException(source, ["Pack deserialized to null."]);
        }
        catch (JsonException ex)
        {
            throw new PackValidationException(source, [$"Deserialization failed: {ex.Message}"]);
        }

        var postErrors = PostValidate(pack);
        if (postErrors.Count > 0)
            throw new PackValidationException(source, postErrors);

        return pack;
    }

    private static JsonDocument ParseDocument(string json, string source)
    {
        try
        {
            return JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException ex)
        {
            throw new PackValidationException(source, [$"Not valid JSON: {ex.Message}"]);
        }
    }

    private static List<string> PostValidate(RulePack pack)
    {
        var errors = new List<string>();

        var duplicates = pack.Rules.GroupBy(r => r.Id).Where(g => g.Count() > 1).Select(g => g.Key);
        errors.AddRange(duplicates.Select(id => $"Duplicate rule id '{id}'."));

        foreach (var rule in pack.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Doc.WhenItsFine))
                errors.Add($"{rule.Id}: doc.whenItsFine must not be blank.");

            switch (rule.Matcher)
            {
                case RegexMatcher regex:
                    foreach (var pattern in regex.Patterns)
                    {
                        try
                        {
                            _ = new Regex(pattern, RegexOptions.None, RegexTimeout);
                        }
                        catch (ArgumentException ex)
                        {
                            errors.Add($"{rule.Id}: pattern does not compile: {ex.Message}");
                        }
                    }
                    break;

                case StructuralMatcher structural when !StructuralAnalyzers.KnownIds.Contains(structural.AnalyzerId):
                    errors.Add($"{rule.Id}: unknown structural analyzer '{structural.AnalyzerId}'. " +
                               $"Known: {string.Join(", ", StructuralAnalyzers.KnownIds.Order())}.");
                    break;
            }
        }

        return errors;
    }

    private static JsonSchema LoadSchema()
    {
        var assembly = typeof(RulePackLoader).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(".rulepack.schema.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    }
}
