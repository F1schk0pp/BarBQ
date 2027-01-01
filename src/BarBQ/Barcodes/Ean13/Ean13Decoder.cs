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
                TryGuard(runs, index, out var module) &&
                module >= options.MinimumModuleWidth &&
                runs[index - 1] >= module * options.QuietZoneModules)
            {
                var position = index + 3;
                var end = x + runs[index] + runs[index + 1] + runs[index + 2];
                var parity = 0;
                var valid = true;

                for (var d = 0; d < 6 && valid; d++)
                {
                    if (!TryLeftDigit(runs, position, out var digit, out var isG))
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

                if (valid && TryCenterGuard(runs, position, module))
                {
                    for (var k = 0; k < 5; k++)
                    {
                        end += runs[position + k];
                    }

                    position += 5;
                }
                else
                {
                    valid = false;
                }

                for (var d = 0; d < 6 && valid; d++)
                {
                    if (!TryRightDigit(runs, position, out var digit))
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

                if (valid && TryGuard(runs, position, out _))
                {
                    for (var k = 0; k < 3; k++)
                    {
                        end += runs[position + k];
                    }

                    position += 3;
                }
                else
                {
                    valid = false;
                }

                if (valid)
                {
                    var first = ParityTable[parity];
                    if (first >= 0 && position < runs.Length &&
                        runs[position] >= module * Math.Min(options.QuietZoneModules, RightQuietZoneModules) &&
                        options.BarcodeSearchOptions.Accepts(13))
                    {
                        digits[0] = (char)('0' + first);
                        digits.CopyTo(text);
                        candidate = new RowBarcodeCandidate(13, x, end, module, module, module, 1f);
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

    private static bool TryGuard(scoped ReadOnlySpan<int> runs, int index, out float module)
    {
        module = 0;
        if (index < 0 || index + 3 > runs.Length)
            return false;

        long sum = 0;
        for (var k = 0; k < 3; k++)
        {
            sum += runs[index + k];
        }

        if (sum < 3)
            return false;

        module = sum / 3f;
        for (var k = 0; k < 3; k++)
        {
            var w = runs[index + k];
            if (w < module * 0.5f || w > module * 1.5f)
                return false;
        }

        return true;
    }

    private static bool TryCenterGuard(scoped ReadOnlySpan<int> runs, int index, float module)
    {
        if (index < 0 || index + 5 > runs.Length)
            return false;

        for (var k = 0; k < 5; k++)
        {
            var w = runs[index + k];
            if (w < module * 0.5f || w > module * 1.5f)
                return false;
        }

        return true;
    }

    // Four runs, seven modules. Left digits start with a space, right digits with a bar.
    private static bool TrySeven(scoped ReadOnlySpan<int> runs, int index, bool startsWithBar, out int bits)
    {
        bits = 0;
        if (index < 0 || index + 4 > runs.Length)
            return false;

        long sum = 0;
        for (var k = 0; k < 4; k++)
        {
            sum += runs[index + k];
        }

        if (sum < 7)
            return false;

        var total = 0;
        for (var k = 0; k < 4; k++)
        {
            var modules = (int)((2L * runs[index + k] * 7 + sum) / (2L * sum));
            if (modules is < 1 or > 4)
                return false;
            total += modules;

            var bit = (k & 1) == 0 ? (startsWithBar ? 1 : 0) : (startsWithBar ? 0 : 1);
            for (var b = 0; b < modules; b++)
            {
                bits = (bits << 1) | bit;
            }
        }

        return total == 7;
    }

    private static bool TryLeftDigit(scoped ReadOnlySpan<int> runs, int index, out int digit, out bool isG)
    {
        digit = -1;
        isG = false;
        if (!TrySeven(runs, index, startsWithBar: false, out var bits))
            return false;

        var entry = LeftTable[bits];
        if (entry == Invalid)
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

    private static bool TryRightDigit(scoped ReadOnlySpan<int> runs, int index, out int digit)
    {
        digit = -1;
        if (!TrySeven(runs, index, startsWithBar: true, out var bits))
            return false;

        var entry = RightTable[bits];
        if (entry == Invalid)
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