namespace Deslopify.Core.Models;

public sealed record Rule(
    string Id,
    string Name,
    string Category,
    Severity Severity,
    Matcher Matcher,
    RuleDoc Doc,
    FrequencyGate? Frequency = null,
    double SaturationDensity = 5.0);
