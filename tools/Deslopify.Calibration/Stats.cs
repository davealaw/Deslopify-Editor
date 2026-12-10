namespace Deslopify.Calibration;

/// <summary>Summary of one rule's density across one population of documents.</summary>
/// <remarks>
/// The low percentiles are not padding. Two rules fire when a metric falls BELOW a
/// threshold (sentence-uniformity on CV, vocab-diversity on MATTR), so their thresholds
/// live in the bottom tail; p90 says nothing about where to put them.
/// </remarks>
public sealed record Distribution(
    int N,
    double Mean,
    double Min,
    double P1,
    double P10,
    double Median,
    double P90,
    double P99,
    double Max,
    double ZeroFraction)
{
    public static Distribution Of(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return new Distribution(0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

        var sorted = values.OrderBy(v => v).ToArray();
        return new Distribution(
            sorted.Length,
            Round(sorted.Average()),
            Round(sorted[0]),
            Round(Percentile(sorted, 0.01)),
            Round(Percentile(sorted, 0.10)),
            Round(Percentile(sorted, 0.50)),
            Round(Percentile(sorted, 0.90)),
            Round(Percentile(sorted, 0.99)),
            Round(sorted[^1]),
            Round(sorted.Count(v => v == 0) / (double)sorted.Length));
    }

    /// <summary>Linear-interpolated percentile over a pre-sorted array.</summary>
    public static double Percentile(double[] sorted, double q)
    {
        if (sorted.Length == 0) return 0;
        if (sorted.Length == 1) return sorted[0];

        var pos = q * (sorted.Length - 1);
        var lo = (int)Math.Floor(pos);
        var hi = (int)Math.Ceiling(pos);
        return lo == hi ? sorted[lo] : sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }

    private static double Round(double v) => Math.Round(v, 4);
}
