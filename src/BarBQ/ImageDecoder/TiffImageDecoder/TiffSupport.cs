using BitMiracle.LibTiff.Classic;

namespace BarBQ.ImageDecoder.TiffImageDecoder;

public static class TiffSupport
{
    // Base TiffStream performs the Stream reads, seeks and size queries; only Close is changed,
    // so the caller keeps ownership of the input stream.
    public static readonly TiffStream Adapter = new BorrowedTiffStream();

    public static int Required(Tiff tiff, TiffTag tag)
    {
        var values = tiff.GetField(tag);
        if (values is null || values.Length == 0)
            throw new InvalidDataException("Missing required TIFF tag.");
        return values[0].ToInt();
    }

    public static int Defaulted(Tiff tiff, TiffTag tag)
    {
        var values = tiff.GetFieldDefaulted(tag);
        if (values is null || values.Length == 0)
            throw new InvalidDataException("Missing TIFF tag or default.");
        return values[0].ToInt();
    }

    // 1 = unsigned, 2 = signed, 3 = IEEE float.
    public static int SampleFormat(Tiff tiff)
    {
        return Defaulted(tiff, TiffTag.SAMPLEFORMAT);
    }

    public static void SelectDirectory(Tiff tiff, in LibTiffDecoderOptions options)
    {
        if (options.DirectoryIndex == 0)
            return;
        if (options.DirectoryIndex >= tiff.NumberOfDirectories())
            throw new ArgumentOutOfRangeException(nameof(options),
                "The TIFF does not contain the requested directory.");
        if (!tiff.SetDirectory((short)options.DirectoryIndex))
            throw new InvalidDataException("Cannot select the requested TIFF directory.");
    }

    private sealed class BorrowedTiffStream : TiffStream
    {
        public override void Close(object clientData)
        {
        }
    }
}
