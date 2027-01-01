namespace BarBQ;

public sealed class BarcodeScan<TReader> where TReader : struct, IRasterRowReader<TReader>
{
    private readonly Stream _stream;
    private readonly BarcodeOptionSet _optionSet;
    private readonly int _groupCapacity;
    private readonly int _rowStep;
    private readonly ScanGroupingOptions _grouping;
    private readonly int _minimumContrast;
    private int _started;

    internal BarcodeScan(Stream stream, BarcodeOptionSet optionSet, int groupCapacity,
        ScanGroupingOptions grouping, int rowStep, int minimumContrast)
    {
        _minimumContrast = minimumContrast;
        _stream = stream;
        _optionSet = optionSet;
        _groupCapacity = groupCapacity;
        _grouping = grouping;
        _rowStep = rowStep;
    }

    public BarcodeEnumerator<TReader> GetEnumerator()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A barcode scan can only be enumerated once.");

        var reader = TReader.Open(_stream);
        StreamingRuns<TReader> source;
        try
        {
            source = new StreamingRuns<TReader>(reader, _minimumContrast);
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        BarcodeWorkspace workspace;
        try
        {
            workspace = BarcodeWorkspace.Rent(source.Width, _groupCapacity, _optionSet.ProfileCount);
        }
        catch
        {
            source.Dispose();
            throw;
        }

        try
        {
            return new BarcodeEnumerator<TReader>(source, workspace, in _optionSet, _grouping, _rowStep);
        }
        catch
        {
            source.Dispose();
            workspace.Dispose();
            throw;
        }
    }
}
