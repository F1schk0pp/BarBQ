namespace BarBQ;

public readonly ref struct BarcodeResult
{
    public ReadOnlySpan<char> Value { get; }
    public BarcodeSymbology Symbology { get; }
    public int ProfileId { get; }
    public Rectangle Bounds { get; }
    public int RecommendedMinThickBarWidth { get; }
    public int RecommendedMaxThickBarWidth { get; }
    public double Confidence { get; }
    public BarcodeValidationResult Validation { get; }

    internal BarcodeResult(ReadOnlySpan<char> value, BarcodeSymbology symbology, int profileId,
        Rectangle bounds, float minWide, float maxWide, double confidence, BarcodeValidationResult validation)
    {
        Value = value;
        Symbology = symbology;
        ProfileId = profileId;
        Bounds = bounds;
        RecommendedMinThickBarWidth = Math.Max(1, (int)Math.Floor(minWide * 0.9));
        RecommendedMaxThickBarWidth = Math.Max(RecommendedMinThickBarWidth, (int)Math.Ceiling(maxWide * 1.1));
        Confidence = confidence;
        Validation = validation;
    }

    public ManagedBarcodeResult ToManaged() => new(this);
}

public sealed record ManagedBarcodeResult
{
    public string Value { get; }
    public BarcodeSymbology Symbology { get; }
    public int ProfileId { get; }
    public Rectangle Bounds { get; }
    public int RecommendedMinThickBarWidth { get; }
    public int RecommendedMaxThickBarWidth { get; }
    public double Confidence { get; }
    public BarcodeValidationResult Validation { get; }

    internal ManagedBarcodeResult(BarcodeResult input)
    {
        Value = input.Value.ToString();
        Symbology = input.Symbology;
        ProfileId = input.ProfileId;
        Bounds = input.Bounds;
        RecommendedMinThickBarWidth = input.RecommendedMinThickBarWidth;
        RecommendedMaxThickBarWidth = input.RecommendedMaxThickBarWidth;
        Confidence = input.Confidence;
        Validation = input.Validation;
    }
}
