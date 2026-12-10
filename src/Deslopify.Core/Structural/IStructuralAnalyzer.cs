using Deslopify.Core.Analysis;
using Deslopify.Core.Models;

namespace Deslopify.Core.Structural;

/// <summary>
/// A built-in named analyzer for patterns regex cannot express (SPEC §4.1).
/// Referenced from rule JSON by ID; thresholds come from the matcher's parameters.
/// Implementations must be stateless and deterministic.
/// </summary>
public interface IStructuralAnalyzer
{
    string Id { get; }

    IReadOnlyList<Finding> Analyze(SegmentedText text, Rule rule);
}
