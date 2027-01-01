namespace BarBQ;

public readonly struct BarcodeSearchOptions(int? exactLength = null, int minLength = 2, int maxLength = 64)
{
    public int? ExactLength { get; } = exactLength;
    public int MinLength { get; } = minLength;
    public int MaxLength { get; } = maxLength;
    public int MaximumDecodedLength => ExactLength ?? MaxLength;

    public BarcodeSearchOptions() : this(null)
    {
    }

    public bool Accepts(int length)
    {
        return ExactLength is { } exact
            ? length == exact
            : length >= MinLength && length <= MaxLength;
    }

    public void Validate()
    {
        if (ExactLength is < 1 or > BarcodeLimits.MaxTextLength)
            throw new ArgumentOutOfRangeException(nameof(ExactLength));

        if (MinLength < 1 || MaxLength < MinLength || MaxLength > BarcodeLimits.MaxTextLength)
            throw new ArgumentException("Invalid text length range.");
    }
}
