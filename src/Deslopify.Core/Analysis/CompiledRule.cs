using System.Text.RegularExpressions;
using Deslopify.Core.Models;
using Deslopify.Core.Packs;

namespace Deslopify.Core.Analysis;

/// <summary>A rule with its patterns compiled once, up front. Structural rules carry no regexes.</summary>
internal sealed class CompiledRule
{
    private const RegexOptions BaseOptions =
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline;

    internal CompiledRule(Rule rule)
    {
        Rule = rule;
        Regexes = rule.Matcher switch
        {
            RegexMatcher m => m.Patterns
                .Select(p => Compile(p, m.IgnoreCase))
                .ToArray(),
            LexiconMatcher m => [Compile(BuildLexiconPattern(m), ignoreCase: true)],
            _ => [],
        };
    }

    internal Rule Rule { get; }

    internal IReadOnlyList<Regex> Regexes { get; }

    private static Regex Compile(string pattern, bool ignoreCase) =>
        new(pattern,
            ignoreCase ? BaseOptions | RegexOptions.IgnoreCase : BaseOptions,
            RulePackLoader.RegexTimeout);

    /// <summary>
    /// Compiles a lexicon to one word-bounded alternation. Longest entries first so a phrase
    /// wins over an entry that happens to be its prefix. Whitespace in entries is flexible.
    /// </summary>
    private static string BuildLexiconPattern(LexiconMatcher matcher)
    {
        var alternatives = matcher.Entries
            .OrderByDescending(e => e.Length)
            .ThenBy(e => e, StringComparer.Ordinal)
            .Select(e => ToAlternative(e.Trim(), matcher.Inflections));
        return $@"\b(?:{string.Join("|", alternatives)})\b";
    }

    /// <summary>
    /// Cheap inflection matching (SPEC §4.1), deliberately not a stemmer:
    /// delve → delv(?:e[sd]?|ing); embark → embark(?:s|ed|ing)?. Multi-word entries
    /// are matched literally (with flexible whitespace) — suffixing a phrase makes no sense.
    /// </summary>
    private static string ToAlternative(string entry, bool inflections)
    {
        var escaped = Regex.Escape(entry).Replace(@"\ ", @"\s+");
        if (!inflections || entry.Contains(' '))
            return escaped;
        return entry.EndsWith('e')
            ? $"{escaped[..^1]}(?:e[sd]?|ing)"
            : $"{escaped}(?:s|es|ed|ing)?";
    }
}
