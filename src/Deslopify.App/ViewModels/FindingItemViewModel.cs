using Deslopify.Core.Models;

namespace Deslopify.App.ViewModels;

/// <summary>One row in the Findings tab (SPEC §8.3).</summary>
public sealed class FindingItemViewModel(Finding finding, Rule rule)
{
    public Finding Finding { get; } = finding;

    public Rule Rule { get; } = rule;

    public string RuleName => Rule.Name;

    /// <summary>Drives the row's swatch — the same key as the rule tree and the editor.</summary>
    public string Category => Rule.Category;

    public string CategoryHint => $"{Rule.Category} — drawn this way in the editor.";

    public string Excerpt => Finding.IsDocumentLevel
        ? Finding.Note ?? "(whole document)"
        : Collapse(Finding.MatchedText);

    public string Detail =>
        $"{Rule.Severity.ToString().ToLowerInvariant()}{(Finding.Suppressed ? " · below threshold" : string.Empty)}";

    private static string Collapse(string text)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= 60 ? flat : flat[..57] + "…";
    }
}
