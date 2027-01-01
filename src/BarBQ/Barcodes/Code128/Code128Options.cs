namespace BarBQ.Barcodes.Code128;

public readonly struct Code128Options(
    float quietZoneModules = 10,
    int minimumModuleWidth = 1, 
    byte? exactLength = null,
    byte minLength = 1, 
    byte maxLength = 80, 
    int? maximumBarcodes = null) : IBarcodeOption<Code128Options>
{
    public Code128Options() : this(10F) { }

    // Minimum quiet zone on each side, in modules. The spec requires 10.
    public float QuietZoneModules { get; } = quietZoneModules;

    // Rejects symbols whose average module width is below this, in pixels.
    public int MinimumModuleWidth { get; } = minimumModuleWidth;

    public BarcodeSearchOptions BarcodeSearchOptions { get; } = new(exactLength, minLength, maxLength);
    public int? MaximumBarcodes { get; } = maximumBarcodes;
}