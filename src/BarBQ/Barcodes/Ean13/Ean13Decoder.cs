using BarBQ.BarcodeDecoder;

namespace BarBQ.Barcodes.Ean13;

public readonly struct Ean13Decoder : IBarcode1DDecoder<Ean13Decoder, Ean13Options>
{
    public static BarcodeSymbology Symbology => BarcodeSymbology.Ean13;

    public static void ValidateOptions(in Ean13Options options)
    {
        if (!float.IsFinite(options.QuietZoneModules) || options.QuietZoneModules < 7)
            throw new ArgumentException("The EAN-13 quiet zone must be at least 7 modules.");

        if (options.MinimumModuleWidth < 1)
            throw new ArgumentException("The minimum module width must be positive.");

        if (options.BarcodeSearchOptions.MaximumDecodedLength < 13)
            throw new ArgumentException("The text buffer must hold at least 13 characters.");

        options.BarcodeSearchOptions.Validate();
    }

    private const float RightQuietZoneModules = 7;

    // Four elements, each at most half a module away from the module count it was rounded to.
    private const float MaximumDigitDeviation = 2;

    // Ink spread per bar, in modules, that the guards may show.
    private const float MaximumGrowth = 0.75f;

    // First run of the centre and the right guard, counted from the left guard: 3 + 6 * 4 and 27 + 5 + 6 * 4.
    private const int CenterGuard = 27, RightGuard = 56;

    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in Ean13Options options, int profileId) 
        => Ean13Checksum.Evaluate(text);

    public static bool TryDecodeNext(
    scoped ReadOnlySpan<int> runs,
    ref int nextRunIndex,
    ref int nextRunX,
    in Ean13Options options,
    scoped Span<char> text,
    out RowBarcodeCandidate candidate)
    {
        candidate = default;

        if (text.Length < 13)
            throw new ArgumentException("Text scratch buffer is too small.", nameof(text));

        int index = nextRunIndex, x = nextRunX;

        // Hoisted: a stackalloc inside the scan loop would grow the stack per candidate.
        Span<char> digits = stackalloc char[13];

        // 59 symbol runs plus a leading and a trailing quiet-zone run.
        while (index <= runs.Length - 60)
        {
            if ((index & 1) == 0 && index > 0 &&
                TryGuards(runs, index, in options, out var module, out var growth))
            {
                var position = index + 3;
                var end = x + runs[index] + runs[index + 1] + runs[index + 2];
                var parity = 0;
                var deviation = 0f;
                var valid = true;

                for (var d = 0; d < 6 && valid; d++)
                {
                    if (!TryLeftDigit(runs, position, growth, ref deviation, out var digit, out var isG))
                    {
                        valid = false;
                        break;
                    }

                    digits[d + 1] = (char)('0' + digit);
                    if (isG)
                        parity |= 1 << (5 - d);
                    for (var k = 0; k < 4; k++)
                    {
                        end += runs[position + k];
                    }

                    position += 4;
                }

                for (var k = 0; k < 5 && valid; k++)
                {
                    end += runs[position++];
                }

                for (var d = 0; d < 6 && valid; d++)
                {
                    if (!TryRightDigit(runs, position, growth, ref deviation, out var digit))
                    {
                        valid = false;
                        break;
                    }

                    digits[d + 7] = (char)('0' + digit);
                    for (var k = 0; k < 4; k++)
                    {
                        end += runs[position + k];
                    }

                    position += 4;
                }

                if (valid)
                {
                    for (var k = 0; k < 3; k++)
                    {
                        end += runs[position++];
                    }

                    var first = ParityTable[parity];
                    if (first >= 0 && position < runs.Length &&
                        runs[position] >= module * Math.Min(options.QuietZoneModules, RightQuietZoneModules) &&
                        options.BarcodeSearchOptions.Accepts(13))
                    {
                        digits[0] = (char)('0' + first);
                        digits.CopyTo(text);
                        candidate = new RowBarcodeCandidate(13, x, end, module, module, module,
                            1 - deviation / (12 * MaximumDigitDeviation));
                        nextRunIndex = position; // The trailing white quiet-zone run.
                        nextRunX = end;
                        return true;
                    }
                }
            }

            x += runs[index++];
        }

        nextRunIndex = runs.Length;
        nextRunX = x;
        return false;
    }

    // All three guards consist of elements one module wide: 101, 01010, 101. Ink spread widens every bar and narrows
    // every space by the same amount, so the difference between their 6 bars and 5 spaces is the spread per bar.
    private static bool TryGuards(scoped ReadOnlySpan<int> runs, int index, in Ean13Options options,
        out float module, out float growth)
    {
        growth = 0;

        // The left guard and its quiet zone reject almost every position. A bar plus a space does not change with spread.
        var left = runs.Slice(index, 3);
        module = (left[0] + 2L * left[1] + left[2]) / 4f;
        if (module < 1 || module < options.MinimumModuleWidth || Math.Abs(left[0] - left[2]) > module ||
            runs[index - 1] < module * options.QuietZoneModules)
            return false;

        var center = runs.Slice(index + CenterGuard, 5);
        var right = runs.Slice(index + RightGuard, 3);
        var bars = ((long)left[0] + left[2] + center[1] + center[3] + right[0] + right[2]) / 6f;
        var spaces = ((long)left[1] + center[0] + center[2] + center[4] + right[1]) / 5f;
        var average = (bars + spaces) / 2;
        growth = (bars - spaces) / 2 / average;

        return Math.Abs(growth) <= MaximumGrowth &&
            IsGuard(left, average, growth) && IsGuard(center, average, -growth) && IsGuard(right, average, growth);
    }

    // `growth` belongs to the first element and changes sign with every element.
    private static bool IsGuard(scoped ReadOnlySpan<int> guard, float module, float growth)
    {
        foreach (var width in guard)
        {
            if (width <= 0 || Math.Abs(width / module - 1 - growth) > 0.5f)
                return false;

            growth = -growth;
        }

        return true;
    }

    // Four runs, seven modules. Left digits start with a space, right digits with a bar. Reads the digit as printed and
    // with the ink spread removed, and keeps the closer match. Adds its distance from the ideal widths to `deviation`.
    private static bool TrySeven(scoped ReadOnlySpan<int> runs, int index, bool startsWithBar, float growth,
        scoped ReadOnlySpan<byte> table, ref float deviation, out byte entry)
    {
        entry = Invalid;
        var digit = runs.Slice(index, 4);
        long sum = 0;
        foreach (var width in digit)
            sum += width;

        if (sum < 7)
            return false;

        var matched = TryElements(digit, 7f / sum, 0, startsWithBar, table, out entry, out var best);
        if (growth != 0 &&
            TryElements(digit, 7f / sum, startsWithBar ? growth : -growth, startsWithBar, table, out var corrected, out var correctedDeviation) &&
            (!matched || correctedDeviation < best))
        {
            entry = corrected;
            best = correctedDeviation;
            matched = true;
        }

        deviation += best;
        return matched;
    }

    private static bool TryElements(scoped ReadOnlySpan<int> digit, float scale, float growth, bool startsWithBar,
        scoped ReadOnlySpan<byte> table, out byte entry, out float deviation)
    {
        entry = Invalid;
        deviation = 0;
        var total = 0;
        var bits = 0;
        var bit = startsWithBar ? 1 : 0;

        foreach (var element in digit)
        {
            var width = element * scale - growth;
            var modules = (int)(width + 0.5f);
            if (modules is < 1 or > 4)
                return false;

            deviation += Math.Abs(width - modules);
            total += modules;
            bits = (bits << modules) | (bit == 0 ? 0 : (1 << modules) - 1);
            bit ^= 1;
            growth = -growth;
        }

        if (total != 7)
            return false;

        entry = table[bits];
        return entry != Invalid;
    }

    private static bool TryLeftDigit(scoped ReadOnlySpan<int> runs, int index, float growth, ref float deviation,
        out int digit, out bool isG)
    {
        digit = -1;
        isG = false;
        if (!TrySeven(runs, index, startsWithBar: false, growth, LeftTable, ref deviation, out var entry))
            return false;

        if (entry >= 10)
        {
            isG = true;
            digit = entry - 10;
        }
        else
        {
            digit = entry;
        }

        return true;
    }

    private static bool TryRightDigit(scoped ReadOnlySpan<int> runs, int index, float growth, ref float deviation,
        out int digit)
    {
        digit = -1;
        if (!TrySeven(runs, index, startsWithBar: true, growth, RightTable, ref deviation, out var entry))
            return false;

        digit = entry;
        return true;
    }

    private const byte Invalid = 0xFF;

    // 0-9 = L code, 10-19 = G code.
    private static readonly byte[] LeftTable = BuildLeftTable();
    private static readonly byte[] RightTable = BuildRightTable();

    // Indexed by the six-bit parity mask of the left half; value is the implied first digit.
    private static readonly sbyte[] ParityTable = BuildParityTable();

    private static byte[] BuildLeftTable()
    {
        var table = new byte[128];
        Array.Fill(table, Invalid);

        string[] l =
        [
            "0001101", "0011001", "0010011", "0111101", "0100011",
            "0110001", "0101111", "0111011", "0110111", "0001011"
        ];
        string[] g =
        [
            "0100111", "0110011", "0011011", "0100001", "0011101",
            "0111001", "0000101", "0010001", "0001001", "0010111"
        ];

        for (var d = 0; d < 10; d++)
        {
            table[Convert.ToInt32(l[d], 2)] = (byte)d;
            table[Convert.ToInt32(g[d], 2)] = (byte)(10 + d);
        }

        return table;
    }

    private static byte[] BuildRightTable()
    {
        var table = new byte[128];
        Array.Fill(table, Invalid);

        string[] r =
        [
            "1110010", "1100110", "1101100", "1000010", "1011100",
            "1001110", "1010000", "1000100", "1001000", "1110100"
        ];

        for (var d = 0; d < 10; d++)
        {
            table[Convert.ToInt32(r[d], 2)] = (byte)d;
        }

        return table;
    }

    private static sbyte[] BuildParityTable()
    {
        var table = new sbyte[64];
        Array.Fill(table, (sbyte)-1);

        // Bit 5 is the first left digit; 1 = G code.
        int[] masks = [0, 11, 13, 14, 19, 25, 28, 21, 22, 26];
        for (var d = 0; d < 10; d++)
        {
            table[masks[d]] = (sbyte)d;
        }

        return table;
    }
}