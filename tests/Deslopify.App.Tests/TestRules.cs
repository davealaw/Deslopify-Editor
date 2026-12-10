using Deslopify.Core.Models;

namespace Deslopify.App.Tests;

/// <summary>
/// Throwaway <see cref="Rule"/> values for tests that care only about ids and categories —
/// preset resolution, chiefly. Nothing here is analyzed, so the matcher and doc are filler.
/// </summary>
internal static class TestRules
{
    internal static Rule Rule(string id, string category) => new(
        Id: id,
        Name: id,
        Category: category,
        Severity: Severity.Minor,
        Matcher: new RegexMatcher([id]),
        Doc: new RuleDoc(id, id, id, [id], []));

    internal static IReadOnlyList<Rule> Pack(string category, params string[] ids) =>
        ids.Select(id => Rule(id, category)).ToArray();
}
