namespace Deslopify.Core.Models;

/// <summary>
/// Density threshold per SPEC §4.3. Below the threshold a rule's findings are
/// suppressed (score-only, reduced weight); above it they highlight at full severity.
/// </summary>
public sealed record FrequencyGate(double Per1000Words, int MinCount = 1);
