using BarBQ;
using BarBQ.Barcodes.Patchcode;

namespace Tests;

[Category("PatchCode")]
public sealed class PatchCodeTests
{
    private static List<DecodedSymbol> Decode(int[] runs, PatchCodeOptions options)
        => RowDecode.All<PatchCodeDecoder, PatchCodeOptions>(runs, options);

    // ---- Generated pages --------------------------------------------------------------------------

    public static IEnumerable<string> Formats() => TestPages.Formats;

    [Test]
    [MethodDataSource(nameof(Formats))]
    public async Task Patch2_page_decodes_identically_in_every_format(string format)
    {
        // Patch 2 printed down both page edges, ITF 00000042 top right. A profile reports at most one patch.
        var results = TestPages.Scan(format, TestPages.PatchSheet,
            new PatchCodeOptions(PatchCodeTypes.Patch2));

        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
        await Assert.That(results[0].Bounds.Height).IsGreaterThanOrEqualTo(30);
    }

    [Test]
    public async Task Other_accepted_types_ignore_the_patch2_page()
    {
        var results = TestPages.Scan("PNG", TestPages.PatchSheet,
            new PatchCodeOptions(PatchCodeTypes.All & ~PatchCodeTypes.Patch2));

        await Assert.That(results).IsEmpty();
    }

    // ---- Row decoding -----------------------------------------------------------------------------

    [Test]
    [Arguments('1')]
    [Arguments('2')]
    [Arguments('3')]
    [Arguments('4')]
    [Arguments('6')]
    [Arguments('T')]
    public async Task Decodes_every_patch_type(char patch)
    {
        var decoded = Decode(PatchCodeTestEncoder.Row(patch), new PatchCodeOptions());

        await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo([patch.ToString()]);
        await Assert.That(decoded[0].Validation.Performed).IsFalse(); // no check character
    }

    [Test]
    [Arguments(PatchCodeTypes.Patch2, '2', true)]
    [Arguments(PatchCodeTypes.Patch2, '3', false)]
    [Arguments(PatchCodeTypes.Patch2 | PatchCodeTypes.PatchT, 'T', true)]
    [Arguments(PatchCodeTypes.None, '2', false)]
    public async Task AcceptedTypes_filters(PatchCodeTypes accepted, char patch, bool found)
    {
        var decoded = Decode(PatchCodeTestEncoder.Row(patch), new PatchCodeOptions(accepted));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    public async Task Rejects_a_quiet_zone_below_the_option()
    {
        // Narrow bars are 10 px; 29 px is just under the default three narrow bars.
        await Assert.That(Decode(RunLayout.Row(29, PatchCodeTestEncoder.Elements('2')), new PatchCodeOptions())).IsEmpty();
        await Assert.That(Decode(RunLayout.Row(30, PatchCodeTestEncoder.Elements('2')), new PatchCodeOptions())).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(10, 15, false)]   // ratio 1.5: below the 1.8 floor on the mean ratio
    [Arguments(10, 20, true)]    // ratio 2.0
    [Arguments(10, 34, true)]    // ratio 3.4
    [Arguments(10, 36, false)]   // ratio 3.6: above the 3.5 ceiling
    public async Task Wide_to_narrow_ratio_window(int narrow, int wide, bool found)
    {
        var runs = RunLayout.Row(60, PatchCodeTestEncoder.Elements('2', narrow, wide));

        await Assert.That(Decode(runs, new PatchCodeOptions()).Count == 1).IsEqualTo(found);
    }

    [Test]
    public async Task Parts_of_an_ordinary_barcode_are_not_a_patch()
    {
        // A wide space of a 3:1 label is exactly three narrow bars wide and passes as the quiet zone. Without the
        // size check every one of these labels contains a "patch" with 4 px bars.
        var code39 = RunLayout.Row(60, Code39TestEncoder.Elements("AKA1", 4, 12));
        var itf = RunLayout.Row(60, Itf25TestEncoder.Elements("12345678", 4, 12));

        await Assert.That(Decode(code39, new PatchCodeOptions(minimumNarrowWidth: 0))).IsNotEmpty();
        await Assert.That(Decode(code39, new PatchCodeOptions())).IsEmpty();
        await Assert.That(Decode(itf, new PatchCodeOptions())).IsEmpty();
    }

    [Test]
    public async Task A_label_above_the_patch_does_not_use_up_its_quota()
    {
        var page = new SyntheticPage(800, 500)
            .Draw(Code39TestEncoder.Elements("AKA1", 4, 12), 60, 20, 100)
            .Draw(PatchCodeTestEncoder.Elements('2', 16, 40), 100, 250, 200);

        using var stream = page.ToPng();
        var results = new BarcodeScanner().Scan(stream, new PatchCodeOptions(minimumNarrowWidth: 12));

        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
    }

    [Test]
    [Arguments(10f, true)]
    [Arguments(10.5f, false)]
    public async Task MinimumNarrowWidth_is_inclusive(float minimum, bool found)
    {
        var decoded = Decode(PatchCodeTestEncoder.Row('2'), new PatchCodeOptions(minimumNarrowWidth: minimum)); // 10 px

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    public async Task MinimumHeight_suppresses_short_patches()
    {
        var page = new SyntheticPage(400, 200).Draw(PatchCodeTestEncoder.Elements('2'), 100, 50, 20);

        using (var stream = page.ToPng())
            await Assert.That(new BarcodeScanner().Scan(stream, new PatchCodeOptions())).IsEmpty();     // 20 < 30 rows

        using (var stream = page.ToPng())
            await Assert.That(new BarcodeScanner().Scan(stream, new PatchCodeOptions(minimumHeight: 20)))
                .Count().IsEqualTo(1);
    }

    [Test]
    public async Task Reports_at_most_one_patch_per_profile()
    {
        var page = new SyntheticPage(800, 400)
            .Draw(PatchCodeTestEncoder.Elements('2'), 100, 20, 120)
            .Draw(PatchCodeTestEncoder.Elements('3'), 100, 250, 120);

        using var stream = page.ToPng();
        var results = new BarcodeScanner().Scan(stream, new PatchCodeOptions());

        await Assert.That(new PatchCodeOptions().MaximumBarcodes).IsEqualTo(1);
        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
    }

    // ---- Options ----------------------------------------------------------------------------------

    [Test]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "TUnitAssertions0005:Assert.That(...) should not be used with a constant value", Justification = "<Pending>")]
    public async Task Flag_values_are_stable()
    {
        // Persisted configurations store these numbers; renumbering them silently changes the selection.
        await Assert.That((int)PatchCodeTypes.None).IsEqualTo(0);
        await Assert.That((int)PatchCodeTypes.Patch1).IsEqualTo(1);
        await Assert.That((int)PatchCodeTypes.Patch2).IsEqualTo(2);
        await Assert.That((int)PatchCodeTypes.Patch3).IsEqualTo(4);
        await Assert.That((int)PatchCodeTypes.Patch4).IsEqualTo(8);
        await Assert.That((int)PatchCodeTypes.Patch6).IsEqualTo(16);
        await Assert.That((int)PatchCodeTypes.PatchT).IsEqualTo(32);
        await Assert.That((int)PatchCodeTypes.All).IsEqualTo(63);
    }

    public static IEnumerable<Func<PatchCodeOptions>> InvalidOptions()
    {
        yield return () => new PatchCodeOptions((PatchCodeTypes)64);
        yield return () => new PatchCodeOptions(quietZoneModules: 0.5f);
        yield return () => new PatchCodeOptions(minimumHeight: 0);
        yield return () => new PatchCodeOptions(minimumWideRatio: 1.0f);
        yield return () => new PatchCodeOptions(minimumWideRatio: 2.5f);
        yield return () => new PatchCodeOptions(minimumNarrowWidth: -1f);
        yield return () => new PatchCodeOptions(minimumNarrowWidth: float.NaN);
    }

    [Test]
    [MethodDataSource(nameof(InvalidOptions))]
    public async Task ValidateOptions_rejects(PatchCodeOptions options)
    {
        await Assert.That(() => PatchCodeDecoder.ValidateOptions(options)).Throws<ArgumentException>();
    }
}
