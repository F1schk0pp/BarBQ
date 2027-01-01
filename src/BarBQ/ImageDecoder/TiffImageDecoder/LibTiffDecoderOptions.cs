namespace BarBQ.ImageDecoder.TiffImageDecoder;

public readonly struct LibTiffDecoderOptions(
    int directoryIndex = 0,
    long maximumDecodedBytes = 256L * 1024 * 1024,
    bool stopOnError = true,
    double floatBlackLevel = 0.0,
    double floatWhiteLevel = 1.0,
    Action<string>? diagnostics = null)
{
    // Zero-based TIFF directory (page).
    public int DirectoryIndex { get; } = directoryIndex;

    // Bounds decoded output plus the largest temporary decode buffer. LibTiff's own internal
    // allocations on hostile files cannot be bounded by this value.
    public long MaximumDecodedBytes { get; } = maximumDecodedBytes;

    // true: truncated or corrupt data throws. false: unreadable parts stay white.
    public bool StopOnError { get; } = stopOnError;

    // Float samples map linearly from [black, white] to byte 0..255.
    public double FloatBlackLevel { get; } = floatBlackLevel;
    public double FloatWhiteLevel { get; } = floatWhiteLevel;

    // Receives every LibTiff warning and error while the image is read, on the scanning thread. Without it they go to
    // LibTiff's process-wide handler, which prints to the console. Errors are part of the exception message either way.
    public Action<string>? Diagnostics { get; } = diagnostics;

    public static LibTiffDecoderOptions Default => new(0);

    public LibTiffDecoderOptions() : this(0)
    {
    }

    internal void Validate()
    {
        if (DirectoryIndex is < 0 or > short.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(DirectoryIndex));
        if (MaximumDecodedBytes < 1 || MaximumDecodedBytes > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(MaximumDecodedBytes));
        if (!double.IsFinite(FloatBlackLevel) || !double.IsFinite(FloatWhiteLevel) ||
            FloatBlackLevel == FloatWhiteLevel)
            throw new ArgumentException("Float levels must be finite and different.");
    }
}
