namespace Tests;

internal static class Itf25TestEncoder
{
    // Digit patterns from the ITF specification (w = wide), written out rather than taken from the decoder.
    private static readonly string[] Digits =
        ["nnwwn", "wnnnw", "nwnnw", "wwnnn", "nnwnw", "wnwnn", "nwwnn", "nnnww", "wnnwn", "nwnwn"];

    // Start (narrow bar, space, bar, space), digit pairs (first digit in the bars, second in the spaces),
    // stop (wide bar, narrow space, narrow bar). Narrow 3 px, wide 8 px: ratio 2.67, inside the 1.5-4 window.
    public static int[] Elements(string digits, int narrow = 3, int wide = 8)
    {
        if (digits.Length == 0 || digits.Length % 2 != 0)
            throw new ArgumentException("ITF encodes an even number of digits.", nameof(digits));

        var elements = new List<int> { narrow, narrow, narrow, narrow };

        for (var i = 0; i < digits.Length; i += 2)
        {
            var bars = Digits[digits[i] - '0'];
            var spaces = Digits[digits[i + 1] - '0'];

            for (var k = 0; k < 5; k++)
            {
                elements.Add(bars[k] == 'w' ? wide : narrow);
                elements.Add(spaces[k] == 'w' ? wide : narrow);
            }
        }

        elements.AddRange([wide, narrow, narrow]);
        return elements.ToArray();
    }

    // Quiet zone 60 px = 20 narrow elements, twice the required 10.
    public static int[] Row(params string[] values)
        => RunLayout.Row(60, values.Select(v => Elements(v)).ToArray());

    // GTIN/ITF-14 check digit, weights 3,1,3,... from the right. Independent of Mod10 in the library.
    public static string WithCheckDigit(string data)
    {
        var sum = 0;

        for (var i = 0; i < data.Length; i++)
        {
            var weight = (data.Length - i) % 2 == 1 ? 3 : 1;
            sum += (data[i] - '0') * weight;
        }

        return data + (char)('0' + (10 - sum % 10) % 10);
    }
}
