using Deslopify.Core.Analysis;

namespace Deslopify.Core.Models;

/// <summary>An immutable, pre-compiled set of enabled rules ready for analysis.</summary>
public sealed class RuleSet
{
    private RuleSet(IReadOnlyList<CompiledRule> rules) => Compiled = rules;

    internal IReadOnlyList<CompiledRule> Compiled { get; }

    public IReadOnlyList<Rule> Rules => Compiled.Select(c => c.Rule).ToArray();

    public static RuleSet Create(IEnumerable<RulePack> packs, Func<Rule, bool>? enabledFilter = null)
    {
        var rules = packs
            .SelectMany(p => p.Rules)
            .Where(r => enabledFilter?.Invoke(r) ?? true)
            .Select(r => new CompiledRule(r))
            .ToArray();
        return new RuleSet(rules);
    }
}
