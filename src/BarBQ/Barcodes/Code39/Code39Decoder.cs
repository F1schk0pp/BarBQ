using BarBQ.BarcodeDecoder;

namespace BarBQ.Barcodes.Code39;

public readonly struct Code39Decoder : IBarcode1DDecoder<Code39Decoder, Code39Options>
{
    // ISO/IEC 16388 allows inter-character gaps of up to 5.3 narrow elements. The gap carries no data, and it stays
    // well below the quiet zone of at least 10, so it cannot join two symbols.
    private const float MaximumGap = 5.3f;

    public static BarcodeSymbology Symbology => BarcodeSymbology.Code39;

    public static void ValidateOptions(in Code39Options options)
    {
        if (!float.IsFinite(options.QuietZoneModules) || options.QuietZoneModules < 10)
            throw new ArgumentException("The Code 39 quiet zone must be at least 10 narrow elements.");

        if (options.MinimumNarrowWidth < 1)
            throw new ArgumentException("The minimum narrow width must be positive.");

        if (!Enum.IsDefined(options.Mode))
            throw new ArgumentException("Unknown Code 39 mode.");

        options.BarcodeSearchOptions.Validate();
    }

    // The modulo-43 check runs on the raw symbols. TryDecodeNext attaches it to the candidate for every mode
    // (RowBarcodeCandidate.Validation); that is the authoritative result.
    // This method can only recompute it in Standard mode, where the decoded text IS the raw symbols. In
    // FullAscii/Auto the raw symbols are not recoverable from the text (%T, %X, %Y and %Z all decode to DEL,
    // and Auto may or may not have expanded), so it returns default there: use candidate.Validation.
    public static BarcodeValidationResult Validate(scoped ReadOnlySpan<char> text, in Code39Options options, int profileId)
        => options is { ValidateCheckDigit: true, Mode: Code39Mode.Standard } && text.Length >= 2
            ? Mod43.Evaluate(text)
            : default;

    public static bool TryDecodeNext(
        scoped ReadOnlySpan<int> runs,
        ref int nextRunIndex,
        ref int nextRunX,
        in Code39Options options,
        scoped Span<char> text,
        out RowBarcodeCandidate candidate)
    {
        candidate = default;
        var maximum = options.BarcodeSearchOptions.MaximumDecodedLength;
        if (text.Length < maximum)
            throw new ArgumentException("Text scratch buffer is too small.", nameof(text));

        int index = nextRunIndex, x = nextRunX;

        // Raw symbol characters. Standard mode decodes straight into the caller's text buffer (raw == text),
        // so it needs no stack buffer at all. Full ASCII needs up to two raw characters per decoded
        // character: one constant-size buffer (2 * 128 chars) that the JIT can size at compile time.
        var rawLimit = options.Mode == Code39Mode.Standard ? maximum : maximum * 2;
        var raw = options.Mode == Code39Mode.Standard
            ? text
            : stackalloc char[2 * BarcodeLimits.MaxTextLength];

        // start(9) + gap(1) + data(9) + gap(1) + stop(9) + trailing quiet zone(1) = 30 runs.
        while (index <= runs.Length - 30)
        {
            if ((index & 1) == 0 && index > 0 &&
                TryCharacter(runs, index, out var startChar, out var narrow, out var minWide, out var maxWide,
                    out var quality) &&
                startChar == '*' &&
                narrow >= options.MinimumNarrowWidth &&
                runs[index - 1] >= narrow * options.QuietZoneModules)
            {
                var end = x;
                for (var k = 0; k < 9; k++)
                {
                    end += runs[index + k];
                }

                var symbol = index + 9;
                var rawLength = 0;

                var valid = symbol < runs.Length && runs[symbol] <= narrow * MaximumGap;
                if (valid)
                {
                    end += runs[symbol];
                    symbol++;
                }

                while (valid && symbol + 9 <= runs.Length)
                {
                    if (!TryCharacter(runs, symbol, out var c, out _, out var cMin, out var cMax,
                            out var cQuality))
                    {
                        valid = false;
                        break;
                    }

                    if (c == '*')
                    {
                        if (symbol + 9 < runs.Length &&
                            runs[symbol + 9] >= narrow * options.QuietZoneModules &&
                            TryBuildText(raw[..rawLength], options, text, out var length, out var validation) &&
                            options.BarcodeSearchOptions.Accepts(length))
                        {
                            for (var k = 0; k < 9; k++)
                            {
                                end += runs[symbol + k];
                            }

                            candidate = new RowBarcodeCandidate(length, x, end, narrow, minWide, maxWide,
                                quality / (rawLength + 2), Validation: validation);
                            nextRunIndex = symbol + 9; // The trailing white quiet-zone run.
                            nextRunX = end;
                            return true;
                        }

                        valid = false;
                        break;
                    }

                    if (rawLength == rawLimit)
                    {
                        valid = false;
                        break;
                    }

                    raw[rawLength++] = c;
                    minWide = Math.Min(minWide, cMin);
                    maxWide = Math.Max(maxWide, cMax);
                    quality += cQuality;

                    for (var k = 0; k < 9; k++)
                    {
                        end += runs[symbol + k];
                    }

                    var gap = symbol + 9;
                    if (gap >= runs.Length || runs[gap] > narrow * MaximumGap)
                    {
                        valid = false;
                        break;
                    }

                    end += runs[gap];
                    symbol = gap + 1;
                }
            }

            x += runs[index++];
        }

        nextRunIndex = runs.Length;
        nextRunX = x;
        return false;
    }

    private static bool TryBuildText(scoped ReadOnlySpan<char> raw, Code39Options options,
        scoped Span<char> text, out int length, out BarcodeValidationResult validation)
    {
        length = 0;
        validation = default;

        // With a check character, a symbol needs at least one data character plus the check character.
        // Mod43.Evaluate throws below two characters, so a lone character is not a valid symbol here.
        if (options.ValidateCheckDigit && raw.Length < 2)
            return false;

        var extended = options.Mode == Code39Mode.FullAscii ||
                       (options.Mode == Code39Mode.Auto && LooksExtended(raw, options.ValidateCheckDigit));

        if (!extended)
        {
            if (raw.Length > text.Length)
                return false;

            raw.CopyTo(text); // A no-op overlap copy in Standard mode, where raw is a prefix of text.
            length = raw.Length;
        }
        else if (!TryExpand(raw, options.ValidateCheckDigit, text, out length))
        {
            return false;
        }

        if (options.ValidateCheckDigit)
            validation = Mod43.Evaluate(raw);

        return true;
    }

    // With a check digit the last raw character is the check character: it stays raw, even if it is
    // one of $ / + %, and is never read as a shift prefix.
    private static bool TryExpand(scoped ReadOnlySpan<char> raw, bool hasCheck, scoped Span<char> text,
        out int length)
    {
        length = 0;
        var dataEnd = hasCheck && raw.Length > 0 ? raw.Length - 1 : raw.Length;

        for (var i = 0; i < dataEnd; i++)
        {
            var c = raw[i];

            if (c is '$' or '/' or '+' or '%')
            {
                i++;
                if (i >= dataEnd || length == text.Length || !TryShift(c, raw[i], out var decoded))
                    return false;

                text[length++] = decoded;
            }
            else
            {
                if (length == text.Length)
                    return false;

                text[length++] = c;
            }
        }

        if (dataEnd < raw.Length)
        {
            if (length == text.Length)
                return false;

            text[length++] = raw[^1];
        }

        return true;
    }

    // Auto mode: Full ASCII only if there is at least one shift prefix, every prefix has a legal partner,
    // and the text does not start with '+' (HIBC labels begin with a literal '+').
    private static bool LooksExtended(scoped ReadOnlySpan<char> raw, bool hasCheck)
    {
        if (raw.Length == 0 || raw[0] == '+')
            return false;

        var dataEnd = hasCheck ? raw.Length - 1 : raw.Length;
        var sawPrefix = false;

        for (var i = 0; i < dataEnd; i++)
        {
            if (raw[i] is not ('$' or '/' or '+' or '%'))
                continue;

            if (i + 1 >= dataEnd || !TryShift(raw[i], raw[i + 1], out _))
                return false;

            sawPrefix = true;
            i++;
        }

        return sawPrefix;
    }

    private static bool TryShift(char prefix, char c, out char decoded)
    {
        decoded = '\0';
        if (c < 'A' || c > 'Z')
            return false;

        switch (prefix)
        {
            case '$':
                decoded = (char)(c - 64); // SOH..SUB (1-26)
                return true;

            case '+':
                decoded = (char)(c + 32); // a-z
                return true;

            case '/':
                if (c <= 'O')
                {
                    decoded = (char)(c - 32); // ! " # $ % & ' ( ) * + , - . /
                    return true;
                }

                if (c == 'Z')
                {
                    decoded = ':';
                    return true;
                }

                return false;

            default: // '%'
                if (c <= 'E') decoded = (char)(c - 38);       // ESC FS GS RS US
                else if (c <= 'J') decoded = (char)(c - 11);  // ; < = > ?
                else if (c <= 'O') decoded = (char)(c + 16);  // [ \ ] ^ _
                else if (c <= 'T') decoded = (char)(c + 43);  // { | } ~ DEL
                else if (c == 'U') decoded = '\0';
                else if (c == 'V') decoded = '@';
                else if (c == 'W') decoded = '`';
                else decoded = (char)127;                      // X, Y, Z
                return true;
        }
    }

    // Nine elements, exactly three wide. The threshold is the midpoint of the narrowest and widest element,
    // which tolerates a wide:narrow ratio anywhere from about 2:1 to 3:1.
    private static bool TryCharacter(scoped ReadOnlySpan<int> runs, int index, out char value,
        out float narrow, out int minWide, out int maxWide, out float quality)
    {
        value = '\0';
        narrow = 0;
        minWide = 0;
        maxWide = 0;
        quality = 0;

        if (index < 0 || index + 9 > runs.Length)
            return false;

        int min = int.MaxValue, max = 0;
        for (var k = 0; k < 9; k++)
        {
            var w = runs[index + k];
            if (w <= 0)
                return false;
            if (w < min)
                min = w;
            if (w > max)
                max = w;
        }

        if (max < min * 1.5f)
            return false; // No wide element: not a Code 39 character.

        var threshold = (min + max) * 0.5f;
        var key = 0;
        var wideCount = 0;
        long narrowSum = 0;
        for (var k = 0; k < 9; k++)
        {
            var w = runs[index + k];
            if (w > threshold)
            {
                key |= 1 << (8 - k);
                wideCount++;
                if (minWide == 0 || w < minWide)
                    minWide = w;
                if (w > maxWide)
                    maxWide = w;
            }
            else
            {
                narrowSum += w;
            }
        }

        if (wideCount != 3)
            return false;
        var c = Table[key];
        if (c == '\0')
            return false;

        value = c;
        narrow = narrowSum / 6f;
        quality = Math.Clamp(1f - Math.Abs(max / narrow - 2.5f) / 1.5f, 0, 1);
        return true;
    }

    // Nine-element patterns, 1 = wide, in alphabet order.
    private static readonly char[] Table = BuildTable();

    private static char[] BuildTable()
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%*";

        string[] patterns =
        [
            "000110100", "100100001", "001100001", "101100000", "000110001",
            "100110000", "001110000", "000100101", "100100100", "001100100",
            "100001001", "001001001", "101001000", "000011001", "100011000",
            "001011000", "000001101", "100001100", "001001100", "000011100",
            "100000011", "001000011", "101000010", "000010011", "100010010",
            "001010010", "000000111", "100000110", "001000110", "000010110",
            "110000001", "011000001", "111000000", "010010001", "110010000",
            "011010000", "010000101", "110000100", "011000100", "010101000",
            "010100010", "010001010", "000101010", "010010100"
        ];

        var table = new char[512];

        for (var i = 0; i < alphabet.Length; i++)
        {
            var key = 0;

            foreach (var c in patterns[i])
            {
                key = (key << 1) | (c == '1' ? 1 : 0);
            }

            table[key] = alphabet[i];
        }

        return table;
    }
}