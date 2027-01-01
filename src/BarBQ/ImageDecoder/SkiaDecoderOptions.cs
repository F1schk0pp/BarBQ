namespace BarBQ.ImageDecoder;

public readonly struct SkiaDecoderOptions(
    bool applyOrientation = true,
    long maximumDecodedBytes = 256L * 1024 * 1024,
    bool stopOnError = true)
{
    // Apply the EXIF/encoded origin so the scanner sees the upright image (origins 5-8 swap width and height).
    public bool ApplyOrientation { get; } = applyOrientation;

    // Bounds decoded output plus the temporary buffers. Skia's own allocations cannot be bounded by this value.
    public long MaximumDecodedBytes { get; } = maximumDecodedBytes;

    // true: a truncated or corrupt image throws. false: undecodable rows stay blank (gray rows) or are skipped.
    public bool StopOnError { get; } = stopOnError;

    public static SkiaDecoderOptions Default => new(true);

    public SkiaDecoderOptions() : this(true)
    {
    }

    internal void Validate()
    {
        if (MaximumDecodedBytes < 1 || MaximumDecodedBytes > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(MaximumDecodedBytes));
    }
}
