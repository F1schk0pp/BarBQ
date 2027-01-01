using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

namespace BarBQ;

public sealed class BarcodeReaderBuilder
{
    private readonly List<BarcodeOptionProfile> _profiles = [];

    public BarcodeReaderBuilder AddItf25()
    {
        return AddItf25(new Itf25Options());
    }

    public BarcodeReaderBuilder AddItf25(Itf25Options options)
    {
        _profiles.Add(options);
        return this;
    }

    public BarcodeReaderBuilder AddItf25(Action<Itf25OptionsBuilder> configure)
    {
        var builder = new Itf25OptionsBuilder();
        configure(builder);
        return AddItf25(builder.Build());
    }

    public BarcodeReaderBuilder AddCode128()
    {
        return AddCode128(new Code128Options());
    }

    public BarcodeReaderBuilder AddCode128(Code128Options options)
    {
        _profiles.Add(options);
        return this;
    }

    public BarcodeReaderBuilder AddCode128(Action<Code128OptionsBuilder> configure)
    {
        var builder = new Code128OptionsBuilder();
        configure(builder);
        return AddCode128(builder.Build());
    }

    public BarcodeReaderBuilder AddCode39()
    {
        return AddCode39(new Code39Options());
    }

    public BarcodeReaderBuilder AddCode39(Code39Options options)
    {
        _profiles.Add(options);
        return this;
    }

    public BarcodeReaderBuilder AddCode39(Action<Code39OptionsBuilder> configure)
    {
        var builder = new Code39OptionsBuilder();
        configure(builder);
        return AddCode39(builder.Build());
    }

    public BarcodeReaderBuilder AddEan13()
    {
        return AddEan13(new Ean13Options());
    }

    public BarcodeReaderBuilder AddEan13(Ean13Options options)
    {
        _profiles.Add(options);
        return this;
    }

    public BarcodeReaderBuilder AddEan13(Action<Ean13OptionsBuilder> configure)
    {
        var builder = new Ean13OptionsBuilder();
        configure(builder);
        return AddEan13(builder.Build());
    }

    public BarcodeReaderBuilder AddPatchCode()
    {
        return AddPatchCode(new PatchCodeOptions());
    }

    public BarcodeReaderBuilder AddPatchCode(PatchCodeOptions options)
    {
        _profiles.Add(options);
        return this;
    }

    public BarcodeReaderBuilder AddPatchCode(Action<PatchCodeOptionsBuilder> configure)
    {
        var builder = new PatchCodeOptionsBuilder();
        configure(builder);
        return AddPatchCode(builder.Build());
    }

    public BarcodeReaderConfiguration Build()
    {
        ThrowIfEmpty();
        return new BarcodeReaderConfiguration(new BarcodeScanner(), _profiles);
    }

    public BarcodeReaderConfiguration Build(BarcodeScannerOptions barcodeScannerOptions)
    {
        ThrowIfEmpty();
        return new BarcodeReaderConfiguration(new BarcodeScanner(barcodeScannerOptions), _profiles);
    }

    public BarcodeReaderConfiguration Build(BarcodeScanner barcodeScanner)
    {
        ThrowIfEmpty();
        ArgumentNullException.ThrowIfNull(barcodeScanner);

        return new BarcodeReaderConfiguration(barcodeScanner, _profiles);
    }

    public BarcodeReaderConfiguration<TReader> Build<TReader>(BarcodeScanner<TReader> barcodeScanner)
        where TReader : struct, IRasterRowReader<TReader>
    {
        ThrowIfEmpty();
        ArgumentNullException.ThrowIfNull(barcodeScanner);

        return new BarcodeReaderConfiguration<TReader>(barcodeScanner, _profiles);
    }

    private void ThrowIfEmpty()
    {
        if (_profiles.Count == 0)
            throw new InvalidOperationException("Add at least one barcode type before calling Build().");
    }
}

public class BarcodeReaderConfiguration<TReader>
    where TReader : struct, IRasterRowReader<TReader>
{
    private readonly BarcodeScanner<TReader> _barcodeScanner;
    private readonly BarcodeOptionProfile[] _profiles;

    internal BarcodeReaderConfiguration(BarcodeScanner<TReader> barcodeScanner, IEnumerable<BarcodeOptionProfile> profiles)
    {
        _barcodeScanner = barcodeScanner;
        _profiles = [.. profiles];
    }

    public BarcodeScan<TReader> Enumerate(Stream imageStream, CancellationToken cancellationToken = default)
        => _barcodeScanner.Enumerate(imageStream, cancellationToken, _profiles);

    public ImageBufferScan Enumerate(ImageBuffer image, CancellationToken cancellationToken = default)
        => _barcodeScanner.Enumerate(image, cancellationToken, _profiles);

    public IReadOnlyList<ManagedBarcodeResult> Scan(Stream imageStream, CancellationToken cancellationToken = default)
        => _barcodeScanner.Scan(imageStream, cancellationToken, _profiles);

    public IReadOnlyList<ManagedBarcodeResult> Scan(ImageBuffer image, CancellationToken cancellationToken = default)
        => _barcodeScanner.Scan(image, cancellationToken, _profiles);

    public static implicit operator ReadOnlySpan<BarcodeOptionProfile>(
        BarcodeReaderConfiguration<TReader> configuration) => configuration._profiles;
}

public class BarcodeReaderConfiguration : BarcodeReaderConfiguration<ImageRowReader>
{
    internal BarcodeReaderConfiguration(BarcodeScanner barcodeScanner, IEnumerable<BarcodeOptionProfile> profiles)
        : base(barcodeScanner, profiles) { }
}