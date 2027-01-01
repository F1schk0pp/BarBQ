namespace BarBQ.Barcodes.Code39;

public static class Mod43
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    // Character -> value 0-42. 0xFF marks anything not in the Code 39 alphabet.
    private static readonly byte[] Values = BuildValues();

    // Data excludes the check character.
    public static int CalculateCheckCharacter(scoped ReadOnlySpan<char> data)
    {
        if (data.IsEmpty)
            throw new ArgumentException("At least one data character is required.", nameof(data));

        var sum = 0;

        foreach (var c in data)
        {
            var value = c < 128 ? Values[c] : Invalid;

            if (value == Invalid)
                throw new ArgumentException("Unsupported Code 39 character.", nameof(data));

            sum += value;
        }

        return sum % 43;
    }

    // Encoded includes the existing final check character.
    public static BarcodeValidationResult Evaluate(scoped ReadOnlySpan<char> encoded)
    {
        if (encoded.Length < 2)
            throw new ArgumentException("A value including a check character is required.", nameof(encoded));

        var expected = CalculateCheckCharacter(encoded[..^1]);

        return BarcodeValidationResult.Checked(BarcodeChecksumAlgorithm.Mod43, encoded[^1], Alphabet[expected]);
    }

    private const byte Invalid = 0xFF;

    private static byte[] BuildValues()
    {
        var values = new byte[128];
        Array.Fill(values, Invalid);

        for (var i = 0; i < Alphabet.Length; i++)
        {
            values[Alphabet[i]] = (byte)i;
        }

        return values;
    }
}
