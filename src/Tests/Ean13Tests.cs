using BarBQ;
using BarBQ.Barcodes.Ean13;

namespace Tests;

[Category("Ean13")]
public sealed class Ean13Tests
{
    private static List<DecodedSymbol> Decode(int[] runs, Ean13Options options)
        => RowDecode.All<Ean13Decoder, Ean13Options>(runs, options);

    private static List<DecodedSymbol> Decode(params string[] values) => Decode(Ean13TestEncoder.Row(values), new Ean13Options());

    // ---- Generated page ---------------------------------------------------------------------------

    [Test]
    public async Task Scans_an_isbn()
    {
        var results = TestPages.Scan("PNG", "ean13", new Ean13Options());

        await Assert.That(results).Count().IsEqualTo(1);
        await Assert.That(results[0].Symbology).IsEqualTo(BarcodeSymbology.Ean13);
        await Assert.That(results[0].Value).IsEqualTo("9780201379624");
        await Assert.That(results[0].Validation.Performed).IsTrue();
        await Assert.That(results[0].Validation.IsValid).IsTrue();
    }

    // ---- Row decoding -----------------------------------------------------------------------------

    [Test]
    public async Task Decodes_an_independent_reference_symbol()
    {
        // 4006381333931 as rendered by python-barcode: a module string not produced by any code in this repo.
        const string modules = "10100011010100111010111101111010001001011001101010100001010000101000010111010010000101100110101";

        var decoded = Decode(RunLayout.Row(45, RunLayout.FromModules(modules, 3)), new Ean13Options());

        await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo(["4006381333931"]);
        await Assert.That(Ean13TestEncoder.Modules("4006381333931")).IsEqualTo(modules);
    }

    public static IEnumerable<string> EveryFirstDigit()
        => Enumerable.Range(0, 10).Select(d => Ean13TestEncoder.WithCheckDigit($"{d}12345678901"));

    [Test]
    [MethodDataSource(nameof(EveryFirstDigit))]
    public async Task Every_parity_pattern_yields_its_first_digit(string value)
    {
        // The first digit is not drawn; it is implied by the L/G parity of the left half.
        var decoded = Decode(value);

        await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo([value]);
        await Assert.That(decoded[0].Validation.IsValid).IsTrue();
    }

    [Test]
    public async Task Wrong_check_digit_still_decodes_but_is_invalid()
    {
        // 4006381333931 is valid; the last digit changed to 2.
        var decoded = Decode("4006381333932").Single();

        await Assert.That(decoded.Text).IsEqualTo("4006381333932");
        await Assert.That(decoded.Validation.Performed).IsTrue();
        await Assert.That(decoded.Validation.IsValid).IsFalse();
        await Assert.That(decoded.Validation.ExpectedCheckCharacter).IsEqualTo('1');
    }

    [Test]
    public async Task Confidence_falls_with_the_distance_from_the_ideal_widths()
    {
        var clean = Ean13TestEncoder.Row("4006381333931");
        var clear = Decode(clean, new Ean13Options()).Single();

        // One edge of the first digit moved by 1 px of a 3 px module: two elements are a third of a module off.
        var moved = clean.ToArray();
        moved[5]--;
        moved[6]++;
        var damaged = Decode(moved, new Ean13Options()).Single();

        await Assert.That(clear.Candidate.Confidence).IsBetween(0.9999f, 1f);
        await Assert.That(damaged.Text).IsEqualTo(clear.Text);
        await Assert.That(damaged.Candidate.Confidence).IsBetween(0.97f, 0.975f); // 1 - 2/3 / 24
    }

    [Test]
    public async Task Finds_every_symbol_in_one_row()
    {
        var decoded = Decode("4006381333931", "9780201379624");

        await Assert.That(decoded.Select(d => d.Text))
            .IsEquivalentTo(["4006381333931", "9780201379624"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task QuietZone_option_sets_the_required_margin()
    {
        // 3 px modules; 24 px = 8 modules of quiet zone on each side.
        var runs = RunLayout.Row(24, Ean13TestEncoder.Elements("4006381333931"));

        await Assert.That(Decode(runs, new Ean13Options())).IsEmpty();                       // needs 11
        await Assert.That(Decode(runs, new Ean13Options(quietZoneModules: 8))).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(7, 1)]
    [Arguments(6, 0)]
    public async Task Right_quiet_zone_needs_seven_modules(int rightModules, int expectedCount)
    {
        // 3 px modules with the 11 modules the specification requires on the left.
        int[] runs = [0, 33, .. Ean13TestEncoder.Elements("4006381333931"), rightModules * 3];

        await Assert.That(Decode(runs, new Ean13Options())).Count().IsEqualTo(expectedCount);
    }

    [Test]
    [Arguments(2, 1)]
    [Arguments(2, -1)]
    [Arguments(3, 2)]
    [Arguments(3, -2)]
    [Arguments(4, 2)]
    [Arguments(4, -2)]
    public async Task Reads_bars_printed_too_thick_or_too_thin(int module, int spread)
    {
        // 1/7 and 2/8 differ only in their bar widths, so a wrong spread would swap them.
        string[] twelves = ["017281727128", "412345678901", "978020137962", "727182817271"];

        foreach (var twelve in twelves)
        {
            var value = Ean13TestEncoder.WithCheckDigit(twelve);
            var runs = RunLayout.Row(15 * module, RunLayout.Spread(Ean13TestEncoder.Elements(value, module), spread));

            await Assert.That(Decode(runs, new Ean13Options()).Select(d => d.Text)).IsEquivalentTo([value]);
        }
    }

    [Test]
    public async Task MinimumModuleWidth_rejects_small_symbols()
    {
        var runs = Ean13TestEncoder.Row("4006381333931"); // 3 px modules

        await Assert.That(Decode(runs, new Ean13Options(minimumModuleWidth: 3))).Count().IsEqualTo(1);
        await Assert.That(Decode(runs, new Ean13Options(minimumModuleWidth: 4))).IsEmpty();
    }

    [Test]
    public async Task Search_length_is_fixed_at_thirteen()
    {
        await Assert.That(new Ean13Options().BarcodeSearchOptions.ExactLength).IsEqualTo(13);
    }

    public static IEnumerable<Func<Ean13Options>> InvalidOptions()
    {
        yield return () => new Ean13Options(quietZoneModules: 6);
        yield return () => new Ean13Options(quietZoneModules: float.PositiveInfinity);
        yield return () => new Ean13Options(minimumModuleWidth: 0);
    }

    [Test]
    [MethodDataSource(nameof(InvalidOptions))]
    public async Task ValidateOptions_rejects(Ean13Options options)
    {
        await Assert.That(() => Ean13Decoder.ValidateOptions(options)).Throws<ArgumentException>();
    }

    // ---- Checksum ---------------------------------------------------------------------------------

    [Test]
    [Arguments("400638133393", 1)]
    [Arguments("978020137962", 4)]
    [Arguments("000000000000", 0)]
    public async Task Check_digit(string twelve, int expected)
    {
        await Assert.That(Ean13Checksum.CalculateCheckDigit(twelve)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("40063813339")]     // 11 digits
    [Arguments("40063813339A")]    // not a digit
    public async Task Check_digit_rejects_malformed_data(string data)
    {
        await Assert.That(() => Ean13Checksum.CalculateCheckDigit(data)).Throws<ArgumentException>();
    }
}
