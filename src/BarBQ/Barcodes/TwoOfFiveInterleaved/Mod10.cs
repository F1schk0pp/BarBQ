namespace BarBQ.Barcodes.TwoOfFiveInterleaved;

public static class Mod10
{
    // Data excludes the existing final check digit. Weights 3,1,3,... from the rightmost data digit.
    public static int CalculateCheckDigit(scoped ReadOnlySpan<char> data)
    {
        if (data.IsEmpty)
            throw new ArgumentException("At least one data digit is required.", nameof(data));
        int sum = 0, weight = 3;
        for (var i = data.Length - 1; i >= 0; i--)
        {
            var digit = data[i] - '0';
            if ((uint)digit > 9u)
                throw new ArgumentException("Only ASCII digits are supported.", nameof(data));
            sum = (sum + digit * weight) % 10;
            weight = 4 - weight;
        }

        return (10 - sum) % 10;
    }

    // Encoded includes the existing final check digit.
    public static BarcodeValidationResult Evaluate(scoped ReadOnlySpan<char> encoded)
    {
        if (encoded.Length < 2 || (uint)(encoded[^1] - '0') > 9u)
            throw new ArgumentException("A numeric value including a check digit is required.", nameof(encoded));
        var expected = CalculateCheckDigit(encoded[..^1]);
        return BarcodeValidationResult.Checked(BarcodeChecksumAlgorithm.Mod10, encoded[^1], (char)('0' + expected));
    }
}
