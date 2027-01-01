namespace BarBQ;

internal static class OptionGuard
{
    public static byte Byte(int value, string name)
    {
        if ((uint)value > byte.MaxValue)
            throw new ArgumentOutOfRangeException(name, value, "Must be between 0 and 255.");

        return (byte)value;
    }

    public static void Range(int min, int max)
    {
        if (min > max)
            throw new ArgumentException("The minimum length must not exceed the maximum length.");
    }
}
