namespace Tests;

internal static class RunLayout
{
    // Decoder input layout: runs[0] is black (here empty), then white and black alternate:
    // [0, quiet, symbol..., quiet, symbol..., quiet]. Every symbol starts and ends with a bar.
    public static int[] Row(int quiet, params int[][] symbols)
    {
        var runs = new List<int> { 0, quiet };

        foreach (var symbol in symbols)
        {
            if (symbol.Length % 2 == 0)
                throw new ArgumentException("A symbol must start and end with a bar (odd element count).");

            runs.AddRange(symbol);
            runs.Add(quiet);
        }

        return runs.ToArray();
    }

    // Module string ('1' = bar, '0' = space, starting with '1') to element widths in pixels.
    public static int[] FromModules(string modules, int moduleWidth)
    {
        if (modules.Length == 0 || modules[0] != '1' || modules[^1] != '1')
            throw new ArgumentException("A module string must start and end with a bar.", nameof(modules));

        var elements = new List<int>();
        var run = 1;

        for (var i = 1; i < modules.Length; i++)
        {
            if (modules[i] == modules[i - 1])
            {
                run++;
                continue;
            }

            elements.Add(run * moduleWidth);
            run = 1;
        }

        elements.Add(run * moduleWidth);
        return elements.ToArray();
    }

    // Ink spread: every bar gains `pixels`, every space loses them. Negative values print the bars too thin.
    public static int[] Spread(int[] elements, int pixels)
        => elements.Select((width, i) => width + ((i & 1) == 0 ? pixels : -pixels)).ToArray();

    // Element-width digits ("212222") to pixels.
    public static IEnumerable<int> FromWidths(string widths, int moduleWidth)
        => widths.Select(c => (c - '0') * moduleWidth);
}
