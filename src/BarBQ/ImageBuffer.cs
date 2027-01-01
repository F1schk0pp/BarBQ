namespace BarBQ;

public readonly ref struct ImageBuffer
{
    private readonly ReadOnlySpan<byte> _pixels;
    private readonly int _rowByteLength;
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public SourcePixelFormat Format { get; }
    public bool BlackIsZero { get; }

    public ImageBuffer(int width, int height, int stride, SourcePixelFormat format,
        ReadOnlySpan<byte> pixels, bool blackIsZero = true)
    {
        if (width <= 0 || width > int.MaxValue - 2 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var rowBytes = format switch
        {
            SourcePixelFormat.BilevelPacked => ((long)width + 7) / 8,
            SourcePixelFormat.Grayscale8 => width,
            SourcePixelFormat.Rgb24 => (long)width * 3,
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        if (stride < rowBytes || (long)stride * height > pixels.Length)
            throw new ArgumentException("Invalid stride or pixel buffer length.");
        Width = width;
        Height = height;
        Stride = stride;
        Format = format;
        BlackIsZero = blackIsZero;
        _rowByteLength = (int)rowBytes;
        _pixels = pixels;
    }

    // One row without padding: (Width + 7) / 8 bytes packed, Width bytes gray, Width * 3 bytes RGB.
    public ReadOnlySpan<byte> GetRow(int y)
    {
        if ((uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(y));

        return _pixels.Slice(y * Stride, _rowByteLength);
    }
}
