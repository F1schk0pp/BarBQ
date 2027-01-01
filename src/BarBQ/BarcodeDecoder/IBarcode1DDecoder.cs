using BarBQ.Barcodes;

namespace BarBQ.BarcodeDecoder;

// No symbol of the profile starts before this run.
internal readonly record struct ResumePoint(int RunIndex, int X);

public interface IBarcode1DDecoder<TSelf, TOptions>
    where TSelf : struct, IBarcode1DDecoder<TSelf, TOptions>
    where TOptions : struct, IBarcodeOption<TOptions>
{
    static abstract BarcodeSymbology Symbology { get; }
    static abstract void ValidateOptions(in TOptions options);

    // runs[0] is black (possibly empty); runs alternate. On success the cursors advance past the symbol.
    static abstract bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in TOptions options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate);

    // Same result as above. `resume` has one entry per profile, is cleared before each row and carries over to the next
    // call on that row, so a multi-profile decoder does not have to search the row again for every profile.
    internal static virtual bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in TOptions options,
        scoped Span<ResumePoint> resume,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
        => TSelf.TryDecodeNext(runs, ref nextRunIndex, ref nextRunX, options, text, out candidate);

    static abstract BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in TOptions options, int profileId);

    // Optional hooks (defaults suit a single-profile decoder).
    static virtual int ProfileCount(in TOptions options)
    {
        return 1;
    }

    static virtual int ResultLimit(in TOptions options, int profileId)
    {
        return int.MaxValue;
    }

    static virtual BarcodeSymbology ProfileSymbology(in TOptions options, int profileId)
    {
        return TSelf.Symbology;
    }

    // Minimum number of image rows a symbol must span before it is reported.
    static virtual int MinimumHeight(in TOptions options, int profileId)
    {
        return 1;
    }

    // Called once when profileId reached its ResultLimit. The scan owns `options` (a per-enumeration copy),
    // so a multi-profile decoder can switch the profile off and stop decoding it on the remaining rows.
    // A single-profile decoder needs nothing: the scan ends when its only profile is complete.
    static virtual void CompleteProfile(ref TOptions options, int profileId)
    {
    }
}
