namespace Deslopify.Core.Structural;

internal static class StructuralAnalyzerRegistry
{
    private static readonly Dictionary<string, IStructuralAnalyzer> ById =
        new IStructuralAnalyzer[]
        {
            new RuleOfThreeAnalyzer(),
            new RepeatedOpenerAnalyzer(),
            new SentenceUniformityAnalyzer(),
            new VocabDiversityAnalyzer(),
            new DeadMetaphorAnalyzer(),
            new ParagraphPunchAnalyzer(),
            new NameEchoAnalyzer(),
        }.ToDictionary(a => a.Id, StringComparer.Ordinal);

    internal static IStructuralAnalyzer Get(string id) =>
        ById.TryGetValue(id, out var analyzer)
            ? analyzer
            : throw new InvalidOperationException(
                $"Structural analyzer '{id}' is declared in {nameof(StructuralAnalyzers)}.{nameof(StructuralAnalyzers.KnownIds)} but not implemented.");
}
