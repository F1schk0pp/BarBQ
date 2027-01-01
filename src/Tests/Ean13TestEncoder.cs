namespace Tests;

internal static class Ean13TestEncoder
{
    // L, G and R codes and the first-digit parity table from the EAN-13 specification (GS1 General
    // Specifications 5.2.1). Written out, not taken from the decoder.
    private static readonly string[] L =
        ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];

    private static readonly string[] G =
        ["0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111"];

    private static readonly string[] R =
        ["1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100"];

    private static readonly string[] Parity =
        ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    // 95 modules: guard 101, six left digits, centre 01010, six right digits, guard 101.
    public static string Modules(string digits)
    {
        if (digits.Length != 13 || !digits.All(char.IsAsciiDigit))
            throw new ArgumentException("EAN-13 needs 13 digits.", nameof(digits));

        var parity = Parity[digits[0] - '0'];
        var modules = new System.Text.StringBuilder("101");

        for (var i = 0; i < 6; i++)
            modules.Append((parity[i] == 'L' ? L : G)[digits[i + 1] - '0']);

        modules.Append("01010");

        for (var i = 7; i < 13; i++)
            modules.Append(R[digits[i] - '0']);

        return modules.Append("101").ToString();
    }

    public static int[] Elements(string digits, int module = 3) => RunLayout.FromModules(Modules(digits), module);

    // Quiet zone 45 px = 15 modules at 3 px; the default option requires 11.
    public static int[] Row(params string[] values) => RunLayout.Row(45, values.Select(v => Elements(v)).ToArray());

    // Weights 1,3,1,3,... over the first twelve digits. Independent of Ean13Checksum in the library.
    public static string WithCheckDigit(string twelve)
    {
        var sum = twelve.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
        return twelve + (char)('0' + (10 - sum % 10) % 10);
    }
}
