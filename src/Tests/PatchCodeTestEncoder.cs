namespace Tests;

internal static class PatchCodeTestEncoder
{
    // Kodak patch code bar sequences (W = wide bar, N = narrow bar); the three spaces are always narrow.
    public static string Pattern(char patch) => patch switch
    {
        '1' => "WWNN",
        '2' => "WNNW",
        '3' => "WNWN",
        '4' => "NWWN",
        '6' => "NNWW",
        'T' => "NWNW",
        _ => throw new ArgumentOutOfRangeException(nameof(patch))
    };

    // Narrow 10 px, wide 25 px: the nominal 2.5 ratio.
    public static int[] Elements(char patch, int narrow = 10, int wide = 25)
    {
        var bars = Pattern(patch);
        var elements = new List<int>();

        for (var i = 0; i < 4; i++)
        {
            if (i > 0)
                elements.Add(narrow);

            elements.Add(bars[i] == 'W' ? wide : narrow);
        }

        return elements.ToArray();
    }

    // Quiet zone 60 px = 6 narrow bars; the default option requires 3.
    public static int[] Row(params char[] patches) => RunLayout.Row(60, patches.Select(p => Elements(p)).ToArray());
}
