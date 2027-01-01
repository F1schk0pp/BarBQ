namespace BarBQ.Barcodes.Patchcode;

public sealed class PatchCodeOptionsBuilder
{
    private PatchCodeTypes _acceptedTypes = PatchCodeTypes.All;
    private float _quietZoneModules = 3f;
    private int _minimumHeight = 30;
    private float _minimumWideRatio = 1.5f;
    private float _minimumNarrowWidth = PatchCodeOptions.DefaultMinimumNarrowWidth;

    public PatchCodeOptionsBuilder AcceptedTypes(PatchCodeTypes types)
    {
        _acceptedTypes = types;
        return this;
    }

    public PatchCodeOptionsBuilder QuietZone(float narrowBars)
    {
        _quietZoneModules = narrowBars;
        return this;
    }

    public PatchCodeOptionsBuilder MinHeight(int rows)
    {
        _minimumHeight = rows;
        return this;
    }

    public PatchCodeOptionsBuilder MinWideRatio(float ratio)
    {
        _minimumWideRatio = ratio;
        return this;
    }

    public PatchCodeOptionsBuilder MinNarrowWidth(float pixels)
    {
        _minimumNarrowWidth = pixels;
        return this;
    }

    public PatchCodeOptions Build()
    {
        return new PatchCodeOptions(
            _acceptedTypes,
            _quietZoneModules,
            _minimumHeight,
            _minimumWideRatio,
            _minimumNarrowWidth);
    }
}
