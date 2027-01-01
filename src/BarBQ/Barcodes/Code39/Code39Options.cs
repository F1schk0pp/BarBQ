namespace BarBQ.Barcodes.Code39;

public readonly struct Code39Options(
    Code39Mode code39Mode = Code39Mode.Standard,
    float quietZoneModules = 10,
    int minimumNarrowWidth = 1,
    bool validateCheckDigit = false,
    byte? exactLength = null,
    byte minLength = 1,
    byte maxLength = 64,
    int? maximumBarcodes = null) : IBarcodeOption<Code39Options>
{

    public Code39Options() : this(Code39Mode.Standard) { }

    public Code39Mode Mode { get; } = code39Mode;

    // Minimum quiet zone on each side, in narrow elements. The spec requires 10.
    public float QuietZoneModules { get; } = quietZoneModules;

    // Rejects symbols whose narrow element is below this, in pixels.
    public int MinimumNarrowWidth { get; } = minimumNarrowWidth;

    // Verifies the optional modulo-43 check character (the last text character).
    public bool ValidateCheckDigit { get; } = validateCheckDigit;
    public BarcodeSearchOptions BarcodeSearchOptions { get; } = new(exactLength, minLength, maxLength);
    public int? MaximumBarcodes { get; } = maximumBarcodes;
}