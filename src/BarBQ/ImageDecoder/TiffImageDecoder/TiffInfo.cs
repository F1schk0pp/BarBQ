using BitMiracle.LibTiff.Classic;

namespace BarBQ.ImageDecoder.TiffImageDecoder;

internal readonly record struct TiffInfo(
    int Width,
    int Height,
    int Bits,
    int Samples,
    Photometric Photometric,
    int Orientation,
    bool IsTiled)
{
    public bool IsGrayscale =>
        Samples == 1 && Photometric is Photometric.MINISBLACK or Photometric.MINISWHITE;

    public static TiffInfo Read(Tiff tiff)
    {
        var width = TiffSupport.Required(tiff, TiffTag.IMAGEWIDTH);
        var height = TiffSupport.Required(tiff, TiffTag.IMAGELENGTH);
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("Invalid TIFF dimensions.");
        var orientation = TiffSupport.Defaulted(tiff, TiffTag.ORIENTATION);
        if (orientation is < 1 or > 8)
            orientation = 1;
        return new TiffInfo(width, height,
            TiffSupport.Defaulted(tiff, TiffTag.BITSPERSAMPLE),
            TiffSupport.Defaulted(tiff, TiffTag.SAMPLESPERPIXEL),
            (Photometric)TiffSupport.Required(tiff, TiffTag.PHOTOMETRIC),
            orientation, tiff.IsTiled());
    }
}
