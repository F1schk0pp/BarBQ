namespace Tests;

internal static class Code39TestEncoder
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%*";

    // Same standard patterns as the decoder. A wrong entry here and in the decoder would cancel out,
    // so the 128-code round trip is the real check on the Full ASCII mapping.
    private static readonly string[] Patterns =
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

    // One symbol "*raw*" as element widths (bar first). Narrow 3 px, wide 9 px, inter-character gap = narrow by default.
    public static int[] Elements(string raw, int narrow = 3, int wide = 9, int? gap = null)
    {
        var symbol = "*" + raw + "*";
        var elements = new List<int>(symbol.Length * 10);

        for (var i = 0; i < symbol.Length; i++)
        {
            foreach (var element in Patterns[Alphabet.IndexOf(symbol[i])])
            {
                elements.Add(element == '1' ? wide : narrow);
            }

            if (i < symbol.Length - 1)
                elements.Add(gap ?? narrow);
        }

        return elements.ToArray();
    }

    // Layout: [0-width black, quiet, symbol, quiet, symbol, ..., quiet] with a 40 px quiet zone.
    public static int[] Build(params string[] raws) => RunLayout.Row(40, raws.Select(raw => Elements(raw)).ToArray());

    // Independent of the decoder: written out from the Full ASCII table, not by inverting its formulas.
    public static string EncodeFullAscii(int code) => code switch
    {
        0 => "%U",
        >= 1 and <= 26 => "$" + (char)(64 + code),
        >= 27 and <= 31 => "%" + (char)('A' + code - 27),
        32 => " ",
        45 or 46 => ((char)code).ToString(),
        >= 33 and <= 47 => "/" + (char)(64 + code - 32),
        >= 48 and <= 57 => ((char)code).ToString(),
        58 => "/Z",
        >= 59 and <= 63 => "%" + (char)('F' + code - 59),
        64 => "%V",
        >= 65 and <= 90 => ((char)code).ToString(),
        >= 91 and <= 95 => "%" + (char)('K' + code - 91),
        96 => "%W",
        >= 97 and <= 122 => "+" + (char)(code - 32),
        >= 123 and <= 126 => "%" + (char)('P' + code - 123),
        127 => "%T",
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };
}
