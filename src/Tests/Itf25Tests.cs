using BarBQ;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

namespace Tests;

[Category("2/5 Interleaved")]
public sealed class Itf25Tests
{
    private static List<DecodedSymbol> Decode(int[] runs, Itf25Options options)
        => RowDecode.All<Itf25Decoder, Itf25Options>(runs, options);

    // ---- Generated pages --------------------------------------------------------------------------

    public static IEnumerable<string> Formats() => TestPages.Formats;

    [Test]
    [MethodDataSource(nameof(Formats))]
    public async Task Multiple_page_decodes_identically_in_every_format(string format)
    {
        // Five labels of different size: 10000002 four times and 10000001 once.
        var results = TestPages.Scan(format, TestPages.ItfMultiple,
            new Itf25Options(exactLength: 8));

        await Assert.That(results.Values(BarcodeSymbology.Interleaved2Of5))
            .IsEquivalentTo(["10000001", "10000002", "10000002", "10000002", "10000002"]);
        await Assert.That(results.All(r => r.Validation.Performed)).IsFalse();
    }

    [Test]
    public async Task MaximumBarcodes_stops_after_the_limit()
    {
        var results = TestPages.Scan("PNG", TestPages.ItfMultiple,
            new Itf25Options(exactLength: 8, maximumBarcodes: 2));

        await Assert.That(results).Count().IsEqualTo(2);
    }

    [Test]
    public async Task Recommended_thick_bar_widths_round_trip()
    {
        // The recommendation on a result is meant to be fed back as ThickBarWidth for the next page.
        var first = TestPages.Scan("PNG", TestPages.ItfMultiple, new Itf25Options(exactLength: 8));
        var min = first.Min(r => r.RecommendedMinThickBarWidth);
        var max = first.Max(r => r.RecommendedMaxThickBarWidth);

        var again = TestPages.Scan("PNG", TestPages.ItfMultiple, new Itf25Options(exactLength: 8, minThickBarWidth: min, maxThickBarWidth: max));

        await Assert.That(first.All(r => r.RecommendedMinThickBarWidth <= r.RecommendedMaxThickBarWidth)).IsTrue();
        await Assert.That(again.Values(BarcodeSymbology.Interleaved2Of5))
            .IsEquivalentTo(first.Values(BarcodeSymbology.Interleaved2Of5));
    }

    // ---- Row decoding -----------------------------------------------------------------------------

    [Test]
    [Arguments("00")]
    [Arguments("1234")]
    [Arguments("00000001")]
    [Arguments("0123456789")]
    [Arguments("10012345678902")] // ITF-14
    public async Task Decodes_even_length_digits(string digits)
    {
        var decoded = Decode(Itf25TestEncoder.Row(digits), new Itf25Options());

        await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo([digits]);
        await Assert.That(decoded[0].Validation.Performed).IsFalse();
    }

    [Test]
    public async Task Finds_every_symbol_in_one_row()
    {
        var decoded = Decode(Itf25TestEncoder.Row("1111", "22222222", "33"), new Itf25Options());

        await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo(["1111", "22222222", "33"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(decoded[0].Candidate.EndXExclusive).IsLessThanOrEqualTo(decoded[1].Candidate.StartX);
    }

    [Test]
    [Arguments(8, "12345678", true)]
    [Arguments(8, "123456", false)]
    [Arguments(8, "1234567890", false)]
    public async Task ExactLength_filters(int exactLength, string digits, bool found)
    {
        var decoded = Decode(Itf25TestEncoder.Row(digits), new Itf25Options(exactLength: exactLength));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    [Arguments("12", false)]
    [Arguments("1234", true)]
    [Arguments("123456", true)]
    [Arguments("12345678", false)]
    public async Task Length_range_filters(string digits, bool found)
    {
        var decoded = Decode(Itf25TestEncoder.Row(digits), new Itf25Options(minLength: 4, maxLength: 6));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    [Arguments("1001234567890")]
    [Arguments("0001234560001")]
    [Arguments("1234567")]
    public async Task Mod10_accepts_a_correct_check_digit(string data)
    {
        var value = Itf25TestEncoder.WithCheckDigit(data);
        var decoded = Decode(Itf25TestEncoder.Row(value), new Itf25Options(validateMod10CheckDigit: true));

        await Assert.That(decoded).Count().IsEqualTo(1);
        await Assert.That(decoded[0].Validation.Performed).IsTrue();
        await Assert.That(decoded[0].Validation.IsValid).IsTrue();
        await Assert.That(decoded[0].Validation.Algorithm).IsEqualTo(BarcodeChecksumAlgorithm.Mod10);
    }

    [Test]
    public async Task Mod10_reports_a_wrong_check_digit_without_dropping_the_barcode()
    {
        // 10012345678902 is valid; the last digit changed to 3.
        var decoded = Decode(Itf25TestEncoder.Row("10012345678903"), new Itf25Options(validateMod10CheckDigit: true));

        await Assert.That(decoded).Count().IsEqualTo(1);
        await Assert.That(decoded[0].Validation.IsValid).IsFalse();
        await Assert.That(decoded[0].Validation.ActualCheckCharacter).IsEqualTo('3');
        await Assert.That(decoded[0].Validation.ExpectedCheckCharacter).IsEqualTo('2');
    }

    [Test]
    public async Task Rejects_a_quiet_zone_below_ten_narrow_elements()
    {
        // Narrow is 3 px, so 29 px is one pixel short of the required 10 modules.
        var runs = RunLayout.Row(29, Itf25TestEncoder.Elements("1234"));

        await Assert.That(Decode(runs, new Itf25Options())).IsEmpty();
        await Assert.That(Decode(RunLayout.Row(30, Itf25TestEncoder.Elements("1234")), new Itf25Options())).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(null, null, true)]
    [Arguments(8, 8, true)]
    [Arguments(9, null, false)]   // wide bars are 8 px
    [Arguments(null, 7, false)]
    public async Task ThickBarWidth_limits_wide_bars(int? min, int? max, bool found)
    {
        var decoded = Decode(Itf25TestEncoder.Row("1234"), new Itf25Options(minThickBarWidth: min, maxThickBarWidth: max));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    public async Task Rejects_a_wide_to_narrow_ratio_below_one_and_a_half()
    {
        var runs = RunLayout.Row(60, Itf25TestEncoder.Elements("1234", narrow: 4, wide: 5));

        await Assert.That(Decode(runs, new Itf25Options())).IsEmpty();
    }

    // ---- Options and checksum ---------------------------------------------------------------------

    public static IEnumerable<Func<Itf25Options>> InvalidOptions()
    {
        yield return () => new Itf25Options(exactLength: 7);                       // odd
        yield return () => new Itf25Options(exactLength: 0);
        yield return () => new Itf25Options(exactLength: 130);                     // above BarcodeLimits.MaxTextLength
        yield return () => new Itf25Options(minLength: 3, maxLength: 3);           // no even length in range
        yield return () => new Itf25Options(quietZoneModules: 9);
        yield return () => new Itf25Options(minThickBarWidth: 0);
        yield return () => new Itf25Options(minThickBarWidth: 9, maxThickBarWidth: 8);
    }

    [Test]
    [MethodDataSource(nameof(InvalidOptions))]
    public async Task ValidateOptions_rejects(Itf25Options options)
    {
        await Assert.That(() => Itf25Decoder.ValidateOptions(options)).Throws<ArgumentException>();
    }

    [Test]
    [Arguments("1001234567890", 2)]
    [Arguments("0001234560001", 2)]
    [Arguments("1234567", 0)]
    public async Task Mod10_check_digit(string data, int expected)
    {
        await Assert.That(Mod10.CalculateCheckDigit(data)).IsEqualTo(expected);
    }

    [Test]
    public async Task Mod10_rejects_input_without_a_check_digit()
    {
        await Assert.That(() => Mod10.Evaluate("7")).Throws<ArgumentException>();
        await Assert.That(() => Mod10.CalculateCheckDigit("12A")).Throws<ArgumentException>();
    }
}
