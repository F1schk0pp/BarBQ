using BarBQ.BarcodeDecoder;

namespace BarBQ.Barcodes.TwoOfFiveInterleaved;

public readonly struct Itf25Decoder : IBarcode1DDecoder<Itf25Decoder, Itf25Options>
{
    public static BarcodeSymbology Symbology => BarcodeSymbology.Interleaved2Of5;

    public static void ValidateOptions(in Itf25Options options)
    {
        var search = options.BarcodeSearchOptions;

        switch (search.ExactLength)
        {
            case { } exact when exact < 2 || (exact & 1) != 0:
                throw new ArgumentException("ITF exact length must be even and at least two.");

            case null when Math.Max(2, (search.MinLength + 1) & ~1) > (search.MaxLength & ~1):
                throw new ArgumentException("The search range must contain an even ITF length.");
        }

        if (options.MinThickBarWidth is <= 0 || options.MaxThickBarWidth is <= 0 ||
            (options is { MinThickBarWidth: not null, MaxThickBarWidth: not null } &&
                options.MinThickBarWidth.Value > options.MaxThickBarWidth.Value) ||
            !float.IsFinite(options.QuietZoneModules) || options.QuietZoneModules < 10)
            throw new ArgumentException("Invalid ITF width or quiet-zone options.");

        search.Validate();
    }

    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in Itf25Options options, int profileId)
        => options.ValidateMod10CheckDigit ? Mod10.Evaluate(text) : default;

    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in Itf25Options options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        candidate = default;
        var maximum = options.BarcodeSearchOptions.MaximumDecodedLength & ~1;
        if (text.Length < maximum)
            throw new ArgumentException("Text scratch buffer is too small.", nameof(text));
        int index = nextRunIndex, x = nextRunX;

        // A symbol needs start(4) + one pair(10) + stop(3) + trailing quiet zone(1) = 18 runs.
        while (index <= runs.Length - 18)
        {
            if ((index & 1) == 0 && index > 0 && TryStart(runs, index, out var narrow) &&
                runs[index - 1] >= narrow * options.QuietZoneModules)
            {
                int pair = index + 4, length = 0;
                var end = x + runs[index] + runs[index + 1] + runs[index + 2] + runs[index + 3];
                float minWide = float.MaxValue, maxWide = 0, quality = 0;
                while (length + 2 <= maximum && pair <= runs.Length - 14)
                {
                    if (!TryDigit(runs, pair, narrow, options, out var bars, out var barQuality) ||
                        !TryDigit(runs, pair + 1, narrow, options, out var spaces, out var spaceQuality))
                        break;
                    text[length++] = bars;
                    text[length++] = spaces;
                    quality += barQuality + spaceQuality;
                    for (var i = 0; i < 10; i++)
                    {
                        var width = runs[pair + i];
                        end += width;
                        if (IsWide(width, narrow))
                        {
                            minWide = Math.Min(minWide, width);
                            maxWide = Math.Max(maxWide, width);
                        }
                    }

                    pair += 10;
                    // An internal stop-like pattern is not a complete symbol boundary: keep decoding.
                    if (!options.BarcodeSearchOptions.Accepts(length) || !TryStop(runs, pair, narrow) ||
                        runs[pair + 3] < narrow * options.QuietZoneModules)
                        continue;
                    end += runs[pair] + runs[pair + 1] + runs[pair + 2];
                    candidate = new RowBarcodeCandidate(length, x, end, narrow, minWide, maxWide, quality / length);
                    nextRunIndex = pair + 3; // The trailing white quiet-zone run.
                    nextRunX = end;
                    return true;
                }
            }

            x += runs[index++];
        }

        nextRunIndex = runs.Length;
        nextRunX = x;
        return false;
    }

    private static bool TryStart(ReadOnlySpan<int> runs, int index, out float narrow)
    {
        narrow = (runs[index] + runs[index + 1] + runs[index + 2] + runs[index + 3]) * 0.25f;
        for (var i = 0; i < 4; i++)
        {
            var width = runs[index + i];
            if (width <= 0 || width < narrow * 0.5f || width >= narrow * 1.5f)
                return false;
        }

        return true;
    }

    private static bool TryStop(ReadOnlySpan<int> runs, int index, float narrow)
    {
        return IsWide(runs[index], narrow) && runs[index] <= narrow * 4 &&
            IsNarrow(runs[index + 1], narrow) && IsNarrow(runs[index + 2], narrow);
    }

    private static bool IsWide(int width, float narrow)
    {
        return width >= narrow * 1.5f;
    }

    private static bool IsNarrow(int width, float narrow)
    {
        return width > 0 && width < narrow * 1.5f;
    }

    // Bars are the even elements of a pair block, spaces the odd ones.
    private static bool TryDigit(ReadOnlySpan<int> runs, int offset, float narrow, Itf25Options options, out char digit, out float quality)
    {
        digit = '\0';
        quality = 0;
        int pattern = 0, wideCount = 0;
        float narrowSum = 0, wideSum = 0;
        for (var i = 0; i < 5; i++)
        {
            var width = runs[offset + i * 2];
            if (IsWide(width, narrow))
            {
                if (width > narrow * 4 ||
                    (options.MinThickBarWidth is { } min && width < min) ||
                    (options.MaxThickBarWidth is { } max && width > max))
                    return false;
                pattern |= 1 << (4 - i);
                wideCount++;
                wideSum += width;
            }
            else if (IsNarrow(width, narrow))
            {
                narrowSum += width;
            }
            else
            {
                return false;
            }
        }

        if (wideCount != 2)
            return false;
        var value = pattern switch
        {
            0b00110 => 0, 0b10001 => 1, 0b01001 => 2, 0b11000 => 3, 0b00101 => 4,
            0b10100 => 5, 0b01100 => 6, 0b00011 => 7, 0b10010 => 8, 0b01010 => 9, _ => -1
        };
        if (value < 0)
            return false;
        digit = (char)('0' + value);
        var ratio = wideSum / 2 / (narrowSum / 3);
        quality = Math.Clamp(1 - Math.Abs(ratio - 2.5f) / 1.5f, 0, 1);
        return true;
    }
}
