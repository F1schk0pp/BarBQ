namespace BarBQ.Barcodes.Code128;

public static class Modulo103
{
    // Data excludes the start code and the check character. Weights 1,2,3,... from the first data symbol.
    public static int CalculateCheckCharacter(int startValue, scoped ReadOnlySpan<char> data)
    {
        if ((uint)startValue > 105u)
            throw new ArgumentOutOfRangeException(nameof(startValue));

        long sum = startValue;
        for (var i = 0; i < data.Length; i++)
        {
            var value = data[i];
            if (value > 102)
                throw new ArgumentException("Only symbol values 0-102 are supported.", nameof(data));
            sum += (long)(i + 1) * value;
        }

        return (int)(sum % 103);
    }

    // Encoded is the symbol values as chars: start code first, check character last.
    public static BarcodeValidationResult Evaluate(scoped ReadOnlySpan<char> encoded)
    {
        if (encoded.Length < 2)
            throw new ArgumentException("A start code and a check character are required.", nameof(encoded));

        var start = encoded[0];
        if (start < 103 || start > 105)
            throw new ArgumentException("The first symbol must be a Code 128 start code.", nameof(encoded));

        var expected = CalculateCheckCharacter(start, encoded[1..^1]);
        return BarcodeValidationResult.Checked(BarcodeChecksumAlgorithm.Modulo103, encoded[^1], (char)expected);
    }
}
