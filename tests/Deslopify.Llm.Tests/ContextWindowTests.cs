using Deslopify.Core.Models;

namespace Deslopify.Llm.Tests;

public class ContextWindowTests
{
    private const string Document =
        "First paragraph, well before the finding.\n\n" +
        "Second paragraph sits just above it.\n\n" +
        "Her heart hammered as the door creaked open.\n\n" +
        "Fourth paragraph sits just below it.\n\n" +
        "Fifth paragraph, well after the finding.";

    private static Finding FindingFor(string matched) =>
        new("fic.body-parts-acting", Document.IndexOf(matched, StringComparison.Ordinal),
            matched.Length, matched, null, Severity.Minor);

    [Fact]
    public void Extracts_the_containing_paragraph_plus_one_either_side()
    {
        var context = ContextWindow.Extract(Document, FindingFor("Her heart hammered"));

        Assert.Contains("Second paragraph", context);
        Assert.Contains("Her heart hammered", context);
        Assert.Contains("Fourth paragraph", context);
        Assert.DoesNotContain("First paragraph", context);
        Assert.DoesNotContain("Fifth paragraph", context);
    }

    [Fact]
    public void Blank_lines_between_paragraphs_survive()
    {
        var context = ContextWindow.Extract(Document, FindingFor("Her heart hammered"));
        Assert.Contains("\n\n", context);
    }

    [Fact]
    public void A_finding_in_the_first_paragraph_does_not_run_off_the_start()
    {
        var context = ContextWindow.Extract(Document, FindingFor("First paragraph"));
        Assert.StartsWith("First paragraph", context);
        Assert.Contains("Second paragraph", context);
        Assert.DoesNotContain("Fourth paragraph", context);
    }

    [Fact]
    public void A_finding_in_the_last_paragraph_does_not_run_off_the_end()
    {
        var context = ContextWindow.Extract(Document, FindingFor("Fifth paragraph"));
        Assert.EndsWith("finding.", context);
        Assert.Contains("Fourth paragraph", context);
    }

    [Fact]
    public void Width_is_configurable()
    {
        var wide = ContextWindow.Extract(Document, FindingFor("Her heart hammered"), paragraphsEitherSide: 2);
        Assert.Contains("First paragraph", wide);
        Assert.Contains("Fifth paragraph", wide);

        var narrow = ContextWindow.Extract(Document, FindingFor("Her heart hammered"), paragraphsEitherSide: 0);
        Assert.DoesNotContain("Second paragraph", narrow);
        Assert.Contains("Her heart hammered", narrow);
    }

    [Fact]
    public void Document_level_findings_get_the_opening_of_the_text()
    {
        var finding = new Finding("gen.vocab-diversity", 0, 0, string.Empty, "MATTR 0.4", Severity.Info);
        var context = ContextWindow.Extract(Document, finding);
        Assert.StartsWith("First paragraph", context);
    }

    [Fact]
    public void Empty_text_yields_empty_context()
    {
        Assert.Equal(string.Empty, ContextWindow.Extract(string.Empty, FindingFor("First paragraph")));
    }

    [Fact]
    public void An_offset_outside_every_paragraph_falls_back_to_a_character_window()
    {
        // Sits in the blank line between paragraphs two and three.
        var offset = Document.IndexOf("Her heart", StringComparison.Ordinal) - 1;
        var finding = new Finding("x.y", offset, 1, "\n", null, Severity.Info);

        var context = ContextWindow.Extract(Document, finding);
        Assert.False(string.IsNullOrEmpty(context));
        Assert.Contains("Her heart hammered", context);
    }

    [Fact]
    public void Context_never_exceeds_the_document()
    {
        var context = ContextWindow.Extract(Document, FindingFor("Her heart hammered"), paragraphsEitherSide: 99);
        Assert.Equal(Document, context);
    }
}
