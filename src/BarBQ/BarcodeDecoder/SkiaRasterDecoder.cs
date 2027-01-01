using System.Buffers;
using BarBQ.ImageDecoder;
using SkiaSharp;

namespace BarBQ.BarcodeDecoder;

// Whole-image Skia decoder (JPEG, PNG, WebP, GIF first frame, BMP, ... depending on the native build).
// Output is always 8-bit grayscale, upright (EXIF origin applied) unless disabled in the options.
public readonly struct SkiaRasterDecoder : IRasterDecoder
{
    public static RasterImage Decode(Stream stream)
    {
        return Decode(stream, SkiaDecoderOptions.Default);
    }

    public static RasterImage Decode(Stream stream, in SkiaDecoderOptions options)
    {
        options.Validate();
        using var codec = SkiaSupport.OpenCodec(stream);
        var info = codec.Info;
        var origin = options.ApplyOrientation ? codec.EncodedOrigin : SKEncodedOrigin.TopLeft;
        var destination = SkiaSupport.DestinationInfo(info);
        var rgba = destination.ColorType != SKColorType.Gray8;
        var opaque = destination.AlphaType == SKAlphaType.Opaque;
        var rotate = origin != SKEncodedOrigin.TopLeft;
        var width = info.Width;
        var height = info.Height;

        var pixelCount = (long)width * height;
        if (pixelCount <= 0 || pixelCount > Array.MaxLength)
            throw new InvalidDataException("Invalid or oversized image dimensions.");
        var rawBytes = rgba ? pixelCount * 4 : 0;
        var orientedBytes = rotate ? pixelCount : 0;
        if (rawBytes > Array.MaxLength || pixelCount + rawBytes + orientedBytes > options.MaximumDecodedBytes)
            throw new InvalidDataException("Decoded image exceeds the supported byte limit.");

        var length = (int)pixelCount;
        var output = ArrayPool<byte>.Shared.Rent(length);
        byte[]? raw = null;
        byte[]? upright = null;
        try
        {
            // Gray pixels are produced in this buffer; it is the output itself unless a transform follows.
            var gray = rotate ? upright = ArrayPool<byte>.Shared.Rent(length) : output;
            if (!rgba)
            {
                SkiaSupport.Require(codec.GetPixels(destination, gray), options.StopOnError);
            }
            else
            {
                raw = ArrayPool<byte>.Shared.Rent((int)rawBytes);
                SkiaSupport.Require(codec.GetPixels(destination, raw), options.StopOnError);
                var rowBytes = width * 4;
                for (var y = 0; y < height; y++)
                {
                    SkiaSupport.ConvertRow(raw.AsSpan(y * rowBytes, rowBytes), gray.AsSpan(y * width, width), true,
                        opaque);
                }
            }

            if (rotate)
                SkiaSupport.Orient(gray.AsSpan(0, length), width, height, origin, output.AsSpan(0, length));

            var displayWidth = SkiaSupport.SwapsAxes(origin) ? height : width;
            var displayHeight = SkiaSupport.SwapsAxes(origin) ? width : height;
            return new RasterImage(displayWidth, displayHeight, displayWidth, SourcePixelFormat.Grayscale8,
                true, output, length);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(output, true);
            throw;
        }
        finally
        {
            if (raw is not null)
                ArrayPool<byte>.Shared.Return(raw, true);
            if (upright is not null)
                ArrayPool<byte>.Shared.Return(upright, true);
        }
    }
}
