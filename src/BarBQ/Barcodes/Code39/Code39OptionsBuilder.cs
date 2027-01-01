namespace BarBQ.Barcodes.Code39;

public sealed class Code39OptionsBuilder
{
    private Code39Mode _mode = Code39Mode.Standard;
    private float _quietZoneModules = 10;
    private int _minimumNarrowWidth = 1;
    private bool _validateCheckDigit;
    private byte? _exactLength;
    private byte _minLength = 1;
    private byte _maxLength = 64;
    private int? _maximumBarcodes;

    public Code39OptionsBuilder Mode(Code39Mode mode)
    {
        _mode = mode;
        return this;
    }

    public Code39OptionsBuilder Standard()
    {
        return Mode(Code39Mode.Standard);
    }

    public Code39OptionsBuilder FullAscii()
    {
        return Mode(Code39Mode.FullAscii);
    }

    public Code39OptionsBuilder AutoDetect()
    {
        return Mode(Code39Mode.Auto);
    }

    public Code39OptionsBuilder ValidateCheckDigit(bool validate = true)
    {
        _validateCheckDigit = validate;
        return this;
    }

    public Code39OptionsBuilder QuietZone(float elements)
    {
        _quietZoneModules = elements;
        return this;
    }

    public Code39OptionsBuilder MinNarrowWidth(int pixels)
    {
        _minimumNarrowWidth = pixels;
        return this;
    }

    public Code39OptionsBuilder MaxBarcodes(int count)
    {
        _maximumBarcodes = count;
        return this;
    }

    public Code39OptionsBuilder ExactLength(int length)
    {
        _exactLength = OptionGuard.Byte(length, nameof(length));
        return this;
    }

    public Code39OptionsBuilder Length(int min, int max)
    {
        OptionGuard.Range(min, max);
        _minLength = OptionGuard.Byte(min, nameof(min));
        _maxLength = OptionGuard.Byte(max, nameof(max));
        _exactLength = null;
        return this;
    }

    public Code39Options Build()
    {
        return new Code39Options(
            _mode,
            _quietZoneModules,
            _minimumNarrowWidth,
            _validateCheckDigit,
            _exactLength,
            _minLength,
            _maxLength,
            _maximumBarcodes);
    }
}
