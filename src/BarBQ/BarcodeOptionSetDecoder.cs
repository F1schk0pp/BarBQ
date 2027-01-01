using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

namespace BarBQ;

// Runs every active profile (any mix of symbologies) against the SAME extracted runs of a row.
// The earliest symbol wins; ties go to the first profile, so overlapping profiles never produce
// duplicate detections, and a decoded symbol claims its region before the next search starts.
internal readonly struct BarcodeOptionSetDecoder : IBarcode1DDecoder<BarcodeOptionSetDecoder, BarcodeOptionSet>
{
    // Mixed set: the real symbology is reported per profile through ProfileSymbology.
    public static BarcodeSymbology Symbology => BarcodeSymbology.Unknown;

    public static void ValidateOptions(in BarcodeOptionSet options)
    {
        for (var id = 0; id < options.ProfileCount; id++)
        {
            var profile = options.Profiles[id];

            switch (profile.Symbology)
            {
                case BarcodeSymbology.Unknown:
                default:
                    continue;

                case BarcodeSymbology.Interleaved2Of5:
                    Itf25Decoder.ValidateOptions(profile);
                    break;

                case BarcodeSymbology.Code128:
                    Code128Decoder.ValidateOptions(profile);
                    break;

                case BarcodeSymbology.Code39:
                    Code39Decoder.ValidateOptions(profile);
                    break;

                case BarcodeSymbology.Ean13:
                    Ean13Decoder.ValidateOptions(profile);
                    break;

                case BarcodeSymbology.PatchCode:
                    PatchCodeDecoder.ValidateOptions(profile);
                    break;
            }

            profile.Options.BarcodeSearchOptions.Validate();

            // 0 would silently report nothing, and a negative count would wrap around after the first result.
            if (profile.Options.MaximumBarcodes is { } maximum)
                ArgumentOutOfRangeException.ThrowIfLessThan(maximum, 1, nameof(IBarcodeOption.MaximumBarcodes));
        }
    }

    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in BarcodeOptionSet options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        Span<ResumePoint> resume = stackalloc ResumePoint[BarcodeOptionProfiles.MaxProfiles];
        return TryDecodeNext(runs, ref nextRunIndex, ref nextRunX, options, resume, text, out candidate);
    }

    // Searches whose result lies further right stay valid after another profile's hit. Without `resume` every hit made
    // all profiles search the rest of the row again: 8 labels side by side cost 5 profiles 9 passes each.
    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in BarcodeOptionSet options,
        scoped Span<ResumePoint> resume,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        Span<char> scratch = stackalloc char[BarcodeLimits.MaxTextLength];
        candidate = default;
        var found = false;
        int selectedIndex = nextRunIndex, selectedX = nextRunX;

        for (var id = 0; id < options.ProfileCount; id++)
        {
            if (!options.IsActive(id)) 
                continue;

            var start = resume[id].RunIndex > nextRunIndex ? resume[id] : new ResumePoint(nextRunIndex, nextRunX);

            // Ties go to the first profile, so a symbol starting here could not win any more.
            if (start.RunIndex >= runs.Length || (found && start.X >= candidate.StartX))
                continue;

            var profile = options.Profiles[id];
            int index = start.RunIndex, x = start.X;

            if (!TryDecodeNextInternal(profile, runs, scratch, ref index, ref x, out var decoded))
            {
                resume[id] = new ResumePoint(runs.Length, 0);
                continue;
            }

            while (start.X < decoded.StartX)
                start = new ResumePoint(start.RunIndex + 1, start.X + runs[start.RunIndex]);

            resume[id] = start;

            if (found && decoded.StartX >= candidate.StartX)
                continue;

            candidate = decoded with { ProfileId = id };
            scratch[..decoded.TextLength].CopyTo(text);
            selectedIndex = index;
            selectedX = x;
            found = true;
        }

        if (!found)
        {
            nextRunIndex = runs.Length;
            return false;
        }

        nextRunIndex = selectedIndex;
        nextRunX = selectedX;

        return true;
    }

    private static bool TryDecodeNextInternal(BarcodeOptionProfile profile, scoped ReadOnlySpan<int> runs, scoped Span<char> scratch, ref int index, ref int x, out RowBarcodeCandidate candidate)
    {
        candidate = default;

        return profile.Symbology switch
        {
            BarcodeSymbology.Interleaved2Of5 => Itf25Decoder.TryDecodeNext(runs, ref index, ref x, profile, scratch, out candidate),
            BarcodeSymbology.Code128 => Code128Decoder.TryDecodeNext(runs, ref index, ref x, profile, scratch, out candidate),
            BarcodeSymbology.Code39 => Code39Decoder.TryDecodeNext(runs, ref index, ref x, profile, scratch, out candidate),
            BarcodeSymbology.Ean13 => Ean13Decoder.TryDecodeNext(runs, ref index, ref x, profile, scratch, out candidate),
            BarcodeSymbology.PatchCode => PatchCodeDecoder.TryDecodeNext(runs, ref index, ref x, profile, scratch, out candidate),
            _ => false
        };
    }

    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in BarcodeOptionSet options, int profileId)
    {
        var profile = options.Profiles[profileId];

        return profile.Symbology switch
        {
            BarcodeSymbology.Interleaved2Of5 => Itf25Decoder.Validate(text, profile, profileId),
            BarcodeSymbology.Code128 => Code128Decoder.Validate(text, profile, profileId),
            BarcodeSymbology.Code39 => Code39Decoder.Validate(text, profile, profileId),
            BarcodeSymbology.Ean13 => Ean13Decoder.Validate(text, profile, profileId),
            BarcodeSymbology.PatchCode => PatchCodeDecoder.Validate(text, profile, profileId),
            _ => default,
        };
    }

    public static int ProfileCount(in BarcodeOptionSet options)
        => options.ProfileCount;

    public static int ResultLimit(in BarcodeOptionSet options, int profileId)
        => options.Profiles[profileId].Options.MaximumBarcodes ?? int.MaxValue;

    public static BarcodeSymbology ProfileSymbology(in BarcodeOptionSet options, int profileId)
        => options.Profiles[profileId].Symbology;

    public static void CompleteProfile(ref BarcodeOptionSet options, int profileId)
        => options.Complete(profileId);

    public static int MinimumHeight(in BarcodeOptionSet options, int profileId)
    {
        var profile = options.Profiles[profileId];

        return profile.Symbology is BarcodeSymbology.PatchCode
            ? ((PatchCodeOptions)profile).MinimumHeight
            : 1;
    }
}
