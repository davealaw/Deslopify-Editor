using Deslopify.Core.Models;
using Deslopify.Core.Packs;
using Deslopify.Core.Tests.Fixtures;

namespace Deslopify.Core.Tests.Packs;

public class FictionPackTests
{
    [Fact]
    public void Fiction_pack_loads_from_embedded_resource()
    {
        var pack = RulePackLoader.LoadEmbedded("fiction");
        Assert.Equal("fiction", pack.PackId);
        Assert.Contains("fiction", pack.AppliesTo);
        Assert.NotEmpty(pack.Rules);
    }

    [Fact]
    public void Embedded_and_on_disk_packs_agree()
    {
        var embedded = RulePackLoader.LoadEmbedded("fiction");
        var onDisk = RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath);
        Assert.Equal(
            onDisk.Rules.Select(r => r.Id).Order(),
            embedded.Rules.Select(r => r.Id).Order());
    }

    [Fact]
    public void Both_packs_load_together_without_id_collisions()
    {
        var general = RulePackLoader.LoadEmbedded("general");
        var fiction = RulePackLoader.LoadEmbedded("fiction");
        var ids = general.Rules.Concat(fiction.Rules).Select(r => r.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());

        var ruleSet = RuleSet.Create([general, fiction]);
        Assert.Equal(ids.Count, ruleSet.Rules.Count);
    }

    [Fact]
    public void Every_fiction_rule_documents_when_its_fine()
    {
        var pack = RulePackLoader.LoadEmbedded("fiction");
        Assert.All(pack.Rules, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Doc.WhenItsFine), $"{r.Id} lacks whenItsFine");
            Assert.NotEmpty(r.Doc.Fixes);
            Assert.NotEmpty(r.Doc.Examples);
        });
    }

    /// <summary>
    /// The §6.3 discourse checklist ships as data in the pack file for the Phase 3/4 LLM
    /// chapter review. It must survive schema validation and stay unbound to the engine.
    /// </summary>
    [Fact]
    public void Discourse_checklist_is_data_only_and_binds_to_no_analyzer()
    {
        var json = File.ReadAllText(RepoPaths.FictionPackPath);
        Assert.Contains("\"discourse\"", json);

        // Loading succeeds (schema permits the section) and no rule references a discourse id.
        var pack = RulePackLoader.LoadFromFile(RepoPaths.FictionPackPath);
        Assert.DoesNotContain(pack.Rules, r =>
            r.Matcher is StructuralMatcher m && m.AnalyzerId.StartsWith("disc.", StringComparison.Ordinal));
    }
}
