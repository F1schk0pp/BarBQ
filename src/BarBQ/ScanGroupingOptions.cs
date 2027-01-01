namespace BarBQ;

public readonly struct ScanGroupingOptions(
    int minimumMatchingLines,
    int maximumLineDistance,
    float minimumOverlapFraction,
    float maximumNarrowWidthDifference)
{
    public int MinimumMatchingLines { get; } = minimumMatchingLines;
    public int MaximumLineDistance { get; } = maximumLineDistance;
    public float MinimumOverlapFraction { get; } = minimumOverlapFraction;
    public float MaximumNarrowWidthDifference { get; } = maximumNarrowWidthDifference;
    public static ScanGroupingOptions Default => new(2, 8, 0.5f, 0.35f);

    public ScanGroupingOptions() : this(2, 8, 0.5f, 0.35f)
    {
    }

    public void Validate()
    {
        if (MinimumMatchingLines < 1 || MaximumLineDistance < 1 ||
            !float.IsFinite(MinimumOverlapFraction) || MinimumOverlapFraction <= 0 || MinimumOverlapFraction > 1 ||
            !float.IsFinite(MaximumNarrowWidthDifference) || MaximumNarrowWidthDifference < 0 ||
            MaximumNarrowWidthDifference > 1)
            throw new ArgumentException("Invalid grouping options.");
    }
}
