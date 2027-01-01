using BarBQ.BarcodeDecoder;

namespace BarBQ.Barcodes.Code128;

public readonly struct Code128Decoder : IBarcode1DDecoder<Code128Decoder, Code128Options>
{
    public static BarcodeSymbology Symbology => BarcodeSymbology.Code128;

    public static void ValidateOptions(in Code128Options options)
    {
        if (!float.IsFinite(options.QuietZoneModules) || options.QuietZoneModules < 10)
            throw new ArgumentException("The Code 128 quiet zone must be at least 10 modules.");

        if (options.MinimumModuleWidth < 1)
            throw new ArgumentException("The minimum module width must be positive.");

        options.BarcodeSearchOptions.Validate();
    }

    // The check character depends on the encoded symbol values, not the decoded text, so TryDecodeNext
    // attaches the Modulo 103 result to the candidate and the enumerator carries it through the group.
    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in Code128Options options, int profileId)
        => default;

    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex, 
        ref int nextRunX,
        in Code128Options options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        candidate = default;
        var maximum = options.BarcodeSearchOptions.MaximumDecodedLength;
        if (text.Length < maximum)
            throw new ArgumentException("Text scratch buffer is too small.", nameof(text));

        int index = nextRunIndex, x = nextRunX;

        // Start + check + up to `maximum` data symbols (Code B and A use one symbol per character).
        var capacity = Math.Min(maximum + 2, 258);
        if (capacity < 2)
            return false; // Default (zero) search options: nothing can be decoded.

        Span<char> symbols = stackalloc char[capacity];

        // A symbol needs start(6) + check(6) + stop(7) + trailing quiet zone(1) = 20 runs.
        while (index <= runs.Length - 20)
        {
            if ((index & 1) == 0 && index > 0 &&
                TrySymbol(runs, index, out var startValue, out var startQuality) &&
                startValue >= 103 &&
                TryModuleWidth(runs, index, out var narrow) &&
                narrow >= options.MinimumModuleWidth &&
                runs[index - 1] >= narrow * options.QuietZoneModules)
            {
                var symbol = index + 6;
                symbols[0] = (char)startValue;
                var count = 1;
                var symbolCount = 1;
                var end = x;
                float minWidth = narrow, maxWidth = narrow, quality = startQuality;

                for (var k = 0; k < 6; k++)
                {
                    end += runs[index + k];
                }

                while (symbol <= runs.Length - 7)
                {
                    if (TryStop(runs, symbol, out var stopQuality))
                    {
                        // The last collected value is the check character.
                        if (count >= 2 && symbol + 7 < runs.Length &&
                            runs[symbol + 7] >= narrow * options.QuietZoneModules)
                        {
                            var encoded = symbols[..count];
                            var length = WriteText(encoded[1..^1], startValue - 103, text, maximum);

                            if (length >= 0 && options.BarcodeSearchOptions.Accepts(length))
                            {
                                for (var k = 0; k < 7; k++)
                                {
                                    end += runs[symbol + k];
                                }

                                quality += stopQuality;
                                symbolCount++; // The stop pattern counts, or confidence can exceed 1.

                                candidate = new RowBarcodeCandidate(length, x, end, narrow, minWidth, maxWidth,
                                    quality / symbolCount, Validation: Modulo103.Evaluate(encoded));
                                nextRunIndex = symbol + 7; // The trailing white quiet-zone run.
                                nextRunX = end;
                                return true;
                            }
                        }

                        break; // A stop pattern that fails validation ends this candidate.
                    }

                    if (!TrySymbol(runs, symbol, out var value, out var symbolQuality))
                        break;

                    if (value >= 103)
                        break; // A start code inside the symbol.

                    if (count == capacity)
                        break;

                    symbols[count++] = (char)value;
                    quality += symbolQuality;
                    symbolCount++;

                    for (var k = 0; k < 6; k++)
                    {
                        var width = runs[symbol + k];
                        end += width;
                        minWidth = Math.Min(minWidth, width);
                        maxWidth = Math.Max(maxWidth, width);
                    }

                    symbol += 6;
                }
            }

            x += runs[index++];
        }

        nextRunIndex = runs.Length;
        nextRunX = x;

        return false;
    }

    private static int WriteText(scoped ReadOnlySpan<char> data, int startSet, scoped Span<char> text, int limit)
    {
        var length = 0;
        var set = startSet; // 0 = A, 1 = B, 2 = C
        var shifted = false;
        var firstData = true;

        foreach (var symbol in data)
        {
            // Only a set C digit pair emits two characters; everything else emits one or none. A flat +2 check
            // rejected Code A/B text that exactly fills the limit (ExactLength(5) with "ABCDE").
            var active = shifted ? set == 0 ? 1 : 0 : set;
            if (length + (active == 2 && symbol <= 99 ? 2 : 1) > limit)
                return -1;

            if (!WriteSymbol(symbol, ref set, ref shifted, ref firstData, text, ref length))
                return -1;
        }

        return length;
    }

    private static bool WriteSymbol(int value, ref int set, ref bool shifted, ref bool firstData,
        scoped Span<char> text, ref int length)
    {
        var active = shifted ? set == 0 ? 1 : 0 : set;
        shifted = false;

        switch (active)
        {
            case 2:
                switch (value)
                {
                    case <= 99:
                        text[length++] = (char)('0' + value / 10);
                        text[length++] = (char)('0' + value % 10);
                        break;
                    case 100:
                        set = 1;
                        break;
                    case 101:
                        set = 0;
                        break;
                    case 102:
                        {
                            if (!firstData)
                                text[length++] = '\u001D';
                            break;
                        }
                    default:
                        return false;
                }

                break;

            case 0:
                switch (value)
                {
                    case <= 63:
                        text[length++] = (char)(value + 32);
                        break;

                    case <= 95:
                        text[length++] = (char)(value - 64);
                        break;

                    default:
                        switch (value)
                        {
                            case 96:
                            case 97: break; // FNC3, FNC2
                            case 98: shifted = true; break; // SHIFT to B
                            case 99: set = 2; break; // Code C
                            case 100: set = 1; break; // Code B
                            case 101: break; // FNC4
                            case 102:
                                if (!firstData)
                                    text[length++] = '\u001D';

                                break;

                            default:
                                return false;
                        }

                        break;
                }

                break;

            default:
                switch (value)
                {
                    case <= 95:
                        text[length++] = (char)(value + 32);
                        break;
                    case 96:
                    case 97: break; // FNC3, FNC2
                    case 98: shifted = true; break; // SHIFT to A
                    case 99: set = 2; break; // Code C
                    case 100: break; // FNC4
                    case 101: set = 0; break; // Code A
                    case 102:
                        if (!firstData)
                            text[length++] = '\u001D';
                        break;

                    default:
                        return false;
                }

                break;
        }

        firstData = false;
        return true;
    }

    private static bool TryModuleWidth(scoped ReadOnlySpan<int> runs, int index, out float narrow)
    {
        long sum = 0;

        for (var k = 0; k < 6; k++)
        {
            sum += runs[index + k];
        }

        narrow = sum / 11f;
        return narrow > 0;
    }

    private static bool TrySymbol(scoped ReadOnlySpan<int> runs, int index, out int value, out float quality)
    {
        value = -1;
        quality = 0;

        if (index < 0 || index + 6 > runs.Length)
            return false;

        long sum = 0;
        for (var k = 0; k < 6; k++)
            sum += runs[index + k];

        if (sum < 11)
            return false;

        var key = 0;
        var total = 0;
        long deviation = 0;

        for (var k = 0; k < 6; k++)
        {
            var width = runs[index + k];
            if (width <= 0)
                return false;

            var modules = (int)((2L * width * 11 + sum) / (2L * sum));
            if ((uint)(modules - 1) > 3)
                return false;

            key = key * 4 + (modules - 1);
            total += modules;
            deviation += Math.Abs(width * 11 - modules * sum);
        }

        if (total != 11)
            return false;

        var packed = Table[key];
        if (packed == Invalid)
            return false;

        value = packed;
        quality = Math.Clamp(1f - deviation / (sum * 2f), 0, 1);

        return true;
    }

    private static bool TryStop(scoped ReadOnlySpan<int> runs, int index, out float quality)
    {
        quality = 0;
        if (index < 0 || index + 7 > runs.Length)
            return false;

        long sum = 0;
        for (var k = 0; k < 7; k++)
            sum += runs[index + k];

        if (sum < 13)
            return false;

        var key = 0;
        var total = 0;
        long deviation = 0;

        for (var k = 0; k < 7; k++)
        {
            var width = runs[index + k];
            if (width <= 0)
                return false;

            var modules = (int)((2L * width * 13 + sum) / (2L * sum));
            if ((uint)(modules - 1) > 3)
                return false;

            key = key * 4 + (modules - 1);
            total += modules;
            deviation += Math.Abs(width * 13 - modules * sum);
        }

        if (total != 13 || key != StopKey)
            return false;

        quality = Math.Clamp(1f - deviation / (sum * 2f), 0, 1);

        return true;
    }

    // Element widths for values 0-105, six elements each, starting with a bar.
    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312",
        "132212", "221213", "221312", "231212", "112232", "122132", "122231", "113222",
        "123122", "123221", "223211", "221132", "221231", "213212", "223112", "312131",
        "311222", "321122", "321221", "312212", "322112", "322211", "212123", "212321",
        "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121",
        "313121", "211331", "231131", "213113", "213311", "213131", "311123", "311321",
        "331121", "312113", "312311", "332111", "314111", "221411", "431111", "111224",
        "111422", "121124", "121421", "141122", "141221", "112214", "112412", "122114",
        "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112",
        "421211", "212141", "214121", "412121", "111143", "111341", "131141", "114113",
        "114311", "411113", "411311", "113141", "114131", "311141", "411131", "211412",
        "211214", "211232"
    ];

    private const byte Invalid = 0xFF;

    // Stop pattern 2-3-3-1-1-1-2, packed as base-4 digits of (width - 1).
    private const int StopKey = 6657;

    // 4^6 entries: element widths 1-4 map to base-4 digits, so lookup is a direct index.
    private static readonly byte[] Table = BuildTable();

    private static byte[] BuildTable()
    {
        var table = new byte[4096];
        Array.Fill(table, Invalid);

        for (var value = 0; value < Patterns.Length; value++)
        {
            var key = 0;

            foreach (var c in Patterns[value])
            {
                key = key * 4 + (c - '1');
            }

            table[key] = (byte)value;
        }

        return table;
    }
}