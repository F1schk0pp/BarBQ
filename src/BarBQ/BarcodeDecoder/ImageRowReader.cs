namespace BarBQ.BarcodeDecoder;

// One scanner for every format: TIFF (including BigTIFF magic, which LibTiff.NET may reject) goes to the
// LibTiff reader, everything else to Skia. Use BarcodeScanner<ImageRowReader>.
public struct ImageRowReader : IRasterRowReader<ImageRowReader>
{
    private LibTiffRowReader _tiff;
    private SkiaRowReader _skia;
    private bool _isTiff;

    public readonly int Width => _isTiff ? _tiff.Width : _skia.Width;
    public readonly int Height => _isTiff ? _tiff.Height : _skia.Height;
    public readonly SourcePixelFormat Format => _isTiff ? _tiff.Format : _skia.Format;
    public readonly bool BlackIsZero => _isTiff ? _tiff.BlackIsZero : _skia.BlackIsZero;
    public readonly int RowByteLength => _isTiff ? _tiff.RowByteLength : _skia.RowByteLength;
    public readonly bool IsStreaming => _isTiff ? _tiff.IsStreaming : _skia.IsStreaming;

    public static ImageRowReader Open(Stream stream) => Open(stream, RowReaderOptions.Default, CancellationToken.None);

    public static ImageRowReader Open(Stream stream, in RowReaderOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("A readable, seekable stream is required.", nameof(stream));
        Span<byte> header = stackalloc byte[4];
        stream.Position = 0;
        var read = stream.ReadAtLeast(header, header.Length, false);
        stream.Position = 0;
        return read == header.Length && IsTiffHeader(header)
            ? new ImageRowReader { _isTiff = true, _tiff = LibTiffRowReader.Open(stream, options.Tiff, cancellationToken) }
            : new ImageRowReader { _skia = SkiaRowReader.Open(stream, options.Skia) };
    }

    // II*\0, MM\0*, and the BigTIFF variants II+\0, MM\0+.
    internal static bool IsTiffHeader(ReadOnlySpan<byte> header)
    {
        return header.Length >= 4 &&
            ((header[0] == 0x49 && header[1] == 0x49 && (header[2] == 0x2A || header[2] == 0x2B) && header[3] == 0) ||
                (header[0] == 0x4D && header[1] == 0x4D && header[2] == 0 && (header[3] == 0x2A || header[3] == 0x2B)));
    }

    public bool TryReadRow(int row, byte[] destination)
    {
        return _isTiff ? _tiff.TryReadRow(row, destination) : _skia.TryReadRow(row, destination);
    }

    public void Dispose()
    {
        try
        {
            _tiff.Dispose();
        }
        finally
        {
            _skia.Dispose();
        }
    }
}
