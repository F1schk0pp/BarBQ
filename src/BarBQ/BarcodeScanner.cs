using System.Runtime.CompilerServices;
using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.TwoOfFiveInterleaved;
using BarBQ.ImageDecoder;
using BarBQ.ImageDecoder.TiffImageDecoder;

namespace BarBQ;

public readonly struct BarcodeOptionProfile(BarcodeSymbology symbology, IBarcodeOption options)
{
    public BarcodeSymbology Symbology { get; } = symbology;
    public IBarcodeOption Options { get; } = options;

    public static implicit operator BarcodeOptionProfile(Itf25Options options) => new(BarcodeSymbology.Interleaved2Of5, options);
    public static implicit operator Itf25Options(BarcodeOptionProfile profile) => (Itf25Options)profile.Options;

    public static implicit operator BarcodeOptionProfile(Code128Options options) => new(BarcodeSymbology.Code128, options);
    public static implicit operator Code128Options(BarcodeOptionProfile profile) => (Code128Options)profile.Options;

    public static implicit operator BarcodeOptionProfile(Code39Options options) => new(BarcodeSymbology.Code39, options);
    public static implicit operator Code39Options(BarcodeOptionProfile profile) => (Code39Options)profile.Options;

    public static implicit operator BarcodeOptionProfile(Ean13Options options) => new(BarcodeSymbology.Ean13, options);
    public static implicit operator Ean13Options(BarcodeOptionProfile profile) => (Ean13Options)profile.Options;

    public static implicit operator BarcodeOptionProfile(PatchCodeOptions options) => new(BarcodeSymbology.PatchCode, options);
    public static implicit operator PatchCodeOptions(BarcodeOptionProfile profile) => (PatchCodeOptions)profile.Options;
}

[InlineArray(MaxProfiles)]
internal struct BarcodeOptionProfiles
{
    internal const int MaxProfiles = 16;

    private BarcodeOptionProfile _element0;
}

[InlineArray(16)]
internal struct BarcodeOptionProfileStatus
{
    private bool _element0;
}

internal struct BarcodeOptionSet : IBarcodeOption<BarcodeOptionSet>
{
    internal readonly BarcodeOptionProfiles Profiles;
    internal BarcodeOptionProfileStatus ProfileStatus;

    // Stored once: counting the inline array on every call copied all 16 profiles (a readonly field of a
    // non-readonly struct) and then scanned them, once per row and profile.
    internal readonly int ProfileCount;

    internal BarcodeOptionSet(ReadOnlySpan<BarcodeOptionProfile> profiles)
    {
        if (profiles.Length > BarcodeOptionProfiles.MaxProfiles)
            throw new ArgumentException($"At most {BarcodeOptionProfiles.MaxProfiles} barcode profiles are supported.",
                nameof(profiles));

        ProfileCount = profiles.Length;
        for (var i = 0; i < profiles.Length; i++)
        {
            Profiles[i] = profiles[i];
            ProfileStatus[i] = true;
        }
    }

    internal readonly bool IsActive(int profileIndex) => (uint)profileIndex < (uint)ProfileCount && ProfileStatus[profileIndex];

    internal void Complete(int profileIndex)
    {
        if ((uint)profileIndex < (uint)ProfileCount)
            ProfileStatus[profileIndex] = false;
    }

    public readonly BarcodeSearchOptions BarcodeSearchOptions => throw new NotSupportedException("Intentionally unused!");
    public readonly int? MaximumBarcodes => throw new NotSupportedException("Intentionally unused!");
}

public sealed class BarcodeScannerOptions
{
    public int GroupCapacity { get; init; } = BarcodeLimits.DefaultGroupCapacity;
    public ScanGroupingOptions? Grouping { get; init; }
    public int RowStep { get; init; } = 1;

    // Rows whose darkest and brightest gray value differ by less than this are treated as blank.
    // 0 disables the floor. Applies to grayscale and RGB rows; bilevel rows are already thresholded.
    public int MinimumContrast { get; init; } = GrayRunExtractor.DefaultMinimumContrast;

    // TIFF page, size limit, damaged files and LibTiff's messages. Ignored by readers for other formats.
    public LibTiffDecoderOptions Tiff { get; init; } = LibTiffDecoderOptions.Default;

    // EXIF orientation, size limit and damaged files for every other format.
    public SkiaDecoderOptions Skia { get; init; } = SkiaDecoderOptions.Default;
}

public sealed class BarcodeScanner : BarcodeScanner<ImageRowReader>
{
    public BarcodeScanner()
    {
    }

    public BarcodeScanner(BarcodeScannerOptions options)
        : base(options)
    {
    }
}

// Usage:
//   var reader = new BarcodeReaderBuilder()
//       .AddItf25(o => o.ExactLength(8))           // Interleaved 2 of 5
//       .AddPatchCode()                            // patch codes, same image pass
//       .Build();
//   foreach (BarcodeResult barcode in reader.Enumerate(stream))
//   { ... }
//
// A specific row reader (for example TIFF only, without the format probe):
//   var scanner = new BarcodeScanner<LibTiffRowReader>();
//   foreach (BarcodeResult barcode in scanner.Enumerate(stream, new Itf25Options(), new PatchCodeOptions()))
//   { ... }
public class BarcodeScanner<TReader> where TReader : struct, IRasterRowReader<TReader>
{
    private readonly int _groupCapacity;
    private readonly int _rowStep;
    private readonly ScanGroupingOptions _grouping;
    private readonly int _minimumContrast;
    private readonly RowReaderOptions _readerOptions = RowReaderOptions.Default;

    public BarcodeScanner(BarcodeScannerOptions options)
        : this((options ?? throw new ArgumentNullException(nameof(options))).GroupCapacity, options.Grouping,
            options.RowStep, options.MinimumContrast)
    {
        options.Tiff.Validate();
        options.Skia.Validate();
        _readerOptions = new RowReaderOptions(options.Tiff, options.Skia);
    }

    // rowStep = N scans every Nth row. The reader still decodes every row (2-D codecs such as G4 require
    // it), but run extraction and symbol decoding run on 1/N of them; bounds are accurate to N rows.
    public BarcodeScanner(int groupCapacity = BarcodeLimits.DefaultGroupCapacity,
        ScanGroupingOptions? grouping = null, int rowStep = 1,
        int minimumContrast = GrayRunExtractor.DefaultMinimumContrast)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(groupCapacity);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumContrast);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minimumContrast, 255);
        _minimumContrast = minimumContrast;

        _grouping = grouping ?? ScanGroupingOptions.Default;
        _grouping.Validate();

        if (rowStep < 1 || rowStep > _grouping.MaximumLineDistance)
            throw new ArgumentOutOfRangeException(nameof(rowStep));

        _groupCapacity = groupCapacity;
        _rowStep = rowStep;
    }

    public BarcodeScan<TReader> Enumerate(Stream imageStream, params ReadOnlySpan<BarcodeOptionProfile> options)
    {
        return Enumerate(imageStream, CancellationToken.None, options);
    }

    // The token is checked before every row. A cancelled scan throws OperationCanceledException.
    public BarcodeScan<TReader> Enumerate(Stream imageStream, CancellationToken cancellationToken,
        params ReadOnlySpan<BarcodeOptionProfile> options)
    {
        ArgumentNullException.ThrowIfNull(imageStream);

        return new BarcodeScan<TReader>(imageStream, new BarcodeOptionSet(options), Settings(cancellationToken), in _readerOptions);
    }

    // No decoding and no copy: for pixels that are already in memory, for example from a TWAIN transfer.
    public ImageBufferScan Enumerate(ImageBuffer image, params ReadOnlySpan<BarcodeOptionProfile> options)
        => Enumerate(image, CancellationToken.None, options);

    public ImageBufferScan Enumerate(ImageBuffer image, CancellationToken cancellationToken,
        params ReadOnlySpan<BarcodeOptionProfile> options)
        => new(image, new BarcodeOptionSet(options), Settings(cancellationToken));

    public IReadOnlyList<ManagedBarcodeResult> Scan(Stream imageStream, params ReadOnlySpan<BarcodeOptionProfile> options)
        => Scan(imageStream, CancellationToken.None, options);

    public IReadOnlyList<ManagedBarcodeResult> Scan(Stream imageStream, CancellationToken cancellationToken,
        params ReadOnlySpan<BarcodeOptionProfile> options)
    {
        var results = new List<ManagedBarcodeResult>();

        foreach (var item in Enumerate(imageStream, cancellationToken, options))
        {
            results.Add(item.ToManaged());
        }

        return results.AsReadOnly();
    }

    public IReadOnlyList<ManagedBarcodeResult> Scan(ImageBuffer image, params ReadOnlySpan<BarcodeOptionProfile> options)
        => Scan(image, CancellationToken.None, options);

    public IReadOnlyList<ManagedBarcodeResult> Scan(ImageBuffer image, CancellationToken cancellationToken,
        params ReadOnlySpan<BarcodeOptionProfile> options)
    {
        var results = new List<ManagedBarcodeResult>();

        foreach (var item in Enumerate(image, cancellationToken, options))
        {
            results.Add(item.ToManaged());
        }

        return results.AsReadOnly();
    }

    private ScanSettings Settings(CancellationToken cancellationToken)
        => new(_groupCapacity, _grouping, _rowStep, _minimumContrast, cancellationToken);
}
