namespace Deslopify.Core.Structural;

/// <summary>
/// The built-in structural analyzer IDs (SPEC §4.1). Rule packs reference these by ID; the
/// loader rejects packs that name an analyzer not listed here. Analyzers are deliberate C#
/// additions — the standing constraint is that none may exist without a JSON rule binding it.
/// </summary>
public static class StructuralAnalyzers
{
    public const string RuleOfThree = "rule-of-three";
    public const string SentenceUniformity = "sentence-uniformity";
    public const string RepeatedOpener = "repeated-opener";
    public const string VocabDiversity = "vocab-diversity";
    public const string DeadMetaphor = "dead-metaphor";
    public const string ParagraphPunch = "paragraph-punch";
    public const string NameEcho = "name-echo";

    public static readonly IReadOnlySet<string> KnownIds = new HashSet<string>
    {
        RuleOfThree,
        SentenceUniformity,
        RepeatedOpener,
        VocabDiversity,
        DeadMetaphor,
        ParagraphPunch,
        NameEcho,
    };
}
