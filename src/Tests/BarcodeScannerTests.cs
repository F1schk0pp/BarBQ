using System.Buffers.Binary;
using BarBQ;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.TwoOfFiveInterleaved;
using BitMiracle.LibTiff.Classic;

namespace Tests;

// Scanner-level behaviour: grouping, profiles, limits and guards. Per-symbology decoding lives in
// Itf25Tests, Code128Tests, Code39FullAsciiTests, Ean13Tests and PatchCodeTests.
public class BarcodeScannerTests
{
    // ---- Every page -------------------------------------------------------------------------------

    public static IEnumerable<(string Format, string Name)> GetAllCases() => TestPages.All();

    [Test]
    [MethodDataSource(nameof(GetAllCases))]
    public async Task ScanAllImages(string format, string name)
    {
        // Smoke test: every page decodes without throwing, and every result is well-formed.
        var results = TestPages.Scan(format, name,
            new Itf25Options(exactLength: 8, maximumBarcodes: 1),
            new PatchCodeOptions(PatchCodeTypes.Patch2));

        foreach (var result in results)
        {
            await Assert.That(result.Value).IsNotEmpty();
            await Assert.That(result.Bounds.X).IsGreaterThanOrEqualTo(0);
            await Assert.That(result.Bounds.Y).IsGreaterThanOrEqualTo(0);
            await Assert.That(result.Bounds.Width).IsPositive();
            await Assert.That(result.Bounds.Height).IsPositive();
            await Assert.That(result.Confidence).IsBetween(0, 1);
        }
    }

    public static IEnumerable<string> Formats() => TestPages.Formats;

    [Test]
    [MethodDataSource(nameof(Formats))]
    public async Task Broken_image_yields_nothing(string format)
    {
        var results = TestPages.Scan(format, TestPages.NoBarcode,
            new Itf25Options(), new Code128Options(), new Code39Options(), new Ean13Options(), new PatchCodeOptions());

        await Assert.That(results).IsEmpty();
    }

    // ---- Scanned sheets: skew, ragged edges, dust and scratches --------------------------------------

    public static IEnumerable<string> ScannerFormats() => TestPages.ScannerFormats;

    [Test]
    [MethodDataSource(nameof(ScannerFormats))]
    public async Task Scanned_cover_yields_the_label_and_the_patch(string format)
    {
        var results = TestPages.Scan(format, "scan_cover",
            new Itf25Options(exactLength: 8, maximumBarcodes: 1), new PatchCodeOptions(PatchCodeTypes.Patch2));

        // Exact results: a page that yields nothing, or anything extra, fails.
        await Assert.That(results.Values(BarcodeSymbology.Interleaved2Of5)).IsEquivalentTo(["00000001"]);
        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
        await Assert.That(results).Count().IsEqualTo(2);
    }

    [Test]
    [MethodDataSource(nameof(ScannerFormats))]
    public async Task Only_the_upright_label_of_four_orientations_is_read(string format)
    {
        var results = TestPages.Scan(format, "scan_orientations",
            new Itf25Options(exactLength: 8), new PatchCodeOptions(PatchCodeTypes.Patch2));

        await Assert.That(results.Values(BarcodeSymbology.Interleaved2Of5)).IsEquivalentTo(["77777777"]);
        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
        await Assert.That(results).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments("scan_divider_2", "22222222")]
    [Arguments("scan_divider_3", "33333333")]
    [Arguments("scan_divider_4", "44444444")]
    [Arguments("scan_divider_5", "55555555")]
    public async Task Every_printed_label_is_reported_once(string name, string value)
    {
        // No MaxBarcodes: the count is the number of labels on paper, although a scratch crosses each one.
        foreach (var format in TestPages.ScannerFormats)
        {
            var results = TestPages.Scan(format, name, new Itf25Options(exactLength: 8));

            await Assert.That(results.Values(BarcodeSymbology.Interleaved2Of5)).IsEquivalentTo([value, value]);
        }
    }

    [Test]
    public async Task A_grouping_distance_below_the_scratch_splits_labels()
    {
        // Guards the pages themselves: without the scratch the test above could not catch a smaller default.
        var scanner = new BarcodeScanner(new BarcodeScannerOptions
        {
            Grouping = new ScanGroupingOptions(2, 4, 0.5f, 0.35f)
        });

        var results = TestPages.Scan("TIFF_G4", "scan_divider_2", scanner, new Itf25Options(exactLength: 8));

        // Two labels are printed. Dust may split a label further, so the exact count is not the point.
        await Assert.That(results).Count().IsGreaterThan(2);
    }

    // ---- Image width ------------------------------------------------------------------------------

    [Test]
    public async Task A_tiny_tiff_with_a_huge_width_is_rejected_before_it_allocates()
    {
        // A valid G4 file whose header claims 100,000,000 pixels. It used to allocate 2.1 GB.
        var file = PageEncoder.TiffBilevel(new SyntheticPage(600, 100).Render(), Compression.CCITTFAX4);
        SetTiffWidth(file, 100_000_000);

        var (error, allocated) = ScanAndMeasure(file);

        await Assert.That(error).IsTypeOf<InvalidDataException>();
        await Assert.That(error!.Message).Contains("100000000");
        await Assert.That(allocated).IsLessThan(4 * 1024 * 1024);
    }

    [Test]
    [Arguments(BarcodeLimits.MaxImageWidth, true)]
    [Arguments(BarcodeLimits.MaxImageWidth + 1, false)]
    public async Task The_width_limit_is_inclusive_in_tiff_and_png(int width, bool accepted)
    {
        var page = new SyntheticPage(width, 30).Draw(Itf25TestEncoder.Elements("12345678"), 60, 5, 20).Render();

        foreach (var file in new[] { PageEncoder.TiffBilevel(page, Compression.CCITTFAX4), PageEncoder.Png(page) })
        {
            var (error, _) = ScanAndMeasure(file);

            if (accepted)
                await Assert.That(error).IsNull();
            else
                await Assert.That(error).IsTypeOf<InvalidDataException>();
        }
    }

    private static (Exception? Error, long Allocated) ScanAndMeasure(byte[] file)
    {
        using var stream = new MemoryStream(file);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Exception? error = null;

        try
        {
            new BarcodeScanner().Scan(stream, new Itf25Options());
        }
        catch (Exception e)
        {
            error = e;
        }

        return (error, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // Overwrites ImageWidth (tag 256) in the first directory of a little-endian TIFF.
    internal static void SetTiffWidth(Span<byte> file, int width)
    {
        var directory = BinaryPrimitives.ReadInt32LittleEndian(file[4..]);
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(file[directory..]);

        for (var i = 0; i < entries; i++)
        {
            var entry = file.Slice(directory + 2 + i * 12, 12);
            if (BinaryPrimitives.ReadUInt16LittleEndian(entry) != 256)
                continue;

            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], 4); // LONG
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], width);
            return;
        }

        throw new InvalidOperationException("The file has no ImageWidth tag.");
    }

    // ---- Damaged rows -----------------------------------------------------------------------------

    [Test]
    [Arguments(20, 1)]      // first rows of the label: the wrong value ends first and used up the quota
    [Arguments(20, null)]
    [Arguments(60, 1)]      // middle
    [Arguments(60, null)]
    [Arguments(117, 1)]     // last rows: the wrong value ends after the label
    [Arguments(117, null)]
    public async Task Damaged_rows_with_another_value_do_not_displace_the_label(int damagedRow, int? maximumBarcodes)
    {
        var page = new SyntheticPage(600, 200)
            .Draw(Itf25TestEncoder.Elements("12345678"), 60, 20, 100)
            .Fill(60, damagedRow, 400, 3, ink: false)
            .Draw(Itf25TestEncoder.Elements("12345778"), 60, damagedRow, 3);

        using var stream = page.ToPng();
        var results = new BarcodeScanner().Scan(stream, new Itf25Options(maximumBarcodes: maximumBarcodes));

        await Assert.That(results.Select(r => r.Value)).IsEquivalentTo(["12345678"]);
    }

    [Test]
    public async Task Damage_followed_by_unreadable_rows_waits_for_the_label()
    {
        // 3 wrong rows, 6 blank rows, then the label: when the wrong group expires the label has only 3 rows.
        var page = new SyntheticPage(600, 200)
            .Draw(Itf25TestEncoder.Elements("12345778"), 60, 20, 3)
            .Draw(Itf25TestEncoder.Elements("12345678"), 60, 29, 90);

        using var stream = page.ToPng();
        var results = new BarcodeScanner().Scan(stream, new Itf25Options(maximumBarcodes: 1));

        await Assert.That(results.Select(r => r.Value)).IsEquivalentTo(["12345678"]);
    }

    [Test]
    [Arguments(0, 12, 100)]
    [Arguments(4, 12, 100)]
    [Arguments(4, 100, 12)]
    [Arguments(0, 100, 12)]
    public async Task Labels_printed_close_together_are_both_reported(int gap, int firstHeight, int secondHeight)
    {
        var page = new SyntheticPage(600, 260)
            .Draw(Itf25TestEncoder.Elements("12345678"), 60, 20, firstHeight)
            .Draw(Itf25TestEncoder.Elements("12345778"), 60, 20 + firstHeight + gap, secondHeight);

        using var stream = page.ToPng();
        var results = new BarcodeScanner().Scan(stream, new Itf25Options());

        await Assert.That(results.Select(r => r.Value)).IsEquivalentTo(["12345678", "12345778"]);
    }

    // ---- Profiles ---------------------------------------------------------------------------------

    [Test]
    public async Task A_profile_that_reached_MaxBarcodes_stops_occupying_groups()
    {
        // Code 39 "AB" on top, then "CD" next to ITF "123456". Code 39 is complete after "AB". If its profile
        // stayed active, "CD" would compete with the ITF barcode for the only group.
        var page = new SyntheticPage(900, 320)
            .Draw(Code39TestEncoder.Elements("AB"), 60, 20, 60)
            .Draw(Code39TestEncoder.Elements("CD"), 60, 200, 60)
            .Draw(Itf25TestEncoder.Elements("123456"), 500, 200, 60);

        using var stream = page.ToPng();
        var results = new BarcodeScanner(new BarcodeScannerOptions { GroupCapacity = 1 })
            .Scan(stream, new Code39Options(maximumBarcodes: 1), new Itf25Options());

        await Assert.That(results.Select(r => r.Value))
            .IsEquivalentTo(["AB", "123456"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Group_capacity_exceeded_keeps_the_strongest_candidates()
    {
        // "1234" and "5678" start first and fill both groups. "9012" starts lower and replaces only one of them.
        var page = new SyntheticPage(1300, 160)
            .Draw(Itf25TestEncoder.Elements("1234"), 60, 20, 100)
            .Draw(Itf25TestEncoder.Elements("5678"), 460, 60, 20)
            .Draw(Itf25TestEncoder.Elements("9012"), 860, 70, 10);

        using var stream = page.ToPng();
        var results = new BarcodeScanner(new BarcodeScannerOptions { GroupCapacity = 2 }).Scan(stream, new Itf25Options());

        await Assert.That(results.Select(r => r.Value)).Contains("1234");
    }

    [Test]
    public async Task Identical_options_are_separate_profiles()
    {
        var results = TestPages.Scan("PNG", TestPages.ItfMultiple,
            new Itf25Options(exactLength: 8, maximumBarcodes: 1),
            new Itf25Options(exactLength: 8, maximumBarcodes: 1));

        await Assert.That(results.Select(r => r.ProfileId).Order()).IsEquivalentTo([0, 1],
            TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task More_than_sixteen_profiles_throws()
    {
        using var stream = new MemoryStream();
        var profiles = Enumerable.Repeat<BarcodeOptionProfile>(new Itf25Options(), 17).ToArray();

        await Assert.That(() => new BarcodeScanner().Scan(stream, profiles)).Throws<ArgumentException>();
    }

    [Test]
    public async Task A_scan_can_be_enumerated_once()
    {
        await using var stream = TestPages.Open("PNG", TestPages.PatchSheet);
        var scan = new BarcodeScanner().Enumerate(stream, new PatchCodeOptions());

        foreach (var _ in scan)
        {
        }

        await Assert.That(() =>
        {
            foreach (var _ in scan)
            {
            }
        }).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Enumerate_and_Scan_return_the_same_results()
    {
        var scanned = TestPages.Scan("PNG", TestPages.ItfMultiple, new Itf25Options(exactLength: 8));

        var enumerated = new List<ManagedBarcodeResult>();
        await using (var stream = TestPages.Open("PNG", TestPages.ItfMultiple))
        {
            foreach (var result in new BarcodeScanner().Enumerate(stream, new Itf25Options(exactLength: 8)))
            {
                enumerated.Add(result.ToManaged());
            }
        }

        await Assert.That(enumerated).IsEquivalentTo(scanned, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    // ---- Scanner options --------------------------------------------------------------------------

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task MaxBarcodes_below_one_throws_for_every_symbology(int maximum)
    {
        BarcodeOptionProfile[] profiles =
        [
            new Itf25Options(maximumBarcodes: maximum), new Code128Options(maximumBarcodes: maximum),
            new Code39Options(maximumBarcodes: maximum), new Ean13Options(maximumBarcodes: maximum)
        ];

        foreach (var profile in profiles)
        {
            using var stream = new SyntheticPage(500, 50).ToPng();
            await Assert.That(() => new BarcodeScanner().Scan(stream, profile)).Throws<ArgumentOutOfRangeException>();
        }
    }

    [Test]
    public async Task RowStep_two_still_finds_every_barcode()
    {
        var everyRow = TestPages.Scan("PNG", TestPages.ItfMultiple, new Itf25Options(exactLength: 8));
        var everySecondRow = TestPages.Scan("PNG", TestPages.ItfMultiple, new BarcodeScanner(new BarcodeScannerOptions { RowStep = 2 }),
            new Itf25Options(exactLength: 8));

        await Assert.That(everySecondRow.Values(BarcodeSymbology.Interleaved2Of5))
            .IsEquivalentTo(everyRow.Values(BarcodeSymbology.Interleaved2Of5));
    }

    [Test]
    public async Task MinimumContrast_treats_faint_rows_as_blank()
    {
        // Gray 120 bars on gray 140 paper: a contrast of 20, below the default floor of 40.
        var page = new SyntheticPage(500, 120).Draw(Itf25TestEncoder.Elements("123456"), 60, 20, 60);

        using (var stream = page.ToPng(paper: 140, ink: 120))
            await Assert.That(new BarcodeScanner().Scan(stream, new Itf25Options())).IsEmpty();

        using (var stream = page.ToPng(paper: 140, ink: 120))
            await Assert.That(new BarcodeScanner(new BarcodeScannerOptions { MinimumContrast = 0 }).Scan(stream, new Itf25Options())
                .Select(r => r.Value)).IsEquivalentTo(["123456"]);
    }

    // The threshold of the whole row is 127 here, darker than any of these bars.
    [Test]
    [Arguments((byte)130, 0, 10)]   // scanner background left of the sheet
    [Arguments((byte)150, 0, 10)]
    [Arguments((byte)150, 490, 10)] // right of it
    [Arguments((byte)130, 400, 40)] // black print in the same rows
    [Arguments((byte)180, 400, 40)]
    public async Task Gray_bars_are_read_beside_black_areas(byte ink, int blackX, int blackWidth)
    {
        var page = new SyntheticPage(500, 120)
            .Draw(Itf25TestEncoder.Elements("123456"), 60, 20, 60, ink)
            .Fill(blackX, 0, blackWidth, 120);

        using var stream = page.ToPng();
        await Assert.That(new BarcodeScanner().Scan(stream, new Itf25Options()).Select(r => r.Value)).IsEquivalentTo(["123456"]);
    }

    [Test]
    public async Task Default_grouping_distance_is_eight_rows()
    {
        await Assert.That(ScanGroupingOptions.Default.MaximumLineDistance).IsEqualTo(8);
        await Assert.That(new ScanGroupingOptions().MaximumLineDistance).IsEqualTo(8);
    }

    [Test]
    [Arguments(0, 1, 40)]     // group capacity
    [Arguments(32, 0, 40)]    // row step
    [Arguments(32, 9, 40)]    // row step beyond MaximumLineDistance (8) would skip whole groups
    [Arguments(32, 1, -1)]    // contrast
    [Arguments(32, 1, 256)]
    public async Task Constructor_guards(int groupCapacity, int rowStep, int minimumContrast)
    {
        await Assert.That(() => new BarcodeScanner(new BarcodeScannerOptions
        {
            GroupCapacity = groupCapacity, RowStep = rowStep, MinimumContrast = minimumContrast
        })).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task Null_stream_throws()
    {
        await Assert.That(() => new BarcodeScanner().Scan(null!, new Itf25Options())).Throws<ArgumentNullException>();
        await Assert.That(() => new BarcodeScanner().Enumerate(null!, new Itf25Options())).Throws<ArgumentNullException>();
    }
}
