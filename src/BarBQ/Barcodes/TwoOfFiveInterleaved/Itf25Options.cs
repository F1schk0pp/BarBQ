namespace BarBQ.Barcodes.TwoOfFiveInterleaved;

public readonly struct Itf25Options(
    int? exactLength = null,
    byte minLength = 2,
    byte maxLength = 64,
    int? maximumBarcodes = null,
    bool validateMod10CheckDigit = false,
    int? minThickBarWidth = null,
    int? maxThickBarWidth = null,
    float quietZoneModules = 10) : IBarcodeOption<Itf25Options>
{
    public Itf25Options() : this(null) { }

    public bool ValidateMod10CheckDigit { get; } = validateMod10CheckDigit;
    public int? MinThickBarWidth { get; } = minThickBarWidth;
    public int? MaxThickBarWidth { get; } = maxThickBarWidth;
    public float QuietZoneModules { get; } = quietZoneModules;

    public BarcodeSearchOptions BarcodeSearchOptions { get; } = new(exactLength, minLength, maxLength);
    public int? MaximumBarcodes { get; } = maximumBarcodes;
}