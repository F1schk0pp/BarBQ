using BarBQ;
using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes;

namespace Tests;

internal readonly record struct DecodedSymbol(string Text, RowBarcodeCandidate Candidate, BarcodeValidationResult Validation);

// Runs a decoder over one row the way BarcodeScanEnumerator does. Synchronous on purpose: spans cannot live
// in async test methods, so the tests get managed results back.
internal static class RowDecode
{
    public static List<DecodedSymbol> All<TDecoder, TOptions>(int[] runs, TOptions options)
        where TDecoder : struct, IBarcode1DDecoder<TDecoder, TOptions>
        where TOptions : struct, IBarcodeOption<TOptions>
    {
        TDecoder.ValidateOptions(options);

        Span<char> buffer = stackalloc char[BarcodeLimits.MaxTextLength];
        var results = new List<DecodedSymbol>();
        int index = 0, x = 0;

        while (index < runs.Length)
        {
            var previous = index;

            if (!TDecoder.TryDecodeNext(runs, ref index, ref x, options, buffer, out var candidate))
                break;

            // The same contract BarcodeScanEnumerator.ProcessRow enforces; a decoder that breaks it fails here
            // with a clear message instead of deep inside the scanner.
            if (index <= previous || index > runs.Length || candidate.TextLength < 1 ||
                candidate.StartX < 0 || candidate.EndXExclusive <= candidate.StartX ||
                !(candidate.Confidence is >= 0 and <= 1) || !(candidate.NarrowElementWidth > 0))
                throw new InvalidOperationException($"{typeof(TDecoder).Name} violated the row decoder contract: {candidate}");

            var text = new string(buffer[..candidate.TextLength]);

            // As in TryFinalizeGroup: the candidate's result wins, Validate is the fallback.
            var validation = candidate.Validation.Performed
                ? candidate.Validation
                : TDecoder.Validate(text, options, 0);

            results.Add(new DecodedSymbol(text, candidate, validation));
        }

        return results;
    }

    public static DecodedSymbol? First<TDecoder, TOptions>(int[] runs, TOptions options)
        where TDecoder : struct, IBarcode1DDecoder<TDecoder, TOptions>
        where TOptions : struct, IBarcodeOption<TOptions>
    {
        var all = All<TDecoder, TOptions>(runs, options);
        return all.Count == 0 ? null : all[0];
    }
}
