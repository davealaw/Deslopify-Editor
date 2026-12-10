namespace Deslopify.Core.Tests.Fixtures;

internal static class RepoPaths
{
    internal static string Root { get; } = FindRoot();

    internal static string RuleFixtures => Path.Combine(Root, "tests", "fixtures", "rules");

    internal static string DocumentFixtures => Path.Combine(Root, "tests", "fixtures", "documents");

    internal static string GeneralPackPath => Path.Combine(Root, "src", "rulepacks", "general.json");

    internal static string FictionPackPath => Path.Combine(Root, "src", "rulepacks", "fiction.json");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null
               && !File.Exists(Path.Combine(dir.FullName, "Deslopify.slnx"))
               && !File.Exists(Path.Combine(dir.FullName, "Deslopify.sln")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Could not locate repo root (Deslopify.slnx) above test bin dir.");
    }
}
