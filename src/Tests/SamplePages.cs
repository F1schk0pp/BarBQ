namespace Tests;

// Generated pages with the layout of scanned separator sheets: same size, label positions and bar widths
// as 200 and 300 dpi scans, but no real document content. Every page is identical on every run.
internal static class SamplePages
{
    // ITF: five labels of different size, 10000002 four times and 10000001 once. A4 at 300 dpi.
    public static SyntheticPage ItfMultiple() => new SyntheticPage(2479, 3508)
        .Draw(Itf25TestEncoder.Elements("10000002", 5, 11), 1650, 558, 190)
        .Draw(Itf25TestEncoder.Elements("10000002", 6, 15), 622, 683, 280)
        .Draw(Itf25TestEncoder.Elements("10000002", 8, 17), 1059, 1233, 440)
        .Draw(Itf25TestEncoder.Elements("10000001", 8, 17), 1544, 1999, 440)
        .Draw(Itf25TestEncoder.Elements("10000002", 9, 20), 442, 2043, 440)
        .Cells(900, 260, 70, 4, 10, seed: 1)
        .Cells(900, 2900, 90, 3, 6, seed: 2);

    // Patch 2 down both page edges and across top and bottom, ITF 00000042 top right. 200 dpi.
    public static SyntheticPage PatchSheet() => PatchFrame(new SyntheticPage(1650, 2378), 16, 40)
        .Draw(Itf25TestEncoder.Elements("00000042", 3, 7), 1090, 410, 120)
        .Cells(640, 980, 40, 4, 9, seed: 3)
        .Specks(40, seed: 4);

    // A crooked strip of paper on a black scanner background, with dirt and print remains. No barcode.
    public static SyntheticPage NoBarcode()
    {
        const int width = 1197, height = 463;
        var page = new SyntheticPage(width, height);

        for (var x = 0; x < width; x++)
        {
            var edge = x * 60 / width;
            page.Fill(x, 0, 1, edge).Fill(x, height - 90 + edge, 1, 90);
        }

        for (var y = 0; y < height; y++)
            page.Fill(0, y, 30 - y * 30 / height, 1).Fill(width - y * 40 / height, y, 40, 1);

        return page.Cells(100, 270, 12, 5, 6, seed: 5).Cells(1060, 130, 3, 9, 7, seed: 6).Specks(60, seed: 7);
    }

    // Cover sheet: patch 2 frame, one label, a 2D-code-like block. 300 dpi.
    public static SyntheticPage ScannedCover(string value, int seed) => PatchFrame(new SyntheticPage(2477, 3585), 24, 60)
        .Draw(Itf25TestEncoder.Elements(value, 5, 13), 1573, 590, 205)
        .Cells(480, 2230, 50, 50, 12, seed)
        .Specks(150, seed)
        .Scanned(0.003f, seed);

    // Divider: two labels, each crossed by a 6-row scratch. Rows above and below a scratch belong to the
    // same label, so the grouping distance has to bridge it.
    public static SyntheticPage ScannedDivider(string value, int seed) => new SyntheticPage(2480, 3580)
        .Draw(Itf25TestEncoder.Elements(value, 7, 17), 1410, 984, 349)
        .Draw(Itf25TestEncoder.Elements(value, 10, 23), 574, 1778, 459)
        .Fill(1380, 1150, 600, 6, ink: false)
        .Fill(540, 2000, 800, 6, ink: false)
        .Cells(400, 650, 150, 5, 10, seed)
        .Specks(150, seed)
        .Scanned(-0.003f, seed);

    // One label in all four orientations; only the upright one can be read.
    public static SyntheticPage ScannedOrientations(string value, int seed)
    {
        var upright = Itf25TestEncoder.Elements(value, 8, 20);
        var reversed = upright.Reverse().ToArray();

        return PatchFrame(new SyntheticPage(2473, 3585), 24, 60)
            .Draw(upright, 698, 1146, 452)
            .Draw(reversed, 1300, 1960, 452)
            .DrawSideways(upright, 1440, 1160, 452)
            .DrawSideways(reversed, 690, 1820, 452)
            .Specks(150, seed)
            .Scanned(0.002f, seed);
    }

    // Adds the paper tone and sensor noise of a colour scan, which a bilevel TIFF no longer contains.
    public static GrayPage WithPaperTone(GrayPage page, int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[page.Pixels.Length];

        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(30 + page.Pixels[i] * 200 / 255 + random.Next(-10, 11));

        return page with { Pixels = pixels };
    }

    private static SyntheticPage PatchFrame(SyntheticPage page, int narrow, int wide)
    {
        var patch = PatchCodeTestEncoder.Elements('2', narrow, wide);
        var size = patch.Sum();
        var (width, height) = narrow == 16 ? (1650, 2378) : (2477, 3585);

        return page
            .DrawSideways(patch, narrow * 3, narrow * 7, width - narrow * 6)
            .DrawSideways(patch, narrow * 3, height - narrow * 7 - size, width - narrow * 6)
            .Draw(patch, narrow * 6, narrow * 18, height - narrow * 36)
            .Draw(patch, width - narrow * 6 - size, narrow * 18, height - narrow * 36);
    }
}
