using BarBQ.BarcodeDecoder;

namespace BarBQ;

// Scanner settings of one scan.
internal readonly record struct ScanSettings(
    int GroupCapacity,
    ScanGroupingOptions Grouping,
    int RowStep,
    int MinimumContrast,
    CancellationToken CancellationToken);

public sealed class BarcodeScan<TReader> where TReader : struct, IRasterRowReader<TReader>
{
    private readonly Stream _stream;
    private readonly BarcodeOptionSet _optionSet;
    private readonly ScanSettings _settings;
    private readonly RowReaderOptions _readerOptions;
    private int _started;

    internal BarcodeScan(Stream stream, in BarcodeOptionSet optionSet, in ScanSettings settings, in RowReaderOptions readerOptions)
    {
        _stream = stream;
        _optionSet = optionSet;
        _settings = settings;
        _readerOptions = readerOptions;
    }

    public BarcodeEnumerator<TReader> GetEnumerator()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A barcode scan can only be enumerated once.");

        _settings.CancellationToken.ThrowIfCancellationRequested();

        var reader = TReader.Open(_stream, in _readerOptions, _settings.CancellationToken);
        StreamingRuns<TReader> source;
        try
        {
            source = new StreamingRuns<TReader>(reader, _settings.MinimumContrast);
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        return new BarcodeEnumerator<TReader>(
            new ScanSession<StreamingRuns<TReader>>(source, in _optionSet, in _settings));
    }
}

// Scan of an image in memory. It reads the caller's pixels, which must stay unchanged until the loop ends.
public readonly ref struct ImageBufferScan
{
    private readonly ImageBuffer _image;
    private readonly BarcodeOptionSet _optionSet;
    private readonly ScanSettings _settings;

    internal ImageBufferScan(ImageBuffer image, scoped in BarcodeOptionSet optionSet, scoped in ScanSettings settings)
    {
        _image = image;
        _optionSet = optionSet;
        _settings = settings;
    }

    public ImageBufferEnumerator GetEnumerator()
        => new(new ScanSession<ImageBufferRuns>(
            new ImageBufferRuns(_image, _settings.MinimumContrast), in _optionSet, in _settings));
}
