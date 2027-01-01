using System.Buffers;
using System.Runtime.InteropServices;
using BarBQ.ImageDecoder;
using SkiaSharp;

namespace BarBQ.BarcodeDecoder;

// Streams a non-TIFF image one scanline at a time through Skia's scanline decoder.
// Streamed: top-down scanline order and an upright (TopLeft) origin. Everything else (bottom-up BMP,
// EXIF-rotated photos, codecs without scanline decoding) falls back to SkiaRasterDecoder.
// The output is 8-bit grayscale. Mutable struct: keep exactly one live copy and dispose it once.
public struct SkiaRowReader : IRasterRowReader<SkiaRowReader>
{
    private enum Mode : byte
    {
        Closed,
        StreamingGray,
        StreamingColor,
        Fallback
    }

    private Mode _mode;
    private SKCodec? _codec;
    private byte[]? _decodedRow; // pinned: Skia writes one decoded row here
    private nint _decodedRowAddress;
    private byte[]? _fallbackPixels;
    private int _decodedRowBytes;
    private int _fallbackStride;
    private int _nextRow;
    private bool _opaque;
    private bool _stopOnError;

    public int Width { get; private init; }
    public int Height { get; private init; }
    public readonly SourcePixelFormat Format => SourcePixelFormat.Grayscale8;
    public readonly bool BlackIsZero => true;
    public readonly int RowByteLength => Width;

    // false when the image had to be decoded in full (fallback).
    public readonly bool IsStreaming => _mode is Mode.StreamingGray or Mode.StreamingColor;

    public static SkiaRowReader Open(Stream stream)
    {
        return Open(stream, SkiaDecoderOptions.Default);
    }

    // Skia decodes a whole image in one native call, so only streamed images can be cancelled while they are read.
    public static SkiaRowReader Open(Stream stream, in RowReaderOptions options, CancellationToken cancellationToken)
        => Open(stream, options.Skia);

    public static SkiaRowReader Open(Stream stream, in SkiaDecoderOptions options)
    {
        options.Validate();
        var codec = SkiaSupport.OpenCodec(stream);
        try
        {
            var info = codec.Info;
            BarcodeLimits.EnsureImageWidth(info.Width);
            var origin = options.ApplyOrientation ? codec.EncodedOrigin : SKEncodedOrigin.TopLeft;
            if (origin == SKEncodedOrigin.TopLeft && codec.ScanlineOrder == SKCodecScanlineOrder.TopDown)
            {
                var destination = SkiaSupport.DestinationInfo(info);
                if (codec.StartScanlineDecode(destination) == SKCodecResult.Success)
                {
                    var rgba = destination.ColorType != SKColorType.Gray8;
                    var rowBytes = destination.RowBytes;
                    // Skia's scanline API takes a raw address, so the single row buffer is pinned (POH).
                    var decodedRow = GC.AllocateUninitializedArray<byte>(rowBytes, true);
                    return new SkiaRowReader
                    {
                        _mode = rgba ? Mode.StreamingColor : Mode.StreamingGray,
                        _codec = codec,
                        _decodedRow = decodedRow,
                        _decodedRowAddress = Marshal.UnsafeAddrOfPinnedArrayElement(decodedRow, 0),
                        _decodedRowBytes = rowBytes,
                        _opaque = destination.AlphaType == SKAlphaType.Opaque,
                        _stopOnError = options.StopOnError,
                        Width = info.Width,
                        Height = info.Height
                    };
                }
            }
        }
        catch
        {
            codec.Dispose();
            throw;
        }

        codec.Dispose();
        var image = SkiaRasterDecoder.Decode(stream, in options);
        return new SkiaRowReader
        {
            _mode = Mode.Fallback,
            _fallbackPixels = image.Pixels,
            _fallbackStride = image.Stride,
            Width = image.Width,
            Height = image.Height
        };
    }

    public bool TryReadRow(int row, byte[] destination)
    {
        if ((uint)row >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(row));
        ArgumentNullException.ThrowIfNull(destination);
        if (destination.Length < Width)
            throw new ArgumentException("Destination row is too small.", nameof(destination));

        if (_mode == Mode.Fallback)
        {
            var pixels = _fallbackPixels ?? throw new ObjectDisposedException(nameof(SkiaRowReader));
            pixels.AsSpan(row * _fallbackStride, Width).CopyTo(destination);
            return true;
        }

        var codec = _codec ?? throw new ObjectDisposedException(nameof(SkiaRowReader));
        var decodedRow = _decodedRow!;
        if (row < _nextRow)
            throw new InvalidOperationException("Rows must be requested in increasing order.");

        if (row > _nextRow)
        {
            if (!codec.SkipScanlines(row - _nextRow))
                return Fail();
            _nextRow = row;
        }

        var decoded = codec.GetScanlines(_decodedRowAddress, 1, _decodedRowBytes);
        _nextRow = row + 1;
        if (decoded != 1)
            return Fail();

        SkiaSupport.ConvertRow(decodedRow, destination.AsSpan(0, Width), _mode == Mode.StreamingColor, _opaque);
        return true;
    }

    private readonly bool Fail()
    {
        return _stopOnError ? throw new InvalidDataException("Cannot decode an image scanline.") : false;
    }

    public void Dispose()
    {
        var codec = _codec;
        var pixels = _fallbackPixels;
        _codec = null;
        _decodedRow = null;
        _decodedRowAddress = nint.Zero;
        _fallbackPixels = null;
        _mode = Mode.Closed;
        try
        {
            codec?.Dispose();
        }
        finally
        {
            if (pixels is not null)
                ArrayPool<byte>.Shared.Return(pixels, true);
        }
    }
}
