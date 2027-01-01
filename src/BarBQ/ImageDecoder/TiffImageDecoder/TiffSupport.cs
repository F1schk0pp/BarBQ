using BitMiracle.LibTiff.Classic;

namespace BarBQ.ImageDecoder.TiffImageDecoder;

public static class TiffSupport
{
    // Base TiffStream performs the Stream reads, seeks and size queries; only Close is changed,
    // so the caller keeps ownership of the input stream.
    public static readonly TiffStream Adapter = new BorrowedTiffStream();

    // Dispose the result; the stream stays open.
    internal static Tiff Open(Stream stream, in LibTiffDecoderOptions options)
    {
        TiffMessages.Install();
        var client = new TiffClient(stream, options.Diagnostics);
        return Tiff.ClientOpen("borrowed-stream", "rB", client, Adapter) ?? throw client.Failure("Cannot open TIFF stream.");
    }

    // An exception with the errors LibTiff reported for this TIFF.
    internal static InvalidDataException Failure(Tiff tiff, string message)
        => (tiff.Clientdata() as TiffClient)?.Failure(message) ?? new InvalidDataException(message);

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
            throw Failure(tiff, "Cannot select the requested TIFF directory.");
    }

    // The client data is a TiffClient, or a plain Stream when the public Adapter is used directly.
    private sealed class BorrowedTiffStream : TiffStream
    {
        private static object Stream(object clientData) => (clientData as TiffClient)?.Stream ?? clientData;

        public override int Read(object clientData, byte[] buffer, int offset, int count)
            => base.Read(Stream(clientData), buffer, offset, count);

        public override long Seek(object clientData, long offset, SeekOrigin origin)
            => base.Seek(Stream(clientData), offset, origin);

        public override long Size(object clientData) => base.Size(Stream(clientData));

        public override void Close(object clientData)
        {
        }
    }
}
