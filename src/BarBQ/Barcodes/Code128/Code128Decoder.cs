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

        if (maximum < 1)
            return false; // Default (zero) search options: nothing can be decoded.

        // Counted in symbols, not characters: FNC1, Shift and code-set switches take a symbol but add no text. The limit
        // covers 128 characters with a Shift before each one, plus start and check.
        Span<char> symbols = stackalloc char[MaximumSymbols];

        // A symbol needs start(6) + check(6) + stop(7) + trailing quiet zone(1) = 20 runs.
        while (index <= runs.Length - 20)
        {
            if ((index & 1) == 0 && index > 0 &&
                TryStart(runs, index, out var startValue, out var growth, out var startQuality) &&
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
                    if (!TrySymbol(runs, symbol, growth, out var value, out var symbolQuality))
                        break;

                    if (value == StopValue)
                    {
                        // The last collected value is the check character.
                        if (count >= 2 && symbol + 7 < runs.Length && IsFinalBar(runs, symbol + 6, narrow, growth) &&
                            runs[symbol + 7] >= narrow * options.QuietZoneModules)
                        {
                            var encoded = symbols[..count];
                            var length = WriteText(encoded[1..^1], startValue - 103, text[..maximum]);

                            if (length >= 0 && options.BarcodeSearchOptions.Accepts(length))
                            {
                                for (var k = 0; k < 7; k++)
                                {
                                    end += runs[symbol + k];
                                }

                                quality += symbolQuality;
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

                    if (value >= 103)
                        break; // A start code inside the symbol.

                    if (count == MaximumSymbols)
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

    private static int WriteText(scoped ReadOnlySpan<char> data, int startSet, scoped Span<char> text)
    {
        var length = 0;
        var set = startSet; // 0 = A, 1 = B, 2 = C
        var shifted = false;
        var firstData = true;
        var extended = default(ExtendedState);

        foreach (var symbol in data)
        {
            if (!WriteSymbol(symbol, ref set, ref shifted, ref firstData, ref extended, text, ref length))
                return -1;
        }

        return length;
    }

    // false for a symbol that is not allowed here, or when its characters no longer fit into `text`.
    private static bool WriteSymbol(int value, ref int set, ref bool shifted, ref bool firstData,
        ref ExtendedState extended, scoped Span<char> text, ref int length)
    {
        var active = shifted ? set == 0 ? 1 : 0 : set;
        shifted = false;

        switch (active)
        {
            case 2:
                switch (value)
                {
                    case <= 99:
                        if (!TryAppend((char)('0' + value / 10), text, ref length) ||
                            !TryAppend((char)('0' + value % 10), text, ref length))
                            return false;
                        break;
                    case 100:
                        set = 1;
                        break;
                    case 101:
                        set = 0;
                        break;
                    case 102:
                        {
                            if (!firstData && !TryAppend('\u001D', text, ref length))
                                return false;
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
                        if (!TryAppend((char)(value + 32 + extended.TakeOffset()), text, ref length))
                            return false;
                        break;

                    case <= 95:
                        if (!TryAppend((char)(value - 64 + extended.TakeOffset()), text, ref length))
                            return false;
                        break;

                    default:
                        switch (value)
                        {
                            case 96:
                            case 97: break; // FNC3, FNC2
                            case 98: shifted = true; break; // SHIFT to B
                            case 99: set = 2; break; // Code C
                            case 100: set = 1; break; // Code B
                            case 101: extended.Fnc4(); break;
                            case 102:
                                if (!firstData && !TryAppend('\u001D', text, ref length))
                                    return false;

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
                        if (!TryAppend((char)(value + 32 + extended.TakeOffset()), text, ref length))
                            return false;
                        break;
                    case 96:
                    case 97: break; // FNC3, FNC2
                    case 98: shifted = true; break; // SHIFT to A
                    case 99: set = 2; break; // Code C
                    case 100: extended.Fnc4(); break;
                    case 101: set = 0; break; // Code A
                    case 102:
                        if (!firstData && !TryAppend('\u001D', text, ref length))
                            return false;
                        break;

                    default:
                        return false;
                }

                break;
        }

        firstData = false;
        return true;
    }

    // FNC4 reaches the characters 128-255 (Latin-1). One FNC4 applies to the next character of code set A or B, two in a
    // row switch until the next pair. While switched on, a single FNC4 exempts one character.
    private struct ExtendedState
    {
        private bool _latched;
        private bool _single;

        public void Fnc4()
        {
            if (_single)
                _latched = !_latched;

            _single = !_single;
        }

        public int TakeOffset()
        {
            var offset = _latched != _single ? 128 : 0;
            _single = false;
            return offset;
        }
    }

    private static bool TryAppend(char character, scoped Span<char> text, ref int length)
    {
        if (length >= text.Length)
            return false;

        text[length++] = character;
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

    // Ink spread widens every bar and narrows every space by the same amount. Sums of a bar and its neighbouring space
    // (edge to similar edge, as in the GS1 reference algorithm) stay the same, so they identify the start code even when
    // its single elements do not. The known bar widths of that start code then give the spread per bar in modules.
    private static bool TryStart(scoped ReadOnlySpan<int> runs, int index, out int value, out float growth, out float quality)
    {
        growth = 0;
        quality = 0;
        value = -1;

        var symbol = runs.Slice(index, 6);
        var sum = Sum(symbol);

        // All three start codes begin with 2-1-1, so the first two sums are 3 and 2 modules. This rejects most positions.
        if (sum < 11 || Modules(symbol[0] + symbol[1], sum) != 3 || Modules(symbol[1] + symbol[2], sum) != 2)
            return false;

        value = (Modules(symbol[2] + symbol[3], sum), Modules(symbol[3] + symbol[4], sum)) switch
        {
            (5, 5) => 103, // 2-1-1-4-1-2
            (3, 3) => 104, // 2-1-1-2-1-4
            (3, 5) => 105, // 2-1-1-2-3-2
            _ => -1
        };

        if (value < 0)
            return false;

        var barModules = value == 105 ? 6 : 4;
        growth = ((symbol[0] + symbol[2] + symbol[4]) * 11f / sum - barModules) / 3;

        return Math.Abs(growth) <= MaximumGrowth && TrySymbol(runs, index, growth, out var decoded, out quality) &&
            decoded == value;
    }

    private static int Modules(int width, long sum) => (int)((2L * width * 11 + sum) / (2L * sum));

    private static long Sum(scoped ReadOnlySpan<int> symbol)
    {
        long sum = 0;
        foreach (var width in symbol)
            sum += width;

        return sum;
    }

    // Reads the symbol as printed and with the spread removed, and keeps the closer match. The estimate comes from the
    // short start code and carries the error of its edges, so it must not replace the plain reading.
    private static bool TrySymbol(scoped ReadOnlySpan<int> runs, int index, float growth, out int value, out float quality)
    {
        var plain = TryElements(runs, index, 0, out value, out quality);
        if (growth == 0 || !TryElements(runs, index, growth, out var corrected, out var correctedQuality) ||
            (plain && correctedQuality <= quality))
            return plain;

        value = corrected;
        quality = correctedQuality;
        return true;
    }

    private static bool TryElements(scoped ReadOnlySpan<int> runs, int index, float growth, out int value, out float quality)
    {
        value = -1;
        quality = 0;

        if (index < 0 || index + 6 > runs.Length)
            return false;

        var symbol = runs.Slice(index, 6);
        var sum = Sum(symbol);
        if (sum < 11)
            return false;

        var scale = 11f / sum;
        var key = 0;
        var total = 0;
        var deviation = 0f;

        for (var k = 0; k < 6; k++)
        {
            var width = symbol[k] * scale + ((k & 1) == 0 ? -growth : growth);
            var modules = (int)(width + 0.5f);
            if ((uint)(modules - 1) > 3)
                return false;

            key = key * 4 + (modules - 1);
            total += modules;
            deviation += Math.Abs(width - modules);
        }

        if (total != 11)
            return false;

        var packed = Table[key];
        if (packed == Invalid)
            return false;

        value = packed;
        quality = Math.Clamp(1f - deviation / 2f, 0, 1);

        return true;
    }

    // The stop pattern is a symbol of its own followed by one more bar of two modules.
    private static bool IsFinalBar(scoped ReadOnlySpan<int> runs, int index, float narrow, float growth)
        => Math.Abs(runs[index] / narrow - 2 - growth) <= 1;

    // Ink spread per bar, in modules, that a start code may show.
    private const float MaximumGrowth = 0.75f;

    private const int StopValue = 106;
    private const int MaximumSymbols = 258;

    // Element widths for values 0-105 and the first six elements of the stop pattern, starting with a bar.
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
        "211214", "211232", "233111"
    ];

    private const byte Invalid = 0xFF;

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