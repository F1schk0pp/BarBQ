namespace Tests;

// One rendered page: 8-bit grayscale, top-down, no row padding.
internal sealed record GrayPage(int Width, int Height, byte[] Pixels);

// Draws encoder output and page clutter as rectangles, for tests that need the full scanner pipeline
// (grouping, MaxBarcodes, contrast floor, bounds) on barcodes whose content is known exactly.
internal sealed class SyntheticPage(int width, int height)
{
    private readonly List<(int X, int Y, int Width, int Height, bool Ink, byte? Gray)> _rectangles = [];
    private float _skew;
    private int _scannerSeed = -1;

    // Elements start with a bar; bars run vertically from y to y + height.
    public SyntheticPage Draw(int[] elements, int x, int y, int height, byte? gray = null)
    {
        for (var i = 0; i < elements.Length; x += elements[i++])
        {
            if ((i & 1) == 0)
                Fill(x, y, elements[i], height, gray: gray);
        }

        return this;
    }

    // The same symbol turned by 90 degrees: bars run horizontally, which a row scanner must not read.
    public SyntheticPage DrawSideways(int[] elements, int x, int y, int width)
    {
        for (var i = 0; i < elements.Length; y += elements[i++])
        {
            if ((i & 1) == 0)
                Fill(x, y, width, elements[i]);
        }

        return this;
    }

    public SyntheticPage Fill(int x, int y, int width, int height, bool ink = true, byte? gray = null)
    {
        _rectangles.Add((x, y, width, height, ink, gray));
        return this;
    }

    // Dust: isolated dark specks of 1 to 4 pixels. They also hit labels and quiet zones.
    public SyntheticPage Specks(int count, int seed)
    {
        var random = new Random(seed);

        for (var i = 0; i < count; i++)
            Fill(random.Next(width), random.Next(height), random.Next(1, 5), random.Next(1, 5));

        return this;
    }

    // A block of square cells, half of them dark: stands in for 2D codes and dense print next to the labels.
    public SyntheticPage Cells(int x, int y, int columns, int rows, int size, int seed)
    {
        var random = new Random(seed);

        for (var i = 0; i < columns * rows; i++)
        {
            if (random.Next(2) == 0)
                Fill(x + i % columns * size, y + i / columns * size, size, size);
        }

        return this;
    }

    // Scanner geometry: the page leans by `skew` pixels per row, and each bar edge is off by one pixel in
    // about a third of the rows.
    public SyntheticPage Scanned(float skew, int seed)
    {
        _skew = skew;
        _scannerSeed = seed;
        return this;
    }

    public GrayPage Render(byte paper = 255, byte ink = 0)
    {
        var pixels = new byte[width * height];
        pixels.AsSpan().Fill(paper);
        var random = _scannerSeed < 0 ? null : new Random(_scannerSeed);

        foreach (var (x, y, w, h, isInk, gray) in _rectangles)
        {
            for (var row = Math.Max(y, 0); row < Math.Min(y + h, height); row++)
            {
                var shift = (int)(row * _skew);
                var left = Math.Clamp(x + shift + Jitter(random), 0, width);
                var right = Math.Clamp(x + w + shift + Jitter(random), left, width);
                pixels.AsSpan(row * width + left, right - left).Fill(gray ?? (isInk ? ink : paper));
            }
        }

        return new GrayPage(width, height, pixels);
    }

    public MemoryStream ToPng(byte paper = 255, byte ink = 0) => new(PageEncoder.Png(Render(paper, ink)));

    private static int Jitter(Random? random) => random?.Next(6) switch { 0 => -1, 1 => 1, _ => 0 };
}
