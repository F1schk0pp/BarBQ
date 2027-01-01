using System.Collections.Concurrent;
using BarBQ;
using BitMiracle.LibTiff.Classic;
using ImageMagick;

namespace Tests;

// Generated test images by format and name, encoded once per test run and kept in memory.
internal static class TestPages
{
    public const string ItfMultiple = "itf_multiple";
    public const string PatchSheet = "patch_sheet";
    public const string NoBarcode = "no_barcode";

    // Every encoding of the three pages above. Each one must decode to identical results.
    public static readonly string[] Formats =
    [
        "BMP", "JPG", "JPG_PROGRESSIVE", "PNG", "TIFF_G3", "TIFF_G4", "TIFF_JPEG", "TIFF_LZW", "TIFF_PACKBITS",
        "TIFF_RLE", "TIFF_UNCOMPRESSED", "TIFF_ZIP"
    ];

    // The two outputs of a document scanner for one sheet: bilevel G4 and a colour JPEG.
    public static readonly string[] ScannerFormats = ["TIFF_G4", "JPG"];

    public static readonly string[] ScannedPages =
        ["scan_cover", "scan_divider_2", "scan_divider_3", "scan_divider_4", "scan_divider_5", "scan_orientations"];

    private static readonly string[] SymbolPages =
        ["code128", "code128_full_height", "code39", "code39_full_ascii", "ean13"];

    private static readonly ConcurrentDictionary<string, Lazy<GrayPage>> Pages = new();
    private static readonly ConcurrentDictionary<(string Format, string Name), Lazy<byte[]>> Files = new();

    public static IEnumerable<(string Format, string Name)> All()
    {
        foreach (var format in Formats)
        foreach (var name in (string[])[ItfMultiple, PatchSheet, NoBarcode])
            yield return (format, name);

        foreach (var format in ScannerFormats)
        foreach (var name in ScannedPages)
            yield return (format, name);

        foreach (var name in SymbolPages)
            yield return ("PNG", name);
    }

    public static MemoryStream Open(string format, string name)
    {
        var bytes = Files.GetOrAdd((format, name), key => new Lazy<byte[]>(() => Encode(key.Format, key.Name))).Value;
        return new MemoryStream(bytes, writable: false);
    }

    public static IReadOnlyList<ManagedBarcodeResult> Scan(string format, string name,
        params BarcodeOptionProfile[] profiles)
        => Scan(format, name, new BarcodeScanner(), profiles);

    public static IReadOnlyList<ManagedBarcodeResult> Scan(string format, string name, BarcodeScanner scanner,
        params BarcodeOptionProfile[] profiles)
    {
        using var stream = Open(format, name);
        return scanner.Scan(stream, profiles);
    }

    // Sorted values of one symbology: a multiset comparison that does not depend on finalization order.
    public static string[] Values(this IEnumerable<ManagedBarcodeResult> results, BarcodeSymbology symbology)
        => results.Where(r => r.Symbology == symbology).Select(r => r.Value).Order(StringComparer.Ordinal).ToArray();

    private static byte[] Encode(string format, string name)
    {
        var page = Pages.GetOrAdd(name, key => new Lazy<GrayPage>(() => Create(key).Render())).Value;

        return format switch
        {
            "BMP" => PageEncoder.Bmp(page),
            "JPG" when name.StartsWith("scan_", StringComparison.Ordinal)
                => PageEncoder.Jpeg(SamplePages.WithPaperTone(page, seed: 20), 85),
            "JPG" => PageEncoder.Jpeg(page),
            "JPG_PROGRESSIVE" => ProgressiveJpeg(page),
            "PNG" when SymbolPages.Contains(name) && name != "code128_full_height" => PageEncoder.PngRgba(page),
            "PNG" => PageEncoder.Png(page),
            "TIFF_G3" => PageEncoder.TiffBilevel(page, Compression.CCITTFAX3),
            "TIFF_G4" => PageEncoder.TiffBilevel(page, Compression.CCITTFAX4),
            "TIFF_JPEG" => PageEncoder.TiffJpeg(page),
            "TIFF_LZW" => PageEncoder.TiffBilevel(page, Compression.LZW, 100),
            "TIFF_PACKBITS" => PageEncoder.TiffBilevel(page, Compression.PACKBITS, 100),
            "TIFF_RLE" => PageEncoder.TiffBilevel(page, Compression.CCITTRLE, 100),
            "TIFF_UNCOMPRESSED" => PageEncoder.TiffBilevel(page, Compression.NONE, 100),
            "TIFF_ZIP" => PageEncoder.TiffBilevel(page, Compression.DEFLATE, 100),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
        };
    }

    private static SyntheticPage Create(string name) => name switch
    {
        ItfMultiple => SamplePages.ItfMultiple(),
        PatchSheet => SamplePages.PatchSheet(),
        NoBarcode => SamplePages.NoBarcode(),
        "scan_cover" => SamplePages.ScannedCover("00000001", seed: 10),
        "scan_divider_2" => SamplePages.ScannedDivider("22222222", seed: 11),
        "scan_divider_3" => SamplePages.ScannedDivider("33333333", seed: 12),
        "scan_divider_4" => SamplePages.ScannedDivider("44444444", seed: 13),
        "scan_divider_5" => SamplePages.ScannedDivider("55555555", seed: 14),
        "scan_orientations" => SamplePages.ScannedOrientations("77777777", seed: 15),
        "code128" => Symbol(Code128TestEncoder.Elements(Code128TestEncoder.C(Code128Value), 8), 1100),
        // Bars reach the first and last row: there is no white row above or below the symbol.
        "code128_full_height" => new SyntheticPage(600, 120)
            .Draw(Code128TestEncoder.Elements(Code128TestEncoder.C(Code128Value)), 40, 0, 120),
        "code39" => Symbol(Code39TestEncoder.Elements("ABC-1234", 10, 25), 1100),
        "code39_full_ascii" => Symbol(Code39TestEncoder.Elements("A+A-1234", 10, 25), 1100),
        "ean13" => Symbol(Ean13TestEncoder.Elements("9780201379624", 14), 1100),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    // 38 digits, the length of a GUID written as a decimal number.
    public const string Code128Value = "12345678901234567890123456789012345678";

    private static SyntheticPage Symbol(int[] elements, int height)
        => new SyntheticPage(elements.Sum() + 400, height + 400).Draw(elements, 200, 200, height);

    // Skia and LibTiff write baseline JPEG only.
    private static byte[] ProgressiveJpeg(GrayPage page)
    {
        var settings = new PixelReadSettings((uint)page.Width, (uint)page.Height, StorageType.Char, "I");
        using var image = new MagickImage();
        image.ReadPixels(page.Pixels, settings);
        image.Format = MagickFormat.Pjpeg;
        image.Quality = 90;
        return image.ToByteArray();
    }
}
