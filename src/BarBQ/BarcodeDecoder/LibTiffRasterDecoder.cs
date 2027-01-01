using System.Buffers;
using BarBQ.ImageDecoder.TiffImageDecoder;
using BitMiracle.LibTiff.Classic;

namespace BarBQ.BarcodeDecoder;

// The decoded pixel array MUST be rented from ArrayPool<byte>.Shared; the receiver returns it to the pool.
public readonly struct RasterImage(
    int width,
    int height,
    int stride,
    SourcePixelFormat format,
    bool blackIsZero,
    byte[] pixels,
    int pixelByteLength)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride { get; } = stride;
    public SourcePixelFormat Format { get; } = format;
    public bool BlackIsZero { get; } = blackIsZero;
    public byte[] Pixels { get; } = pixels;
    public int PixelByteLength { get; } = pixelByteLength;
}

// Struct decoder plug-in: the facade invokes it through a static abstract member, not an object reference.
public interface IRasterDecoder
{
    static abstract RasterImage Decode(Stream stream);
}

// General-purpose, whole-image LibTiff.NET decoder. Any codec LibTiff.NET can decode is accepted.
// Output is packed bilevel for one-bit grayscale, otherwise 8-bit grayscale (color becomes luminance).
public readonly struct LibTiffRasterDecoder : IRasterDecoder
{
    // First directory, default limits. Seeks the supplied stream to byte zero and leaves it open.
    public static RasterImage Decode(Stream stream)
    {
        return Decode(stream, LibTiffDecoderOptions.Default, CancellationToken.None);
    }

    public static RasterImage Decode(Stream stream, in LibTiffDecoderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options.Validate();
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("A readable, seekable stream is required.", nameof(stream));
        cancellationToken.ThrowIfCancellationRequested();
        stream.Position = 0;

        using var tiff = Tiff.ClientOpen("borrowed-stream", "rB", stream, TiffSupport.Adapter)
            ?? throw new InvalidDataException("Cannot open TIFF stream.");

        TiffSupport.SelectDirectory(tiff, in options);
        var info = TiffInfo.Read(tiff);
        if (info.Orientation is >= 5 and <= 8)
            throw new NotSupportedException(
                "Transposed TIFF orientations (5-8) are not supported. Rotate or normalize the image first.");

        if (info is { IsGrayscale: true, Bits: 1, Orientation: 1 })
            return DecodePackedBilevel(tiff, in info, in options, cancellationToken);
        if (info.IsGrayscale &&
            TiffSampleConverter.TryGetKind(info.Bits, TiffSupport.SampleFormat(tiff), out var kind))
            return DecodeScalar(tiff, in info, kind, in options, cancellationToken);
        return DecodeRgba(tiff, in info, in options, cancellationToken);
    }

    // Stored one-bit pixels stay one bit per pixel for every codec.
    private static RasterImage DecodePackedBilevel(Tiff tiff, in TiffInfo info,
        in LibTiffDecoderOptions options, CancellationToken ct)
    {
        var stride = (info.Width + 7) / 8;
        var length64 = (long)stride * info.Height;
        EnsureWithinLimit(length64, 0, in options);
        var length = (int)length64;
        var blackIsZero = info.Photometric == Photometric.MINISBLACK;
        var pixels = ArrayPool<byte>.Shared.Rent(length);
        byte[]? tileBuffer = null;
        try
        {
            if (!options.StopOnError)
                pixels.AsSpan(0, length).Fill(blackIsZero ? (byte)0xFF : (byte)0x00);

            if (!info.IsTiled)
            {
                if (tiff.ScanlineSize() != stride)
                    throw new InvalidDataException("Unexpected TIFF row size.");
                for (var row = 0; row < info.Height; row++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!tiff.ReadScanline(pixels, row * stride, row, 0) && options.StopOnError)
                        throw new InvalidDataException("Cannot decode a TIFF scanline.");
                }
            }
            else
            {
                var (tileWidth, tileLength, across, down) = ReadTiles(tiff, in info);
                var tileBytes = tiff.TileSize();
                var tileRowBytes = tiff.TileRowSize();
                if ((tileWidth + 7) / 8 > tileRowBytes || (long)tileRowBytes * tileLength > tileBytes)
                    throw new InvalidDataException("Unexpected TIFF tile size.");
                EnsureWithinLimit(length64, tileBytes, in options);
                tileBuffer = ArrayPool<byte>.Shared.Rent(tileBytes);
                for (var ty = 0; ty < down; ty++)
                {
                    for (var tx = 0; tx < across; tx++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var read = tiff.ReadEncodedTile(ty * across + tx, tileBuffer, 0, tileBytes);
                        if (!TryAcceptRead(read, tileBytes, in options))
                            continue;
                        int x0 = tx * tileWidth, y0 = ty * tileLength, xByte = x0 >> 3;
                        var copy = Math.Min(tileRowBytes, stride - xByte);
                        var rows = Math.Min(tileLength, info.Height - y0);
                        for (var row = 0; row < rows; row++)
                        {
                            tileBuffer.AsSpan(row * tileRowBytes, copy).CopyTo(pixels.AsSpan((y0 + row) * stride + xByte));
                        }
                    }
                }
            }

            if (!tiff.IsMSB2LSB())
                throw new InvalidDataException("Expected MSB-first decoded pixels.");
            return new RasterImage(info.Width, info.Height, stride, SourcePixelFormat.BilevelPacked,
                blackIsZero, pixels, length);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(pixels, true);
            throw;
        }
        finally
        {
            if (tileBuffer is not null)
                ArrayPool<byte>.Shared.Return(tileBuffer, true);
        }
    }

    // Single-sample grayscale: 8/16/32/64-bit unsigned, signed, or IEEE float (32/64), strips or tiles.
    private static RasterImage DecodeScalar(Tiff tiff, in TiffInfo info, TiffSampleKind kind,
        in LibTiffDecoderOptions options, CancellationToken ct)
    {
        var bytesPerSample = info.Bits / 8;
        var length64 = (long)info.Width * info.Height;
        EnsureWithinLimit(length64, 0, in options);
        var length = (int)length64;
        var invert = info.Photometric == Photometric.MINISWHITE;
        var flipX = info.Orientation is 2 or 3;
        var flipY = info.Orientation is 3 or 4;
        var floatScale = 1.0 / (options.FloatWhiteLevel - options.FloatBlackLevel);
        var pixels = ArrayPool<byte>.Shared.Rent(length);
        byte[]? buffer = null;
        try
        {
            if (!options.StopOnError)
                pixels.AsSpan(0, length).Fill(255);

            if (!info.IsTiled)
            {
                var scanline = tiff.ScanlineSize();
                if (scanline < (long)info.Width * bytesPerSample)
                    throw new InvalidDataException("Unexpected TIFF row size.");
                EnsureWithinLimit(length64, scanline, in options);
                buffer = ArrayPool<byte>.Shared.Rent(scanline);
                for (var y = 0; y < info.Height; y++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!tiff.ReadScanline(buffer, 0, y, 0))
                    {
                        if (options.StopOnError)
                            throw new InvalidDataException("Cannot decode a TIFF scanline.");
                        continue;
                    }

                    var destinationRow = flipY ? info.Height - 1 - y : y;
                    var destination = pixels.AsSpan(destinationRow * info.Width, info.Width);
                    TiffSampleConverter.Convert(buffer.AsSpan(0, info.Width * bytesPerSample), destination,
                        kind, invert, options.FloatBlackLevel, floatScale);
                    if (flipX)
                        destination.Reverse();
                }
            }
            else
            {
                var (tileWidth, tileLength, across, down) = ReadTiles(tiff, in info);
                var tileBytes = tiff.TileSize();
                var tileRowBytes = tiff.TileRowSize();
                if (tileRowBytes < (long)tileWidth * bytesPerSample || (long)tileRowBytes * tileLength > tileBytes)
                    throw new InvalidDataException("Unexpected TIFF tile size.");
                EnsureWithinLimit(length64, tileBytes, in options);
                buffer = ArrayPool<byte>.Shared.Rent(tileBytes);
                for (var ty = 0; ty < down; ty++)
                {
                    for (var tx = 0; tx < across; tx++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var read = tiff.ReadEncodedTile(ty * across + tx, buffer, 0, tileBytes);
                        if (!TryAcceptRead(read, tileBytes, in options))
                            continue;
                        int x0 = tx * tileWidth, y0 = ty * tileLength;
                        var columns = Math.Min(tileWidth, info.Width - x0);
                        var rows = Math.Min(tileLength, info.Height - y0);
                        var destinationColumn = flipX ? info.Width - x0 - columns : x0;
                        for (var row = 0; row < rows; row++)
                        {
                            var sourceRow = y0 + row;
                            var destinationRow = flipY ? info.Height - 1 - sourceRow : sourceRow;
                            var destination = pixels.AsSpan(destinationRow * info.Width + destinationColumn, columns);
                            TiffSampleConverter.Convert(buffer.AsSpan(row * tileRowBytes, columns * bytesPerSample),
                                destination, kind, invert, options.FloatBlackLevel, floatScale);
                            if (flipX)
                                destination.Reverse();
                        }
                    }
                }
            }

            return new RasterImage(info.Width, info.Height, info.Width, SourcePixelFormat.Grayscale8,
                true, pixels, length);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(pixels, true);
            throw;
        }
        finally
        {
            if (buffer is not null)
                ArrayPool<byte>.Shared.Return(buffer, true);
        }
    }

    // Everything LibTiff's RGBA interface accepts: palette, RGB, CMYK, YCbCr, LogLuv, CIELab, alpha,
    // planar, strips/tiles, and 1/2/4/8/16-bit samples.
    // Top-left images are read one strip or one tile at a time, so the 32-bit scratch raster is one strip
    // (or tile) instead of the whole page: about 1.3 MB for 64 rows at 4960 pixels, versus 139 MB for a
    // 600 dpi A4 page. Other orientations keep the whole-image path, which LibTiff orients itself.
    private static RasterImage DecodeRgba(Tiff tiff, in TiffInfo info, in LibTiffDecoderOptions options,
        CancellationToken ct)
    {
        var image = TiffRgbaImage.Create(tiff, options.StopOnError, out var error)
            ?? throw new NotSupportedException("LibTiff cannot convert this TIFF to RGBA: " + error);

        if (info.Orientation != 1)
            return DecodeRgbaWhole(image, in options, ct);

        int width = image.Width, height = image.Height;
        var pixelCount = (long)width * height;
        if (pixelCount <= 0 || pixelCount > Array.MaxLength)
            throw new InvalidDataException("Invalid or oversized TIFF dimensions.");

        int bandWidth, bandHeight;
        if (info.IsTiled)
        {
            (bandWidth, bandHeight, _, _) = ReadTiles(tiff, in info);
        }
        else
        {
            bandWidth = width;
            bandHeight = TiffSupport.Defaulted(tiff, TiffTag.ROWSPERSTRIP);
            if (bandHeight <= 0 || bandHeight > height)
                bandHeight = height; // Missing tag: one strip.
        }

        var bandPixels = (long)bandWidth * bandHeight;
        EnsureWithinLimit(pixelCount, bandPixels * 4, in options);
        var length = (int)pixelCount;
        var alpha = image.Alpha;
        var raster = ArrayPool<int>.Shared.Rent((int)bandPixels);
        var pixels = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            if (!options.StopOnError)
                pixels.AsSpan(0, length).Fill(255);

            if (!info.IsTiled)
            {
                for (var y0 = 0; y0 < height; y0 += bandHeight)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!tiff.ReadRGBAStrip(y0, raster))
                    {
                        if (options.StopOnError)
                            throw new InvalidDataException("LibTiff could not decode a TIFF strip.");
                        continue;
                    }

                    // A strip raster is bottom-up: raster row r holds strip row rows - 1 - r.
                    var rows = Math.Min(bandHeight, height - y0);
                    for (var r = 0; r < rows; r++)
                    {
                        ConvertRgbaRow(raster.AsSpan((rows - 1 - r) * width, width),
                            pixels.AsSpan((y0 + r) * width, width), alpha);
                    }
                }
            }
            else
            {
                for (var y0 = 0; y0 < height; y0 += bandHeight)
                {
                    for (var x0 = 0; x0 < width; x0 += bandWidth)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!tiff.ReadRGBATile(x0, y0, raster))
                        {
                            if (options.StopOnError)
                                throw new InvalidDataException("LibTiff could not decode a TIFF tile.");
                            continue;
                        }

                        // A tile raster is bottom-up over the full tile: raster row tileHeight - 1 - r
                        // holds tile row r, also for clipped edge tiles.
                        var columns = Math.Min(bandWidth, width - x0);
                        var rows = Math.Min(bandHeight, height - y0);
                        for (var r = 0; r < rows; r++)
                        {
                            ConvertRgbaRow(raster.AsSpan((bandHeight - 1 - r) * bandWidth, columns),
                                pixels.AsSpan((y0 + r) * width + x0, columns), alpha);
                        }
                    }
                }
            }

            return new RasterImage(width, height, width, SourcePixelFormat.Grayscale8, true, pixels, length);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(pixels, true);
            throw;
        }
        finally
        {
            // One strip or tile, so clearing it costs little and keeps document pixels out of the pool.
            ArrayPool<int>.Shared.Return(raster, true);
        }
    }

    private static RasterImage DecodeRgbaWhole(TiffRgbaImage image, in LibTiffDecoderOptions options,
        CancellationToken ct)
    {
        int width = image.Width, height = image.Height;
        var pixelCount = (long)width * height;
        if (pixelCount <= 0 || pixelCount > Array.MaxLength)
            throw new InvalidDataException("Invalid or oversized TIFF dimensions.");
        EnsureWithinLimit(pixelCount, pixelCount * 4, in options);
        var length = (int)pixelCount;
        var alpha = image.Alpha;
        var raster = ArrayPool<int>.Shared.Rent(length);
        var pixels = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!image.GetRaster(raster, 0, width, height))
                throw new InvalidDataException("LibTiff could not decode the TIFF image data.");
            ct.ThrowIfCancellationRequested();
            // RGBA rasters have a bottom-left origin; scanner pixels are top-down.
            for (var y = 0; y < height; y++)
            {
                ConvertRgbaRow(raster.AsSpan((height - 1 - y) * width, width), pixels.AsSpan(y * width, width),
                    alpha);
            }

            return new RasterImage(width, height, width, SourcePixelFormat.Grayscale8, true, pixels, length);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(pixels, true);
            throw;
        }
        finally
        {
            // Whole-page intermediate (4 bytes per pixel). Not cleared: zeroing 139 MB for an A4 page at
            // 600 dpi costs more than the decode, and the gray output above is what holds document content.
            ArrayPool<int>.Shared.Return(raster, false);
        }
    }

    private static void ConvertRgbaRow(ReadOnlySpan<int> source, Span<byte> destination, ExtraSample alpha)
    {
        for (var x = 0; x < source.Length; x++)
        {
            destination[x] = ToGray(source[x], alpha);
        }
    }

    private static byte ToGray(int abgr, ExtraSample alpha)
    {
        int r = abgr & 0xFF, g = (abgr >> 8) & 0xFF, b = (abgr >> 16) & 0xFF;
        var luma = (r * 77 + g * 150 + b * 29) >> 8;
        if (alpha is not ExtraSample.ASSOCALPHA and not ExtraSample.UNASSALPHA)
            return (byte)luma;
        var a = abgr >>> 24;
        return alpha == ExtraSample.ASSOCALPHA
            ? (byte)Math.Min(255, luma + 255 - a)
            : (byte)((luma * a + 255 * (255 - a) + 127) / 255);
    }

    private static bool TryAcceptRead(int read, int expected, in LibTiffDecoderOptions options)
    {
        if (read < 0 || (read < expected && options.StopOnError))
            throw new InvalidDataException("Incomplete TIFF tile decode.");
        return read >= expected;
    }

    private static void EnsureWithinLimit(long outputBytes, long temporaryBytes, in LibTiffDecoderOptions options)
    {
        if (outputBytes <= 0 || temporaryBytes < 0 || outputBytes > Array.MaxLength ||
            temporaryBytes > Array.MaxLength || outputBytes + temporaryBytes > options.MaximumDecodedBytes)
            throw new InvalidDataException("Decoded image exceeds the supported byte limit.");
    }

    private static (int Width, int Length, int Across, int Down) ReadTiles(Tiff tiff, in TiffInfo info)
    {
        var tileWidth = TiffSupport.Required(tiff, TiffTag.TILEWIDTH);
        var tileLength = TiffSupport.Required(tiff, TiffTag.TILELENGTH);
        if (tileWidth <= 0 || tileLength <= 0)
            throw new InvalidDataException("Invalid TIFF tile dimensions.");
        var across = (int)(((long)info.Width + tileWidth - 1) / tileWidth);
        var down = (int)(((long)info.Height + tileLength - 1) / tileLength);
        if ((long)across * down != tiff.NumberOfTiles())
            throw new InvalidDataException("Unexpected TIFF tile count.");
        return (tileWidth, tileLength, across, down);
    }
}
