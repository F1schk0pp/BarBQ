namespace BarBQ.Barcodes.Ean13;

public sealed class Ean13OptionsBuilder
{
    private float _quietZoneModules = 11;
    private int _minimumModuleWidth = 1;
    private int? _maximumBarcodes;

    public Ean13OptionsBuilder QuietZone(float modules)
    {
        _quietZoneModules = modules;
        return this;
    }

    public Ean13OptionsBuilder MinModuleWidth(int pixels)
    {
        _minimumModuleWidth = pixels;
        return this;
    }

    public Ean13OptionsBuilder MaxBarcodes(int count)
    {
        _maximumBarcodes = count;
        return this;
    }

    public Ean13Options Build()
    {
        return new Ean13Options(
            _quietZoneModules,
            _minimumModuleWidth,
            _maximumBarcodes);
    }
}
