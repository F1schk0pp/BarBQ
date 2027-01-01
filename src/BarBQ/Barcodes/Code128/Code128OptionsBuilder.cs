namespace BarBQ.Barcodes.Code128;

public sealed class Code128OptionsBuilder
{
    private float _quietZoneModules = 10;
    private int _minimumModuleWidth = 1;
    private byte? _exactLength;
    private byte _minLength = 1;
    private byte _maxLength = 80;
    private int? _maximumBarcodes;

    public Code128OptionsBuilder QuietZone(float modules)
    {
        _quietZoneModules = modules;
        return this;
    }

    public Code128OptionsBuilder MinModuleWidth(int pixels)
    {
        _minimumModuleWidth = pixels;
        return this;
    }

    public Code128OptionsBuilder MaxBarcodes(int count)
    {
        _maximumBarcodes = count;
        return this;
    }

    public Code128OptionsBuilder ExactLength(int length)
    {
        _exactLength = OptionGuard.Byte(length, nameof(length));
        return this;
    }

    public Code128OptionsBuilder Length(int min, int max)
    {
        OptionGuard.Range(min, max);
        _minLength = OptionGuard.Byte(min, nameof(min));
        _maxLength = OptionGuard.Byte(max, nameof(max));
        _exactLength = null;
        return this;
    }

    public Code128Options Build()
    {
        return new Code128Options(
            _quietZoneModules,
            _minimumModuleWidth,
            _exactLength,
            _minLength,
            _maxLength,
            _maximumBarcodes);
    }
}
