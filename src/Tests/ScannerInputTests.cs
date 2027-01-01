using BarBQ;
using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes.TwoOfFiveInterleaved;
using BarBQ.ImageDecoder;
using BarBQ.ImageDecoder.TiffImageDecoder;

namespace Tests;

// Images in memory, decoder options and cancellation through the public scanner API.
public sealed class ScannerInputTests
{
    private static GrayPage Page(string digits = "123456")
        => new SyntheticPage(500, 120).Draw(Itf25TestEncoder.Elements(digits), 60, 20, 60).Render();

    private static byte[] Pack(GrayPage page, int stride, bool blackIsZero)
    {
        var packed = new byte[stride * page.Height];
        for (var y = 0; y < page.Height; y++)
        {
            for (var x = 0; x < page.Width; x++)
            {
                if (page.Pixels[y * page.Width + x] >= 128 == blackIsZero)
                    packed[y * stride + x / 8] |= (byte)(0x80 >> (x % 8));
            }
        }

        return packed;
    }

    [Test]
    [Arguments(SourcePixelFormat.Grayscale8, true)]
    [Arguments(SourcePixelFormat.Rgb24, true)]
    [Arguments(SourcePixelFormat.BilevelPacked, true)]
    [Arguments(SourcePixelFormat.BilevelPacked, false)]
    public async Task An_image_in_memory_gives_the_same_results_as_its_file(SourcePixelFormat format, bool blackIsZero)
    {
        var page = Page();
        var config = new BarcodeReaderBuilder().AddItf25().Build();

        // Four extra bytes per row, as a Windows DIB can have.
        var (stride, pixels) = format switch
        {
            SourcePixelFormat.Rgb24 => (page.Width * 3, page.Pixels.SelectMany(p => new[] { p, p, p }).ToArray()),
            SourcePixelFormat.BilevelPacked => ((page.Width + 7) / 8 + 4, Pack(page, (page.Width + 7) / 8 + 4, blackIsZero)),
            _ => (page.Width, page.Pixels)
        };

        var fromMemory = config.Scan(new ImageBuffer(page.Width, page.Height, stride, format, pixels, blackIsZero));
        var fromFile = config.Scan(new MemoryStream(PageEncoder.Png(page)));

        await Assert.That(fromMemory).Count().IsEqualTo(1);
        await Assert.That(fromMemory).IsEquivalentTo(fromFile, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Scanning_an_image_in_memory_allocates_nothing_per_row()
    {
        var page = Page();
        var scanner = new BarcodeScanner();
        BarcodeOptionProfile[] profiles = [new Itf25Options()];

        for (var i = 0; i < 3; i++)
            Count();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var found = Count();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(found).IsEqualTo(1);
        await Assert.That(allocated).IsLessThan(200); // One pooled workspace object for 120 rows.

        int Count()
        {
            var count = 0;
            foreach (var _ in scanner.Enumerate(
                         new ImageBuffer(page.Width, page.Height, page.Width, SourcePixelFormat.Grayscale8, page.Pixels), profiles))
                count++;
            return count;
        }
    }

    [Test]
    public async Task An_image_in_memory_obeys_the_width_limit()
    {
        await Assert.That(() => new ImageBuffer(BarcodeLimits.MaxImageWidth, 1, 65_535, SourcePixelFormat.Grayscale8, new byte[65_535]).Width)
            .IsEqualTo(BarcodeLimits.MaxImageWidth);
        await Assert.That(() => new ImageBuffer(BarcodeLimits.MaxImageWidth + 1, 1, 65_536, SourcePixelFormat.Grayscale8, new byte[65_536]).Width)
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments(0, "111111")]
    [Arguments(1, "222222")]
    public async Task The_scanner_passes_the_tiff_page_on(int directory, string expected)
    {
        var file = PageEncoder.TiffPages(Page("111111"), Page("222222"));
        var config = new BarcodeReaderBuilder().AddItf25()
            .Build(new BarcodeScannerOptions { Tiff = new LibTiffDecoderOptions(directory) });

        await Assert.That(config.Scan(new MemoryStream(file)).Select(r => r.Value)).IsEquivalentTo([expected]);
    }

    [Test]
    public async Task The_scanner_passes_lenient_decoding_on()
    {
        var file = PageEncoder.Png(Page());
        var cut = file[..(file.Length * 3 / 4)];

        await Assert.That(() => new BarcodeScanner().Scan(new MemoryStream(cut), new Itf25Options())).Throws<InvalidDataException>();

        var lenient = new BarcodeScanner(new BarcodeScannerOptions { Skia = new SkiaDecoderOptions(stopOnError: false) });
        await Assert.That(lenient.Scan(new MemoryStream(cut), new Itf25Options()).Select(r => r.Value)).IsEquivalentTo(["123456"]);
    }

    [Test]
    public async Task Invalid_decoder_options_fail_when_the_scanner_is_created()
    {
        await Assert.That(() => new BarcodeScanner(new BarcodeScannerOptions { Tiff = new LibTiffDecoderOptions(-1) }))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => new BarcodeScanner(new BarcodeScannerOptions { Skia = new SkiaDecoderOptions(maximumDecodedBytes: 0) }))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task A_cancelled_scan_throws_before_it_reads_the_image()
    {
        var page = Page();
        var config = new BarcodeReaderBuilder().AddItf25().Build();
        var cancelled = new CancellationToken(true);

        await Assert.That(() => config.Scan(new MemoryStream([1, 2, 3]), cancelled)).Throws<OperationCanceledException>();
        await Assert.That(() => config.Scan(
                new ImageBuffer(page.Width, page.Height, page.Width, SourcePixelFormat.Grayscale8, page.Pixels), cancelled))
            .Throws<OperationCanceledException>();
    }

    [Test]
    public async Task A_running_scan_stops_at_the_next_row()
    {
        // Two labels, one above the other: the token is cancelled when the first one is reported.
        var page = new SyntheticPage(500, 400)
            .Draw(Itf25TestEncoder.Elements("111111"), 60, 20, 60)
            .Draw(Itf25TestEncoder.Elements("222222"), 60, 220, 60);
        var found = new List<string>();
        using var source = new CancellationTokenSource();

        await Assert.That(() =>
        {
            foreach (var result in new BarcodeScanner().Enumerate(page.ToPng(), source.Token, new Itf25Options()))
            {
                found.Add(result.Value.ToString());
                source.Cancel();
            }
        }).Throws<OperationCanceledException>();

        await Assert.That(found).IsEquivalentTo(["111111"]);
    }
}
