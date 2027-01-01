namespace BarBQ.Barcodes.Patchcode;

public readonly struct PatchCodeOptions(
    PatchCodeTypes acceptedTypes = PatchCodeTypes.All,
    float quietZoneModules = 3f,
    int minimumHeight = 30, 
    float minimumWideRatio = 1.5f,
    float minimumNarrowWidth = PatchCodeOptions.DefaultMinimumNarrowWidth) : IBarcodeOption<PatchCodeOptions>
{
    internal const float DefaultMinimumNarrowWidth = 6f;

    public PatchCodeOptions() : this(PatchCodeTypes.All) { }

    public PatchCodeTypes AcceptedTypes { get; } = acceptedTypes;

    // White space required on both sides, in narrow bar widths. Kodak asks for 0.25 inch around a patch
    // (about three narrow bars); stricter software uses 10. Larger values reject more false positives.
    public float QuietZoneModules { get; } = quietZoneModules;

    // Rows a patch must span. Real patch bars are 2.5 inches long; this rejects short look-alikes.
    public int MinimumHeight { get; } = minimumHeight;

    // Smallest accepted ratio between the narrowest wide bar and the widest narrow bar (nominal 2.5).
    public float MinimumWideRatio { get; } = minimumWideRatio;

    // Smallest accepted mean width of the two narrow bars, in pixels. Parts of a Code 39 or ITF label printed 3:1
    // have the same proportions as a patch, so only the absolute size tells them apart. Patch bars are 0.08 inch
    // wide: 16 px at 200 dpi, 24 px at 300 dpi. The default 6 matches a patch at 75 dpi; set about 75 percent of
    // the nominal width (12 at 200 dpi, 18 at 300 dpi) when the resolution is known. 0 disables the check.
    public float MinimumNarrowWidth { get; } = minimumNarrowWidth;

    public BarcodeSearchOptions BarcodeSearchOptions => new();
    public int? MaximumBarcodes { get; } = 1;
}