using BarBQ;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

namespace Tests;

[Category("Fluent API")]
public sealed class FluentApiTests
{
    // ---- Option builders: defaults ----------------------------------------------------------------
    // A builder default that drifts from the struct default changes behaviour depending on which API
    // the caller used. Struct equality compares every field, including BarcodeSearchOptions.

    [Test]
    public async Task Builder_defaults_equal_struct_defaults()
    {
        await Assert.That(new Itf25OptionsBuilder().Build()).IsEqualTo(new Itf25Options());
        await Assert.That(new Code128OptionsBuilder().Build()).IsEqualTo(new Code128Options());
        await Assert.That(new Code39OptionsBuilder().Build()).IsEqualTo(new Code39Options());
        await Assert.That(new Ean13OptionsBuilder().Build()).IsEqualTo(new Ean13Options());
        await Assert.That(new PatchCodeOptionsBuilder().Build()).IsEqualTo(new PatchCodeOptions());
    }

    // ---- Option builders: every setter ------------------------------------------------------------

    [Test]
    public async Task Itf25_setters_map_to_options()
    {
        var options = new Itf25OptionsBuilder()
            .ExactLength(14).ValidateMod10().QuietZone(12).MaxBarcodes(3).ThickBarWidth(6, 11).Build();

        await Assert.That(options).IsEqualTo(new Itf25Options(exactLength: 14, maximumBarcodes: 3,
            validateMod10CheckDigit: true, minThickBarWidth: 6, maxThickBarWidth: 11, quietZoneModules: 12));
    }

    [Test]
    public async Task Code128_setters_map_to_options()
    {
        var options = new Code128OptionsBuilder().QuietZone(12).MinModuleWidth(2).MaxBarcodes(3).ExactLength(38).Build();

        await Assert.That(options).IsEqualTo(new Code128Options(12, 2, 38, maximumBarcodes: 3));
    }

    [Test]
    public async Task Code39_setters_map_to_options()
    {
        var options = new Code39OptionsBuilder()
            .FullAscii().ValidateCheckDigit().QuietZone(12).MinNarrowWidth(2).MaxBarcodes(3).Length(4, 20).Build();

        await Assert.That(options).IsEqualTo(new Code39Options(Code39Mode.FullAscii, 12, 2, true, null, 4, 20, 3));
    }

    [Test]
    [Arguments(Code39Mode.Standard)]
    [Arguments(Code39Mode.FullAscii)]
    [Arguments(Code39Mode.Auto)]
    public async Task Code39_mode_shortcuts_equal_Mode(Code39Mode mode)
    {
        var shortcut = mode switch
        {
            Code39Mode.Standard => new Code39OptionsBuilder().FullAscii().Standard(),
            Code39Mode.FullAscii => new Code39OptionsBuilder().FullAscii(),
            _ => new Code39OptionsBuilder().AutoDetect()
        };

        await Assert.That(shortcut.Build()).IsEqualTo(new Code39OptionsBuilder().Mode(mode).Build());
    }

    [Test]
    public async Task Ean13_setters_map_to_options()
    {
        var options = new Ean13OptionsBuilder().QuietZone(9).MinModuleWidth(2).MaxBarcodes(3).Build();

        await Assert.That(options).IsEqualTo(new Ean13Options(9, 2, 3));
    }

    [Test]
    public async Task PatchCode_setters_map_to_options()
    {
        var options = new PatchCodeOptionsBuilder()
            .AcceptedTypes(PatchCodeTypes.Patch2 | PatchCodeTypes.PatchT).QuietZone(5).MinHeight(50).MinWideRatio(2f)
            .MinNarrowWidth(12f).Build();

        await Assert.That(options).IsEqualTo(new PatchCodeOptions(PatchCodeTypes.Patch2 | PatchCodeTypes.PatchT, 5, 50, 2f, 12f));
    }

    [Test]
    public async Task Length_clears_a_previous_ExactLength()
    {
        await Assert.That(new Itf25OptionsBuilder().ExactLength(8).Length(4, 10).Build().BarcodeSearchOptions.ExactLength)
            .IsNull();
        await Assert.That(new Code128OptionsBuilder().ExactLength(8).Length(4, 10).Build().BarcodeSearchOptions.ExactLength)
            .IsNull();
        await Assert.That(new Code39OptionsBuilder().ExactLength(8).Length(4, 10).Build().BarcodeSearchOptions)
            .IsEqualTo(new BarcodeSearchOptions(null, 4, 10));
    }

    [Test]
    public async Task ExactLength_after_Length_wins()
    {
        var search = new Code128OptionsBuilder().Length(4, 10).ExactLength(8).Build().BarcodeSearchOptions;

        await Assert.That(search.Accepts(8)).IsTrue();
        await Assert.That(search.Accepts(9)).IsFalse();
    }

    // ---- Option builders: guards ------------------------------------------------------------------

    [Test]
    [Arguments(256)]
    [Arguments(-1)]
    public async Task Byte_sized_lengths_are_guarded(int length)
    {
        await Assert.That(() => new Code128OptionsBuilder().ExactLength(length)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => new Code39OptionsBuilder().ExactLength(length)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => new Itf25OptionsBuilder().Length(2, length)).Throws<ArgumentException>();
    }

    [Test]
    public async Task Length_rejects_min_greater_than_max()
    {
        await Assert.That(() => new Itf25OptionsBuilder().Length(10, 4)).Throws<ArgumentException>();
        await Assert.That(() => new Code128OptionsBuilder().Length(10, 4)).Throws<ArgumentException>();
        await Assert.That(() => new Code39OptionsBuilder().Length(10, 4)).Throws<ArgumentException>();
    }

    [Test]
    public async Task Out_of_range_values_build_and_fail_when_scanning()
    {
        // Current contract: builders only guard the byte conversion; the decoder's ValidateOptions runs
        // when the scan starts. Itf25OptionsBuilder.ExactLength takes any int (-4 fails as
        // "ITF exact length must be even and at least two"); 200 also passes the byte
        // guard of Code 128 but exceeds BarcodeLimits.MaxTextLength (128).
        var configuration = new BarcodeReaderBuilder().AddItf25(o => o.ExactLength(-4)).Build();
        var code128 = new BarcodeReaderBuilder().AddCode128(o => o.ExactLength(200)).Build();

        await Assert.That(() => ScanPng(configuration, TestPages.PatchSheet)).Throws<ArgumentException>(); // odd/negative ITF length
        await Assert.That(() => ScanPng(code128, "code128")).Throws<ArgumentOutOfRangeException>();
    }

    // ---- Fluent chaining --------------------------------------------------------------------------

    [Test]
    public async Task Every_builder_method_returns_the_same_instance()
    {
        var itf = new Itf25OptionsBuilder();
        var c128 = new Code128OptionsBuilder();
        var c39 = new Code39OptionsBuilder();
        var ean = new Ean13OptionsBuilder();
        var patch = new PatchCodeOptionsBuilder();
        var reader = new BarcodeReaderBuilder();

        object[] returned =
        [
            itf.ExactLength(8), itf.ValidateMod10(), itf.QuietZone(10), itf.MaxBarcodes(1), itf.Length(2, 8),
            itf.ThickBarWidth(null, null),
            c128.QuietZone(10), c128.MinModuleWidth(1), c128.MaxBarcodes(1), c128.ExactLength(8), c128.Length(1, 8),
            c39.Mode(Code39Mode.Auto), c39.Standard(), c39.FullAscii(), c39.AutoDetect(), c39.ValidateCheckDigit(),
            c39.QuietZone(10), c39.MinNarrowWidth(1), c39.MaxBarcodes(1), c39.ExactLength(8), c39.Length(1, 8),
            ean.QuietZone(11), ean.MinModuleWidth(1), ean.MaxBarcodes(1),
            patch.AcceptedTypes(PatchCodeTypes.All), patch.QuietZone(3), patch.MinHeight(30), patch.MinWideRatio(1.5f)
        ];
        object[] owners =
        [
            itf, itf, itf, itf, itf, itf, c128, c128, c128, c128, c128,
            c39, c39, c39, c39, c39, c39, c39, c39, c39, c39, ean, ean, ean, patch, patch, patch, patch
        ];

        for (var i = 0; i < returned.Length; i++)
            await Assert.That(returned[i]).IsSameReferenceAs(owners[i]);

        object[] adds =
        [
            reader.AddItf25(), reader.AddItf25(new Itf25Options()), reader.AddItf25(_ => { }),
            reader.AddCode128(), reader.AddCode128(new Code128Options()), reader.AddCode128(_ => { }),
            reader.AddCode39(), reader.AddCode39(new Code39Options()), reader.AddCode39(_ => { }),
            reader.AddEan13(), reader.AddEan13(new Ean13Options()), reader.AddEan13(_ => { }),
            reader.AddPatchCode(), reader.AddPatchCode(new PatchCodeOptions()), reader.AddPatchCode(_ => { })
        ];

        foreach (var add in adds)
            await Assert.That(add).IsSameReferenceAs(reader);
    }

    // ---- BarcodeReaderBuilder ---------------------------------------------------------------------

    [Test]
    public async Task Build_without_profiles_throws()
    {
        await Assert.That(() => new BarcodeReaderBuilder().Build()).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task The_three_Add_forms_are_equivalent()
    {
        const string file = TestPages.ItfMultiple;
        var fromDefault = ScanPng(new BarcodeReaderBuilder().AddItf25().Build(), file);
        var fromOptions = ScanPng(new BarcodeReaderBuilder().AddItf25(new Itf25Options()).Build(), file);
        var fromLambda = ScanPng(new BarcodeReaderBuilder().AddItf25(_ => { }).Build(), file);

        await Assert.That(fromOptions).IsEquivalentTo(fromDefault, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(fromLambda).IsEquivalentTo(fromDefault, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(fromDefault).IsNotEmpty();
    }

    [Test]
    public async Task Configure_runs_once_when_Add_is_called()
    {
        var calls = 0;
        var builder = new BarcodeReaderBuilder().AddPatchCode(_ => calls++);

        await Assert.That(calls).IsEqualTo(1);

        var configuration = builder.Build();
        ScanPng(configuration, TestPages.PatchSheet);
        ScanPng(configuration, TestPages.PatchSheet);

        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async Task Profile_ids_follow_Add_order()
    {
        var results = ScanPng(new BarcodeReaderBuilder().AddItf25().AddPatchCode().Build(), TestPages.PatchSheet);

        await Assert.That(results.Single(r => r.Symbology == BarcodeSymbology.Interleaved2Of5).ProfileId).IsEqualTo(0);
        await Assert.That(results.Single(r => r.Symbology == BarcodeSymbology.PatchCode).ProfileId).IsEqualTo(1);
    }

    [Test]
    public async Task Overlapping_profiles_report_a_barcode_through_the_first_one()
    {
        var page = new SyntheticPage(700, 100).Draw(Code39TestEncoder.Elements("ABC123", 3, 8), 60, 20, 60);
        var configuration = new BarcodeReaderBuilder().AddCode39(o => o.Standard()).AddCode39(o => o.FullAscii()).Build();

        await Assert.That(configuration.Scan(page.ToPng()).Select(r => r.ProfileId)).IsEquivalentTo([0]);
    }

    [Test]
    public async Task Build_takes_a_snapshot()
    {
        var builder = new BarcodeReaderBuilder().AddPatchCode();
        var configuration = builder.Build();
        builder.AddItf25();

        await Assert.That(ScanPng(configuration, TestPages.PatchSheet).Select(r => r.Symbology))
            .IsEquivalentTo([BarcodeSymbology.PatchCode]);
        await Assert.That(ScanPng(builder.Build(), TestPages.PatchSheet)).Count().IsEqualTo(2);
    }

    [Test]
    public async Task A_configuration_is_reusable_and_Enumerate_equals_Scan()
    {
        var configuration = new BarcodeReaderBuilder().AddItf25(o => o.ExactLength(8)).Build();
        var first = ScanPng(configuration, TestPages.ItfMultiple);
        var second = ScanPng(configuration, TestPages.ItfMultiple);

        var enumerated = new List<ManagedBarcodeResult>();
        await using (var stream = TestPages.Open("PNG", TestPages.ItfMultiple))
        {
            foreach (var result in configuration.Enumerate(stream))
            {
                enumerated.Add(result.ToManaged());
            }
        }

        await Assert.That(first).Count().IsEqualTo(5);
        await Assert.That(second).IsEquivalentTo(first, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(enumerated).IsEquivalentTo(first, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    // ---- End to end -------------------------------------------------------------------------------

    [Test]
    public async Task MaxBarcodes_through_the_builder_limits_results()
    {
        var results = ScanPng(new BarcodeReaderBuilder().AddItf25(o => o.ExactLength(8).MaxBarcodes(1)).Build(),
            TestPages.ItfMultiple);

        await Assert.That(results).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AcceptedTypes_through_the_builder_filters_patches()
    {
        var results = ScanPng(new BarcodeReaderBuilder().AddPatchCode(o => o.AcceptedTypes(PatchCodeTypes.Patch3)).Build(),
            TestPages.PatchSheet);

        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task Readme_quick_start_configuration_works()
    {
        // The configuration from the BarcodeScanner.cs usage comment: ITF with 8 digits plus patch codes.
        var reader = new BarcodeReaderBuilder()
            .AddItf25(o => o.ExactLength(8))
            .AddPatchCode()
            .Build();

        var results = ScanPng(reader, TestPages.PatchSheet);

        await Assert.That(results.Values(BarcodeSymbology.Interleaved2Of5)).IsEquivalentTo(["00000042"]);
        await Assert.That(results.Values(BarcodeSymbology.PatchCode)).IsEquivalentTo(["2"]);
    }

    [Test]
    public async Task Seventeen_profiles_build_but_fail_when_scanning()
    {
        var builder = new BarcodeReaderBuilder();
        for (var i = 0; i < 17; i++)
            builder.AddPatchCode();

        var configuration = builder.Build();

        await Assert.That(() => ScanPng(configuration, TestPages.PatchSheet)).Throws<ArgumentException>();
    }

    private static IReadOnlyList<ManagedBarcodeResult> ScanPng(BarcodeReaderConfiguration configuration, string name)
    {
        using var stream = TestPages.Open("PNG", name);
        return configuration.Scan(stream);
    }
}
