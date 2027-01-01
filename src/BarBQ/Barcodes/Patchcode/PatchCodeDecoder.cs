using BarBQ.BarcodeDecoder;

namespace BarBQ.Barcodes.Patchcode;

// Patch codes: four bars (two wide, two narrow) separated by three narrow spaces, nominal wide:narrow 2.5.
// Reads bars that are perpendicular to the scan rows (vertical on the page); bars that run along the
// rows (horizontal stripes) are not seen by a row scanner.
public readonly struct PatchCodeDecoder : IBarcode1DDecoder<PatchCodeDecoder, PatchCodeOptions>
{
    public static BarcodeSymbology Symbology => BarcodeSymbology.PatchCode;

    public static void ValidateOptions(in PatchCodeOptions options)
    {
        if ((options.AcceptedTypes & ~PatchCodeTypes.All) != 0)
            throw new ArgumentException("Invalid patch code type selection.");

        if (!float.IsFinite(options.QuietZoneModules)
            || options.QuietZoneModules < 1
            || options.MinimumHeight < 1
            || !float.IsFinite(options.MinimumWideRatio)
            || options.MinimumWideRatio < 1.1f
            || options.MinimumWideRatio > 2.4f
            || !float.IsFinite(options.MinimumNarrowWidth)
            || options.MinimumNarrowWidth < 0)
            throw new ArgumentException("Invalid patch code options.");
    }

    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in PatchCodeOptions options, int profileId)
    {
        return default;
        // Patch codes carry no check character.
    }

    public static int MinimumHeight(in PatchCodeOptions options, int profileId) => options.MinimumHeight;

    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in PatchCodeOptions options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        candidate = default;

        if (text.IsEmpty)
            throw new ArgumentException("Text scratch buffer is too small.", nameof(text));

        int index = nextRunIndex, x = nextRunX;

        // quiet zone(1) + bar,space,bar,space,bar,space,bar(7) + quiet zone(1) = 9 runs; bars sit on even indices.
        while (index <= runs.Length - 8)
        {
            if ((index & 1) == 0 && index > 0 &&
                TryClassify(runs, index, in options, out var value, out var narrow, out var quality,
                    out var minWide, out var maxWide) &&
                (options.AcceptedTypes & TypeOf(value)) != 0)
            {
                var end = x + runs[index] + runs[index + 1] + runs[index + 2] + runs[index + 3] +
                    runs[index + 4] + runs[index + 5] + runs[index + 6];
                text[0] = value;
                candidate = new RowBarcodeCandidate(1, x, end, narrow, minWide, maxWide, quality);
                nextRunIndex = index + 7; // The trailing white quiet-zone run.
                nextRunX = end;
                return true;
            }

            x += runs[index++];
        }

        nextRunIndex = runs.Length;
        nextRunX = x;
        return false;
    }

    private static bool TryClassify(ReadOnlySpan<int> runs, int index, in PatchCodeOptions options,
        out char value, out float narrow, out float quality, out int minWide, out int maxWide)
    {
        value = '\0';
        narrow = 0;
        quality = 0;
        minWide = 0;
        maxWide = 0;

        int b0 = runs[index], b1 = runs[index + 2], b2 = runs[index + 4], b3 = runs[index + 6];

        // Sort the four bar widths: a <= b <= c <= d. Exactly two bars are wide, so c and d are the wide ones.
        int a = b0, b = b1, c = b2, d = b3;
        Order(ref a, ref b);
        Order(ref c, ref d);
        Order(ref a, ref c);
        Order(ref b, ref d);
        Order(ref b, ref c);
        if (c < b * options.MinimumWideRatio)
            return false; // No clear gap between narrow and wide bars.
        if (d > c * 1.6f || b > a * 1.6f)
            return false; // Bars of one kind must look alike.

        var narrowMean = (a + b) * 0.5f;
        if (narrowMean < options.MinimumNarrowWidth)
            return false; // Too small for a patch: part of an ordinary barcode.

        var wideMean = (c + d) * 0.5f;
        var ratio = wideMean / narrowMean;
        if (ratio is < 1.8f or > 3.5f)
            return false;

        int s0 = runs[index + 1], s1 = runs[index + 3], s2 = runs[index + 5];
        var minSpace = Math.Min(s0, Math.Min(s1, s2));
        var maxSpace = Math.Max(s0, Math.Max(s1, s2));
        if (minSpace < narrowMean * 0.25f || maxSpace > narrowMean * 1.6f)
            return false; // Spaces are narrow.

        var quiet = narrowMean * options.QuietZoneModules;
        if (runs[index - 1] < quiet || runs[index + 7] < quiet)
            return false;

        var pattern = (b0 >= c ? 8 : 0) | (b1 >= c ? 4 : 0) | (b2 >= c ? 2 : 0) | (b3 >= c ? 1 : 0);
        value = pattern switch
        {
            0b1100 => '1',
            0b1001 => '2',
            0b1010 => '3',
            0b0110 => '4',
            0b0011 => '6',
            0b0101 => 'T',
            _ => '\0'
        };
        if (value == '\0')
            return false;

        narrow = narrowMean;
        minWide = c;
        maxWide = d;
        quality = Math.Clamp(1f - Math.Abs(ratio - 2.5f) / 1.5f, 0f, 1f);
        return true;
    }

    private static PatchCodeTypes TypeOf(char value)
    {
        return value switch
        {
            '1' => PatchCodeTypes.Patch1,
            '2' => PatchCodeTypes.Patch2,
            '3' => PatchCodeTypes.Patch3,
            '4' => PatchCodeTypes.Patch4,
            '6' => PatchCodeTypes.Patch6,
            'T' => PatchCodeTypes.PatchT,
            _ => PatchCodeTypes.None
        };
    }

    private static void Order(ref int first, ref int second)
    {
        if (first > second)
            (first, second) = (second, first);
    }
}
