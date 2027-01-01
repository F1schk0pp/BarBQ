using BarBQ.ImageDecoder;
using BarBQ.ImageDecoder.TiffImageDecoder;

namespace BarBQ.BarcodeDecoder;

// Decoder settings a scanner hands to its row reader. A reader uses the part that concerns it.
public readonly struct RowReaderOptions(LibTiffDecoderOptions tiff, SkiaDecoderOptions skia)
{
    public LibTiffDecoderOptions Tiff { get; } = tiff;
    public SkiaDecoderOptions Skia { get; } = skia;

    public static RowReaderOptions Default => new(LibTiffDecoderOptions.Default, SkiaDecoderOptions.Default);

    public RowReaderOptions() : this(LibTiffDecoderOptions.Default, SkiaDecoderOptions.Default)
    {
    }
}
