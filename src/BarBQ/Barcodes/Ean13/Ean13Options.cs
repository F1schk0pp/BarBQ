namespace BarBQ.Barcodes.Ean13;

public readonly struct Ean13Options(
    float quietZoneModules = 11, 
    int minimumModuleWidth = 1,
    int? maximumBarcodes = null) : IBarcodeOption<Ean13Options>
{
    public Ean13Options() : this(11F) { }
    
    // Quiet zone on the left. The spec requires only 7 modules on the right, so the right side never needs more than that.
    public float QuietZoneModules { get; } = quietZoneModules;

    // Rejects symbols whose module is below this, in pixels.
    public int MinimumModuleWidth { get; } = minimumModuleWidth;
    public BarcodeSearchOptions BarcodeSearchOptions { get; } = new(13);
    public int? MaximumBarcodes { get; } = maximumBarcodes;
}