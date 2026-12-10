namespace Deslopify.Core.Models;

/// <summary>Static documentation for a rule; powers the inspector panel with zero LLM involvement.</summary>
public sealed record RuleDoc(
    string Summary,
    string Why,
    string WhenItsFine,
    IReadOnlyList<string> Fixes,
    IReadOnlyList<RuleExample> Examples);

public sealed record RuleExample(string Before, string After);
