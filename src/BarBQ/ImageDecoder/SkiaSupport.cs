using System.Runtime.Intrinsics;
using SkiaSharp;

namespace BarBQ.ImageDecoder;

internal static class SkiaSupport
{
    // Opens a codec over the caller's stream WITHOUT taking ownership of it: the managed stream wrapper is
    // created with disposeManagedStream = false, and the codec owns (and disposes) only the native wrapper.
    // Dispose the returned codec; never dispose the stream passed in.
    public static SKCodec OpenCodec(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("A readable, seekable stream is required.", nameof(stream));
        stream.Position = 0;
        var skiaStream = new SKManagedStream(stream, false);
        var codec = SKCodec.Create(skiaStream, out var result);
        return codec ?? throw new InvalidDataException("Unsupported or corrupt image: " + result + ".");
    }

    // Gray sources decode to Gray8; everything else decodes to RGBA (premultiplied unless fully opaque).
    public static SKImageInfo DestinationInfo(SKImageInfo source)
    {
        return source.ColorType == SKColorType.Gray8
            ? source.WithColorType(SKColorType.Gray8).WithAlphaType(SKAlphaType.Opaque)
            : source.WithColorType(SKColorType.Rgba8888)
                    .WithAlphaType(source.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
    }

    public static void Require(SKCodecResult result, bool stopOnError)
    {
        if (result == SKCodecResult.Success)
            return;
        if (result == SKCodecResult.IncompleteInput && !stopOnError)
            return;
        throw new InvalidDataException("Cannot decode the image: " + result + ".");
    }

    // RGBA bytes (R, G, B, A in memory) to 8-bit luminance. Premultiplied alpha is composited onto white.
    public static void ConvertRow(ReadOnlySpan<byte> source, Span<byte> destination, bool rgba, bool opaque)
    {
        if (!rgba)
        {
            source[..destination.Length].CopyTo(destination);
            return;
        }

        var x = 0;
        if (opaque && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated)
            x = LumaOpaque(source, destination);
        for (; x < destination.Length; x++)
        {
            var p = x * 4;
            var luma = (source[p] * 77 + source[p + 1] * 150 + source[p + 2] * 29) >> 8;
            destination[x] = opaque ? (byte)luma : (byte)Math.Min(255, luma + 255 - source[p + 3]);
        }
    }

    // 16 pixels per iteration: four vectors of four RGBA pixels, narrowed to one vector of 16 bytes.
    private static int LumaOpaque(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        var x = 0;
        for (; x + 16 <= destination.Length; x += 16)
        {
            var p = x * 4;
            var l0 = Luma(Vector128.Create(source.Slice(p, 16)).AsUInt32());
            var l1 = Luma(Vector128.Create(source.Slice(p + 16, 16)).AsUInt32());
            var l2 = Luma(Vector128.Create(source.Slice(p + 32, 16)).AsUInt32());
            var l3 = Luma(Vector128.Create(source.Slice(p + 48, 16)).AsUInt32());
            var packed = Vector128.Narrow(Vector128.Narrow(l0, l1), Vector128.Narrow(l2, l3));
            packed.CopyTo(destination.Slice(x, 16));
        }

        return x; // The scalar loop finishes the remaining pixels.
    }

    private static Vector128<uint> Luma(Vector128<uint> pixels)
    {
        var mask = Vector128.Create(0xFFu);
        var r = pixels & mask;
        var g = Vector128.ShiftRightLogical(pixels, 8) & mask;
        var b = Vector128.ShiftRightLogical(pixels, 16) & mask;
        return Vector128.ShiftRightLogical(r * 77u + g * 150u + b * 29u, 8);
    }

    public static bool SwapsAxes(SKEncodedOrigin origin)
    {
        return origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
    }

    // Writes the upright image into destination (displayWidth * displayHeight bytes).
    // The orientation is resolved once. Mirror cases are whole-row copies (with a vectorized Reverse);
    // transposed cases walk the destination with a constant stride.
    public static void Orient(ReadOnlySpan<byte> source, int width, int height, SKEncodedOrigin origin,
        Span<byte> destination)
    {
        if (!SwapsAxes(origin))
        {
            var flipX = origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomRight;
            var flipY = origin is SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft;
            for (var y = 0; y < height; y++)
            {
                var target = destination.Slice((flipY ? height - 1 - y : y) * width, width);
                source.Slice(y * width, width).CopyTo(target);
                if (flipX)
                    target.Reverse();
            }

            return;
        }

        // Display width is the source height. Destination index = start + x * xStep + y * yStep.
        int start, xStep, yStep;
        switch (origin)
        {
            case SKEncodedOrigin.LeftTop: // dx = y, dy = x
                start = 0;
                xStep = height;
                yStep = 1;
                break;
            case SKEncodedOrigin.RightTop: // dx = h - 1 - y, dy = x
                start = height - 1;
                xStep = height;
                yStep = -1;
                break;
            case SKEncodedOrigin.RightBottom: // dx = h - 1 - y, dy = w - 1 - x
                start = (width - 1) * height + height - 1;
                xStep = -height;
                yStep = -1;
                break;
            default: // LeftBottom: dx = y, dy = w - 1 - x
                start = (width - 1) * height;
                xStep = -height;
                yStep = 1;
                break;
        }

        for (var y = 0; y < height; y++)
        {
            var row = source.Slice(y * width, width);
            var index = start + y * yStep;
            for (var x = 0; x < row.Length; x++)
            {
                destination[index] = row[x];
                index += xStep;
            }
        }
    }
}
