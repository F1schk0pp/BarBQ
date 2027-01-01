using System.Buffers;
using BarBQ.ImageDecoder.TiffImageDecoder;
using BitMiracle.LibTiff.Classic;

namespace BarBQ.BarcodeDecoder;

// Streams a TIFF one scanline at a time. A reader holds one open Tiff, one raw-row buffer and nothing
// else: there is no full-image buffer. Streamed: stripped, TOPLEFT, single-sample grayscale (1-bit and
// 8/16/32/64-bit unsigned/signed/float), any codec. Anything else (tiled, flipped, palette, RGB, CMYK,
// alpha, ...) falls back to LibTiffRasterDecoder and serves rows from the fully decoded image.
// Mutable struct: keep exactly one live copy (StreamingRuns owns it) and dispose it once.
public struct LibTiffRowReader : IRasterRowReader<LibTiffRowReader>
{
    private enum Mode : byte
    {
        Closed,
        PackedBilevel,
        Scalar,
        Fallback
    }

    private Mode _mode;
    private Tiff? _tiff;
    private byte[]? _rawRow;
    private byte[]? _fallbackPixels;
    private int _nextRow;
    private int _fallbackStride;
    private int _bytesPerSample;
    private TiffSampleKind _kind;
    private bool _invert;
    private bool _stopOnError;
    private double _floatBlack;
    private double _floatScale;

    public int Width { get; private init; }
    public int Height { get; private init; }
    public SourcePixelFormat Format { get; private init; }
    public bool BlackIsZero { get; private init; }
    public int RowByteLength { get; private init; }

    // false when the image had to be decoded in full (fallback).
    public readonly bool IsStreaming => _mode is Mode.PackedBilevel or Mode.Scalar;

    public static LibTiffRowReader Open(Stream stream)
    {
        return Open(stream, LibTiffDecoderOptions.Default);
    }

    public static LibTiffRowReader Open(Stream stream, in RowReaderOptions options, CancellationToken cancellationToken)
        => Open(stream, options.Tiff, cancellationToken);

    public static LibTiffRowReader Open(Stream stream, in LibTiffDecoderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options.Validate();
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("A readable, seekable stream is required.", nameof(stream));
        stream.Position = 0;

        var tiff = TiffSupport.Open(stream, in options);
        try
        {
            TiffSupport.SelectDirectory(tiff, in options);
            var info = TiffInfo.Read(tiff);
            BarcodeLimits.EnsureImageWidth(info.Width); // Before the first row: LibTiff allocates by width, too.
            var stripped = info is { IsTiled: false, Orientation: 1 };

            if (stripped && info is { IsGrayscale: true, Bits: 1 })
            {
                var stride = (info.Width + 7) / 8;
                if (tiff.ScanlineSize() != stride)
                    throw new InvalidDataException("Unexpected TIFF row size.");
                if (!tiff.IsMSB2LSB())
                    throw new InvalidDataException("Expected MSB-first decoded pixels.");
                return new LibTiffRowReader
                {
                    _mode = Mode.PackedBilevel,
                    _tiff = tiff,
                    _stopOnError = options.StopOnError,
                    Width = info.Width,
                    Height = info.Height,
                    Format = SourcePixelFormat.BilevelPacked,
                    BlackIsZero = info.Photometric == Photometric.MINISBLACK,
                    RowByteLength = stride
                };
            }

            if (stripped && info.IsGrayscale &&
                TiffSampleConverter.TryGetKind(info.Bits, TiffSupport.SampleFormat(tiff), out var kind))
            {
                var scanline = tiff.ScanlineSize();
                var bytesPerSample = info.Bits / 8;
                if (scanline < (long)info.Width * bytesPerSample)
                    throw new InvalidDataException("Unexpected TIFF row size.");
                if (scanline > options.MaximumDecodedBytes)
                    throw new InvalidDataException("Row exceeds the supported byte limit.");
                return new LibTiffRowReader
                {
                    _mode = Mode.Scalar,
                    _tiff = tiff,
                    _kind = kind,
                    _bytesPerSample = bytesPerSample,
                    _invert = info.Photometric == Photometric.MINISWHITE,
                    _stopOnError = options.StopOnError,
                    _floatBlack = options.FloatBlackLevel,
                    _floatScale = 1.0 / (options.FloatWhiteLevel - options.FloatBlackLevel),
                    _rawRow = ArrayPool<byte>.Shared.Rent(scanline),
                    Width = info.Width,
                    Height = info.Height,
                    Format = SourcePixelFormat.Grayscale8,
                    BlackIsZero = true,
                    RowByteLength = info.Width
                };
            }
        }
        catch
        {
            tiff.Dispose();
            throw;
        }

        tiff.Dispose();
        var image = LibTiffRasterDecoder.Decode(stream, in options, cancellationToken);
        return new LibTiffRowReader
        {
            _mode = Mode.Fallback,
            _fallbackPixels = image.Pixels,
            _fallbackStride = image.Stride,
            Width = image.Width,
            Height = image.Height,
            Format = image.Format,
            BlackIsZero = image.BlackIsZero,
            RowByteLength = image.Format == SourcePixelFormat.BilevelPacked ? (image.Width + 7) / 8 : image.Width
        };
    }

    public bool TryReadRow(int row, byte[] destination)
    {
        if ((uint)row >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(row));
        ArgumentNullException.ThrowIfNull(destination);
        if (destination.Length < RowByteLength)
            throw new ArgumentException("Destination row is too small.", nameof(destination));

        if (_mode == Mode.Fallback)
        {
            var pixels = _fallbackPixels ?? throw new ObjectDisposedException(nameof(LibTiffRowReader));
            pixels.AsSpan(row * _fallbackStride, RowByteLength).CopyTo(destination);
            return true;
        }

        var tiff = _tiff ?? throw new ObjectDisposedException(nameof(LibTiffRowReader));
        if (row < _nextRow)
            throw new InvalidOperationException("Rows must be requested in increasing order.");

        // Compressed scanlines are not randomly accessible for every codec, so skipped rows are decoded
        // into a scratch buffer and discarded.
        var scratch = _mode == Mode.PackedBilevel ? destination : _rawRow!;
        while (_nextRow < row)
        {
            var skipped = tiff.ReadScanline(scratch, 0, _nextRow, 0);
            _nextRow++;
            if (!skipped && _stopOnError)
                throw TiffSupport.Failure(tiff, "Cannot decode a TIFF scanline.");
        }

        var ok = tiff.ReadScanline(scratch, 0, row, 0);
        _nextRow = row + 1;
        if (!ok)
        {
            if (_stopOnError)
                throw TiffSupport.Failure(tiff, "Cannot decode a TIFF scanline.");
            return false;
        }

        if (_mode == Mode.Scalar)
            TiffSampleConverter.Convert(scratch.AsSpan(0, Width * _bytesPerSample), destination.AsSpan(0, Width),
                _kind, _invert, _floatBlack, _floatScale);
        return true;
    }

    public void Dispose()
    {
        var tiff = _tiff;
        var raw = _rawRow;
        var pixels = _fallbackPixels;
        _tiff = null;
        _rawRow = null;
        _fallbackPixels = null;
        _mode = Mode.Closed;
        try
        {
            tiff?.Dispose();
        }
        finally
        {
            if (raw is not null)
                ArrayPool<byte>.Shared.Return(raw, true);
            if (pixels is not null)
                ArrayPool<byte>.Shared.Return(pixels, true);
        }
    }
}
