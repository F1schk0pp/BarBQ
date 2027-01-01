namespace BarBQ.Barcodes.TwoOfFiveInterleaved;

public sealed class Itf25OptionsBuilder
{
    private int? _exactLength;
    private byte _minLength = 2;
    private byte _maxLength = 64;
    private int? _maximumBarcodes;
    private bool _validateMod10CheckDigit;
    private int? _minThickBarWidth;
    private int? _maxThickBarWidth;
    private float _quietZoneModules = 10;

    public Itf25OptionsBuilder ExactLength(int length)
    {
        _exactLength = length;
        return this;
    }

    public Itf25OptionsBuilder ValidateMod10(bool validate = true)
    {
        _validateMod10CheckDigit = validate;
        return this;
    }

    public Itf25OptionsBuilder QuietZone(float modules)
    {
        _quietZoneModules = modules;
        return this;
    }

    public Itf25OptionsBuilder MaxBarcodes(int count)
    {
        _maximumBarcodes = count;
        return this;
    }

    public Itf25OptionsBuilder Length(int min, int max)
    {
        OptionGuard.Range(min, max);
        _minLength = OptionGuard.Byte(min, nameof(min));
        _maxLength = OptionGuard.Byte(max, nameof(max));
        _exactLength = null;
        return this;
    }

    public Itf25OptionsBuilder ThickBarWidth(int? min, int? max)
    {
        _minThickBarWidth = min;
        _maxThickBarWidth = max;
        return this;
    }

    public Itf25Options Build()
    {
        return new Itf25Options(
            _exactLength,
            _minLength,
            _maxLength,
            _maximumBarcodes,
            _validateMod10CheckDigit,
            _minThickBarWidth,
            _maxThickBarWidth,
            _quietZoneModules);
    }
}
