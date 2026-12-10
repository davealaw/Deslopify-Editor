namespace Deslopify.Core.Models;

/// <summary>
/// What a rule matches. Exactly three kinds exist (SPEC §4.1); frequency gating is a
/// sibling property on <see cref="Rule"/>, not a matcher kind.
/// </summary>
public abstract record Matcher;

public sealed record RegexMatcher(
    IReadOnlyList<string> Patterns,
    bool IgnoreCase = true) : Matcher;

public sealed record LexiconMatcher(
    IReadOnlyList<string> Entries,
    bool Inflections = false) : Matcher;

public sealed record StructuralMatcher(
    string AnalyzerId,
    IReadOnlyDictionary<string, double> Parameters) : Matcher;
