namespace BarBQ;

public readonly record struct BarcodeValidationResult
{
    public BarcodeChecksumAlgorithm Algorithm { get; }
    public bool Performed { get; }
    public bool IsValid { get; }
    public char? ActualCheckCharacter { get; }
    public char? ExpectedCheckCharacter { get; }

    private BarcodeValidationResult(BarcodeChecksumAlgorithm algorithm, char actual, char expected)
    {
        Algorithm = algorithm;
        Performed = true;
        IsValid = actual == expected;
        ActualCheckCharacter = actual;
        ExpectedCheckCharacter = expected;
    }

    public static BarcodeValidationResult Checked(BarcodeChecksumAlgorithm algorithm, char actual, char expected)
    {
        if (algorithm == BarcodeChecksumAlgorithm.None)
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        return new BarcodeValidationResult(algorithm, actual, expected);
    }
}
