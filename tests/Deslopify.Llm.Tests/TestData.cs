using Deslopify.Core.Models;

namespace Deslopify.Llm.Tests;

internal static class TestData
{
    internal static string FixtureRoot { get; } = FindFixtures();

    internal static string ReadFixture(string name) =>
        File.ReadAllText(Path.Combine(FixtureRoot, name));

    internal static Rule SampleRule { get; } = new(
        "fic.body-parts-acting",
        "Autonomous body parts",
        "narration",
        Severity.Minor,
        new RegexMatcher(["heart hammered"]),
        new RuleDoc(
            "Body parts acting on their own.",
            "LLMs lean on a small stock of physiological reaction beats.",
            "Occasional use is standard craft.",
            ["Replace with a character-specific action.", "Convey the emotion through decision."],
            [new RuleExample("Her heart hammered.", "She reached for the bat.")]));

    internal static Finding SampleFinding { get; } = new(
        SampleRule.Id, 0, 18, "Her heart hammered", "note", Severity.Minor);

    private static string FindFixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null
               && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx"))
               && !File.Exists(Path.Combine(dir.FullName, "Deslopify.sln")))
            dir = dir.Parent;
        return dir is null
            ? throw new InvalidOperationException("Could not locate repo root above the test bin dir.")
            : Path.Combine(dir.FullName, "tests", "fixtures", "llm");
    }
}
