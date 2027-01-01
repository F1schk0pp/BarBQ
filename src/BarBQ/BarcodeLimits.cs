namespace BarBQ;

public static class BarcodeLimits
{
    public const int MaxTextLength = 128;
    public const int DefaultGroupCapacity = 32;

    // Every row buffer is sized by the width in the file header, so a few hundred bytes could request gigabytes.
    // A0 landscape at 600 dpi is about 28,100 pixels wide.
    public const int MaxImageWidth = 65_535;

    internal static void EnsureImageWidth(int width)
    {
        if (width > MaxImageWidth)
            throw new InvalidDataException($"Image width {width} exceeds the limit of {MaxImageWidth} pixels.");
    }
}
