namespace BarBQ.Barcodes.Ean13;

public static class Ean13Checksum
{
    // Twelve data digits, weights 1,3,1,3,... from the left.
    public static int CalculateCheckDigit(scoped ReadOnlySpan<char> data)
    {
        if (data.Length != 12)
            throw new ArgumentException("Exactly twelve data digits are required.", nameof(data));

        var sum = 0;

        for (var i = 0; i < 12; i++)
        {
            var digit = data[i] - '0';

            if ((uint)digit > 9u)
                throw new ArgumentException("Only ASCII digits are supported.", nameof(data));

            sum += digit * ((i & 1) == 0 ? 1 : 3);
        }

        return (10 - sum % 10) % 10;
    }

    // Encoded includes the existing final check digit.
    public static BarcodeValidationResult Evaluate(scoped ReadOnlySpan<char> encoded)
    {
        if (encoded.Length != 13 || (uint)(encoded[^1] - '0') > 9u)
            throw new ArgumentException("A thirteen-digit value is required.", nameof(encoded));

        var expected = CalculateCheckDigit(encoded[..12]);

        return BarcodeValidationResult.Checked(BarcodeChecksumAlgorithm.Mod10, encoded[^1], (char)('0' + expected));
    }
}