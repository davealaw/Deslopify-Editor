namespace Deslopify.Core.Scoring;

/// <summary>Slop Density Index (SPEC §7): 0–100, an estimate of stylistic impression — not an AI detector.</summary>
public sealed record SlopScore(double Sdi, IReadOnlyList<RuleContribution> Breakdown);

public sealed record RuleContribution(
    string RuleId,
    int Count,
    double DensityPer1000,
    double Normalized,
    double Weight,
    double Contribution,
    bool Suppressed);
