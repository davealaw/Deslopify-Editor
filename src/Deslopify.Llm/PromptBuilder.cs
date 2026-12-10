using System.Text;

namespace Deslopify.Llm;

/// <summary>
/// Builds the constrained prompt of SPEC §9.3. The deterministic engine has already found
/// the span, so the model is asked one narrow question about one instance — which is what
/// makes mid-size local models (8–14B) viable here.
/// </summary>
public static class PromptBuilder
{
    public const string SystemPrompt = """
        You are a careful prose editor helping a writer decide whether one flagged phrase is
        genuinely a problem in its context.

        A deterministic rule engine has already matched the phrase. Your job is judgement,
        not detection. Presence of a pattern is not itself a fault — density and context are
        what matter, and good writing legitimately contains most of these patterns sometimes.

        Reply with a single JSON object and nothing else:

        {
          "verdict": "problem" | "borderline" | "false_positive",
          "reasoning": "one or two sentences, specific to this passage",
          "rewrites": ["...", "..."]
        }

        Rules for your reply:
        - "false_positive" means the rule fired but the prose is fine as written here.
        - Rewrites must preserve the surrounding voice, tense and point of view, and must
          rewrite only the sentence or sentences the flagged text touches — not the whole
          passage. Each rewrite replaces those sentences in full.
        - If the verdict is "false_positive", return an empty rewrites array.
        - Output raw JSON. No markdown fences, no commentary before or after.
        """;

    public static string BuildUserMessage(LlmRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var doc = request.Rule.Doc;
        var builder = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(request.GenreHint))
            builder.Append("Genre: ").AppendLine(request.GenreHint.Trim());

        builder.AppendLine($"Rule: {request.Rule.Name} ({request.Rule.Id})");
        builder.AppendLine($"What it flags: {doc.Summary}");
        builder.AppendLine($"Why it matters: {doc.Why}");
        builder.AppendLine($"When it is fine: {doc.WhenItsFine}");

        if (doc.Fixes.Count > 0)
        {
            builder.AppendLine("Suggested directions:");
            foreach (var fix in doc.Fixes)
                builder.AppendLine($"- {fix}");
        }

        builder.AppendLine();
        builder.AppendLine($"Flagged text: {Quote(request.Finding.MatchedText)}");
        if (!string.IsNullOrWhiteSpace(request.Finding.Note))
            builder.AppendLine($"Detector note: {request.Finding.Note}");

        builder.AppendLine();
        builder.AppendLine("Passage (the flagged text appears within it):");
        builder.AppendLine("\"\"\"");
        builder.AppendLine(request.Context);
        builder.AppendLine("\"\"\"");

        builder.AppendLine();
        builder.Append($"Give at most {request.MaxRewrites} rewrites of the sentence containing the flagged text. "
                       + "If it runs across more than one sentence, each rewrite replaces all of them.");

        return builder.ToString();
    }

    private static string Quote(string text) => $"\"{text.Replace("\"", "\\\"")}\"";
}
