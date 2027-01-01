namespace BarBQ.Barcodes.Patchcode;

public readonly struct PatchCodeOptions(
    PatchCodeTypes acceptedTypes = PatchCodeTypes.All,
    float quietZoneModules = 3f,
    int minimumHeight = 30, 
    float minimumWideRatio = 1.5f) : IBarcodeOption<PatchCodeOptions>
{
    public PatchCodeOptions() : this(PatchCodeTypes.All) { }

    public PatchCodeTypes AcceptedTypes { get; } = acceptedTypes;

    // White space required on both sides, in narrow bar widths. Kodak asks for 0.25 inch around a patch
    // (about three narrow bars); stricter software uses 10. Larger values reject more false positives.
    public float QuietZoneModules { get; } = quietZoneModules;

    // Rows a patch must span. Real patch bars are 2.5 inches long; this rejects short look-alikes.
    public int MinimumHeight { get; } = minimumHeight;

    // Smallest accepted ratio between the narrowest wide bar and the widest narrow bar (nominal 2.5).
    public float MinimumWideRatio { get; } = minimumWideRatio;

    public BarcodeSearchOptions BarcodeSearchOptions => new();
    public int? MaximumBarcodes { get; } = 1;
}