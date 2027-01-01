namespace Tests;

internal static class Code128TestEncoder
{
    public const int StartA = 103, StartB = 104, StartC = 105;
    public const int Fnc1 = 102, Shift = 98, CodeC = 99, CodeB = 100, CodeA = 101;
    public const int Fnc4A = 101, Fnc4B = 100;

    // Element widths for symbol values 0-105. Cross-checked against python-barcode's Code 128 charset,
    // which was written independently of BarcodeSharp.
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

    private const string Stop = "2331112";

    // Symbol values (start code first, no check character) to element widths. The check character is
    // appended unless overridden, so tests can also produce a wrong one.
    public static int[] Elements(int[] startAndData, int module = 2, int? check = null)
    {
        var elements = new List<int>();

        foreach (var value in startAndData)
            elements.AddRange(RunLayout.FromWidths(Patterns[value], module));

        elements.AddRange(RunLayout.FromWidths(Patterns[check ?? CheckCharacter(startAndData)], module));
        elements.AddRange(RunLayout.FromWidths(Stop, module));
        return elements.ToArray();
    }

    // Start value plus data values weighted 1, 2, 3, ..., modulo 103.
    public static int CheckCharacter(int[] startAndData)
    {
        var sum = startAndData[0];

        for (var i = 1; i < startAndData.Length; i++)
            sum += i * startAndData[i];

        return sum % 103;
    }

    // Code set B: ASCII 32-127 map to values 0-95.
    public static int[] B(string text) => [StartB, .. text.Select(c => c - 32)];

    // Code set C: two digits per symbol.
    public static int[] C(string digits)
        => [StartC, .. Enumerable.Range(0, digits.Length / 2).Select(i => int.Parse(digits.AsSpan(i * 2, 2)))];

    // Quiet zone 40 px = 20 modules at 2 px, twice the required 10.
    public static int[] Row(params int[][] symbols)
        => RunLayout.Row(40, symbols.Select(s => Elements(s)).ToArray());
}
