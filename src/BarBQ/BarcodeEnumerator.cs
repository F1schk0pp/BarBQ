namespace BarBQ;

public ref struct BarcodeEnumerator<TReader>
    where TReader : struct, IRasterRowReader<TReader>
{
    private ScanSession<StreamingRuns<TReader>> _session;

    internal BarcodeEnumerator(ScanSession<StreamingRuns<TReader>> session)
    {
        _session = session;
    }

    public readonly BarcodeResult Current => _session.Current;

    public bool MoveNext() => _session.MoveNext();

    public void Dispose() => _session.Dispose();
}

// The same for an image in memory.
public ref struct ImageBufferEnumerator
{
    private ScanSession<ImageBufferRuns> _session;

    internal ImageBufferEnumerator(ScanSession<ImageBufferRuns> session)
    {
        _session = session;
    }

    public readonly BarcodeResult Current => _session.Current;

    public bool MoveNext() => _session.MoveNext();

    public void Dispose() => _session.Dispose();
}

// One running scan: owns the source and the pooled workspace, and releases both at the end, on errors and on Dispose.
internal ref struct ScanSession<TSource>
    where TSource : struct, IRunSource, allows ref struct
{
    private BarcodeScanEnumerator<BarcodeOptionSetDecoder, BarcodeOptionSet, TSource> _inner;
    private readonly BarcodeWorkspace? _workspace;

    // Takes ownership of `source`, also when it throws.
    internal ScanSession(TSource source, scoped in BarcodeOptionSet options, scoped in ScanSettings settings)
    {
        BarcodeWorkspace? workspace = null;
        try
        {
            workspace = BarcodeWorkspace.Rent(source.Width, settings.GroupCapacity, options.ProfileCount);
            _inner = new BarcodeScanEnumerator<BarcodeOptionSetDecoder, BarcodeOptionSet, TSource>(
                source,
                workspace.Runs.AsSpan(0, source.Width + 2),
                workspace.CandidateText.AsSpan(0, BarcodeLimits.MaxTextLength),
                workspace.ResultText.AsSpan(0, BarcodeLimits.MaxTextLength),
                workspace.Groups.AsSpan(0, workspace.GroupCapacity),
                options,
                settings.Grouping,
                settings.RowStep,
                workspace.ProfileRemaining.AsSpan(0, options.ProfileCount),
                settings.CancellationToken);
            _workspace = workspace;
        }
        catch
        {
            source.Dispose();
            workspace?.Dispose();
            throw;
        }
    }

    public readonly BarcodeResult Current
    {
        get
        {
            if (_workspace is null || _workspace.IsDisposed)
                throw new ObjectDisposedException(nameof(BarcodeEnumerator<>));

            return _inner.Current;
        }
    }

    public bool MoveNext()
    {
        if (_workspace is null || _workspace.IsDisposed)
            return false;

        try
        {
            if (_inner.MoveNext())
                return true;

            Dispose();
            return false;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_workspace is null || _workspace.IsDisposed)
            return;

        try
        {
            _inner.Dispose();
        }
        finally
        {
            _workspace.Dispose();
        }
    }
}
