using System.Buffers.Binary;
using BitMiracle.LibTiff.Classic;
using SkiaSharp;

namespace Tests;

// Encodes rendered pages in memory. Bilevel formats threshold at 128.
internal static class PageEncoder
{
    public static byte[] Png(GrayPage page) => Skia(page, SKColorType.Gray8, SKEncodedImageFormat.Png, 100);

    // Four channels with alpha: exercises the colour path that the grayscale PNG skips.
    public static byte[] PngRgba(GrayPage page) => Skia(page, SKColorType.Rgba8888, SKEncodedImageFormat.Png, 100);

    public static byte[] Jpeg(GrayPage page, int quality = 90)
        => Skia(page, SKColorType.Rgba8888, SKEncodedImageFormat.Jpeg, quality);

    // Uncompressed 1-bit BMP, stored bottom-up as scanner software writes it. Skia has no BMP encoder.
    public static byte[] Bmp(GrayPage page)
    {
        const int headerSize = 14 + 40 + 8;
        var stride = (page.Width + 31) / 32 * 4;
        var file = new byte[headerSize + stride * page.Height];
        var header = file.AsSpan(0, headerSize);

        "BM"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[2..], file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header[10..], headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[14..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(header[18..], page.Width);
        BinaryPrimitives.WriteInt32LittleEndian(header[22..], page.Height);
        BinaryPrimitives.WriteInt16LittleEndian(header[26..], 1); // planes
        BinaryPrimitives.WriteInt16LittleEndian(header[28..], 1); // bits per pixel
        BinaryPrimitives.WriteInt32LittleEndian(header[34..], stride * page.Height);
        BinaryPrimitives.WriteInt32LittleEndian(header[46..], 2); // palette entries: 0 = black, 1 = white
        header[58..61].Fill(255);

        for (var y = 0; y < page.Height; y++)
            Pack(page, y, file.AsSpan(headerSize + (page.Height - 1 - y) * stride, stride), setForInk: false);

        return file;
    }

    // Single-sample bilevel TIFF, white is zero. rowsPerStrip 0 stores the page as one strip.
    public static byte[] TiffBilevel(GrayPage page, Compression compression, int rowsPerStrip = 0)
    {
        return WriteTiff(page, compression, rowsPerStrip, tiff =>
        {
            tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);

            var row = new byte[(page.Width + 7) / 8];
            for (var y = 0; y < page.Height; y++)
            {
                Pack(page, y, row, setForInk: true);
                WriteRow(tiff, row, y);
            }
        });
    }

    public static byte[] TiffJpeg(GrayPage page)
    {
        return WriteTiff(page, Compression.JPEG, 880, tiff =>
        {
            tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 3);
            tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);

            var row = new byte[page.Width * 3];
            for (var y = 0; y < page.Height; y++)
            {
                for (var x = 0; x < page.Width; x++)
                    row.AsSpan(x * 3, 3).Fill(page.Pixels[y * page.Width + x]);

                WriteRow(tiff, row, y);
            }
        });
    }

    // One uncompressed 8-bit directory per page.
    public static byte[] TiffPages(params GrayPage[] pages)
    {
        using var stream = new MemoryStream();
        using (var tiff = Tiff.ClientOpen("generated", "w", stream, new KeepOpenStream())
                          ?? throw new InvalidOperationException("Cannot create the TIFF."))
        {
            foreach (var page in pages)
            {
                tiff.SetField(TiffTag.IMAGEWIDTH, page.Width);
                tiff.SetField(TiffTag.IMAGELENGTH, page.Height);
                tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
                tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
                tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISBLACK);
                tiff.SetField(TiffTag.ROWSPERSTRIP, page.Height);

                for (var y = 0; y < page.Height; y++)
                    WriteRow(tiff, page.Pixels.AsSpan(y * page.Width, page.Width).ToArray(), y);

                tiff.WriteDirectory();
            }
        }

        return stream.ToArray();
    }

    private static byte[] WriteTiff(GrayPage page, Compression compression, int rowsPerStrip, Action<Tiff> write)
    {
        using var stream = new MemoryStream();
        using (var tiff = Tiff.ClientOpen("generated", "w", stream, new KeepOpenStream())
                          ?? throw new InvalidOperationException("Cannot create the TIFF."))
        {
            tiff.SetField(TiffTag.IMAGEWIDTH, page.Width);
            tiff.SetField(TiffTag.IMAGELENGTH, page.Height);
            tiff.SetField(TiffTag.COMPRESSION, compression);
            tiff.SetField(TiffTag.ORIENTATION, Orientation.TOPLEFT);
            tiff.SetField(TiffTag.ROWSPERSTRIP, rowsPerStrip == 0 ? page.Height : rowsPerStrip);
            write(tiff);
        }

        return stream.ToArray();
    }

    private static void WriteRow(Tiff tiff, byte[] row, int y)
    {
        if (!tiff.WriteScanline(row, y))
            throw new InvalidOperationException($"Cannot encode TIFF row {y}.");
    }

    private static void Pack(GrayPage page, int y, Span<byte> row, bool setForInk)
    {
        row.Clear();
        var pixels = page.Pixels.AsSpan(y * page.Width, page.Width);

        for (var x = 0; x < pixels.Length; x++)
        {
            if (pixels[x] < 128 == setForInk)
                row[x >> 3] |= (byte)(0x80 >> (x & 7));
        }
    }

    private static byte[] Skia(GrayPage page, SKColorType color, SKEncodedImageFormat format, int quality)
    {
        using var gray = new SKBitmap(page.Width, page.Height, SKColorType.Gray8, SKAlphaType.Opaque);
        var target = gray.GetPixelSpan();
        for (var y = 0; y < page.Height; y++)
            page.Pixels.AsSpan(y * page.Width, page.Width).CopyTo(target[(y * gray.RowBytes)..]);

        // Unpremul keeps the alpha channel in the PNG; an opaque bitmap would be written as RGB.
        using var converted = color == SKColorType.Gray8 ? null
            : new SKBitmap(page.Width, page.Height, color, SKAlphaType.Unpremul);
        if (converted is not null)
        {
            using var pixmap = gray.PeekPixels();
            if (!pixmap.ReadPixels(converted.Info, converted.GetPixels(), converted.RowBytes))
                throw new InvalidOperationException("Cannot convert the page.");
        }

        using var stream = new MemoryStream();
        if (!(converted ?? gray).Encode(stream, format, quality))
            throw new InvalidOperationException($"Cannot encode the page as {format}.");

        return stream.ToArray();
    }

    // Tiff.Dispose closes its stream by default, before the bytes can be read.
    private sealed class KeepOpenStream : TiffStream
    {
        public override void Close(object clientData)
        {
        }
    }
}
