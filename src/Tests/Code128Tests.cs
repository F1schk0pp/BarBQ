using System.Buffers.Binary;
using System.Globalization;
using BarBQ;
using BarBQ.Barcodes.Code128;
using static Tests.Code128TestEncoder;

namespace Tests;

[Category("Code128")]
public sealed class Code128Tests
{
    private static List<DecodedSymbol> Decode(int[] runs, Code128Options options)
        => RowDecode.All<Code128Decoder, Code128Options>(runs, options);

    private static List<DecodedSymbol> Decode(params int[][] symbols) => Decode(Row(symbols), new Code128Options());

    // ---- Generated pages --------------------------------------------------------------------------

    [Test]
    [Arguments("code128_full_height")]
    [Arguments("code128")]
    public async Task Scans_a_guid_encoded_as_decimal(string name)
    {
        var results = TestPages.Scan("PNG", name, new Code128Options());

        await Assert.That(results).Count().IsEqualTo(1);

        var barcode = results[0];

        await Assert.That(barcode.Symbology).IsEqualTo(BarcodeSymbology.Code128);
        await Assert.That(barcode.Value).IsEqualTo(TestPages.Code128Value);
        await Assert.That(GuidFromDecimal(barcode.Value)).IsNotEqualTo(Guid.Empty);
        await Assert.That(barcode.Validation.Performed).IsTrue();
        await Assert.That(barcode.Validation.IsValid).IsTrue();
        await Assert.That(barcode.Validation.Algorithm).IsEqualTo(BarcodeChecksumAlgorithm.Modulo103);
        await Assert.That(barcode.Confidence).IsBetween(0, 1);
    }

    private static Guid GuidFromDecimal(string text)
    {
        var value = UInt128.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        Span<byte> bytes = stackalloc byte[16];

        BinaryPrimitives.WriteUInt128BigEndian(bytes, value);

        return new Guid(bytes, bigEndian: true);
    }

    // ---- Code sets --------------------------------------------------------------------------------

    [Test]
    [Arguments("Hello-123")]
    [Arguments("PJJ123C")]
    [Arguments(" ~{}|")]
    public async Task Code_set_B(string text)
    {
        await Assert.That(Decode(B(text)).Select(d => d.Text)).IsEquivalentTo([text]);
    }

    [Test]
    [Arguments("00")]
    [Arguments("123456")]
    [Arguments(TestPages.Code128Value)]
    public async Task Code_set_C(string digits)
    {
        await Assert.That(Decode(C(digits)).Select(d => d.Text)).IsEquivalentTo([digits]);
    }

    [Test]
    public async Task Code_set_A_reaches_control_characters()
    {
        // Set A: values 0-63 are ASCII 32-95, values 64-95 are ASCII 0-31. 65 = SOH, 72 = BS, 33 = 'A'.
        await Assert.That(Decode([StartA, 65, 33, 72]).Single().Text).IsEqualTo("\u0001A\b");
    }

    [Test]
    public async Task Switches_and_shift()
    {
        // C "12" "34", switch to B, "ab", shift to A for one character (value 64 = NUL), back in B "c".
        int[] symbols = [StartC, 12, 34, CodeB, 'a' - 32, 'b' - 32, Shift, 64, 'c' - 32];

        await Assert.That(Decode(symbols).Single().Text).IsEqualTo("1234ab\0c");
    }

    [Test]
    public async Task Leading_FNC1_is_dropped_and_later_FNC1_becomes_group_separator()
    {
        // GS1-128: (01)12345678901231 (10)AB. A leading FNC1 marks GS1, an inner one separates fields.
        int[] symbols = [StartC, Fnc1, 1, 12, 34, 56, 78, 90, 12, 31, Fnc1, 10, CodeB, 'A' - 32, 'B' - 32];

        await Assert.That(Decode(symbols).Single().Text).IsEqualTo("0112345678901231\u001D10AB");
    }

    [Test]
    public async Task FNC4_reaches_latin1_characters()
    {
        // FNC4 adds 128 to the next character: 'u umlaut' is 252 = 124 + 128, and 124 has the value 92 in set B.
        int[] single = [StartB, 'M' - 32, Fnc4B, 124 - 32, 'l' - 32];
        int[] setA = [StartA, Fnc4A, 'D' - 32, 'E' - 32]; // 68 + 128 = 196, 'A umlaut'
        int[] shifted = [StartA, Fnc4A, Shift, 124 - 32, 'A' - 32];

        await Assert.That(Decode(single).Single().Text).IsEqualTo("M\u00FCl");
        await Assert.That(Decode(single).Single().Validation.IsValid).IsTrue();
        await Assert.That(Decode(setA).Single().Text).IsEqualTo("\u00C4E");
        await Assert.That(Decode(shifted).Single().Text).IsEqualTo("\u00FCA");
    }

    [Test]
    public async Task Double_FNC4_switches_until_the_next_pair()
    {
        // Two FNC4 switch on, a single one exempts one character, two switch off again.
        int[] symbols = [StartB, Fnc4B, Fnc4B, 124 - 32, 'd' - 32, Fnc4B, 'x' - 32, 'v' - 32, Fnc4B, Fnc4B, 'y' - 32];

        await Assert.That(Decode(symbols).Single().Text).IsEqualTo("\u00FC\u00E4x\u00F6y");
    }

    // ---- Check character --------------------------------------------------------------------------

    [Test]
    public async Task Modulo103_matches_a_hand_computed_value()
    {
        // Start B (104) + P(48)*1 + J(42)*2 + J(42)*3 + 1(17)*4 + 2(18)*5 + 3(19)*6 + C(35)*7 = 879; 879 % 103 = 55.
        await Assert.That(Modulo103.CalculateCheckCharacter(StartB, "\u0030\u002A\u002A\u0011\u0012\u0013\u0023"))
            .IsEqualTo(55);
        await Assert.That(CheckCharacter(B("PJJ123C"))).IsEqualTo(55);
    }

    [Test]
    public async Task Correct_check_character_is_valid()
    {
        var decoded = Decode(B("PJJ123C")).Single();

        await Assert.That(decoded.Validation.Performed).IsTrue();
        await Assert.That(decoded.Validation.IsValid).IsTrue();
        await Assert.That(decoded.Validation.ExpectedCheckCharacter).IsEqualTo((char)55);
    }

    [Test]
    public async Task Wrong_check_character_still_decodes_but_is_invalid()
    {
        var runs = RunLayout.Row(40, Elements(B("PJJ123C"), check: 54));
        var decoded = Decode(runs, new Code128Options()).Single();

        await Assert.That(decoded.Text).IsEqualTo("PJJ123C");
        await Assert.That(decoded.Validation.IsValid).IsFalse();
        await Assert.That(decoded.Validation.ActualCheckCharacter).IsEqualTo((char)54);
        await Assert.That(decoded.Validation.ExpectedCheckCharacter).IsEqualTo((char)55);
    }

    [Test]
    public async Task Confidence_of_a_perfect_symbol_is_one()
    {
        // Regression: the stop pattern's quality was added without counting it, so confidence exceeded 1.
        var decoded = Decode(B("ABC")).Single();

        await Assert.That(decoded.Candidate.Confidence).IsEqualTo(1f);
    }

    // ---- Length, quiet zone, module width ----------------------------------------------------------

    [Test]
    [Arguments("ABCDE", 5, true)]     // one character per symbol: the last one must still fit
    [Arguments("ABCD", 5, false)]
    [Arguments("123456", 6, true)]    // set C: two characters per symbol
    public async Task ExactLength_filters(string text, int exactLength, bool found)
    {
        var symbols = text.All(char.IsAsciiDigit) ? C(text) : B(text);
        var decoded = Decode(Row(symbols), new Code128Options(exactLength: (byte)exactLength));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    [Test]
    public async Task Length_limits_count_characters_not_symbols()
    {
        // GS1-128 (10)ABCDE: start C, FNC1, 10, Code B, ABCDE. 7 characters, but 10 symbols with start and check.
        int[] gs1 = [StartC, Fnc1, 10, CodeB, .. "ABCDE".Select(c => c - 32)];

        await Assert.That(Decode(Row(gs1), new Code128Options(exactLength: 7)).Select(d => d.Text)).IsEquivalentTo(["10ABCDE"]);
        await Assert.That(Decode(Row(gs1), new Code128Options(maxLength: 7)).Select(d => d.Text)).IsEquivalentTo(["10ABCDE"]);
        await Assert.That(Decode(Row(gs1), new Code128Options(maxLength: 6))).IsEmpty();
    }

    [Test]
    public async Task Reads_the_longest_text_with_a_shift_before_every_character()
    {
        // 256 data symbols for 128 characters. Value 33 is 'A' in both sets.
        int[] symbols = [StartB, .. Enumerable.Range(0, 128).SelectMany(_ => new[] { Shift, 33 })];

        await Assert.That(Decode(Row(symbols), new Code128Options(exactLength: 128)).Select(d => d.Text))
            .IsEquivalentTo([new string('A', 128)]);
    }

    [Test]
    public async Task MaxLength_is_inclusive()
    {
        var options = new Code128Options(minLength: 1, maxLength: 3);

        await Assert.That(Decode(Row(B("ABC")), options)).Count().IsEqualTo(1);
        await Assert.That(Decode(Row(B("ABCD")), options)).IsEmpty();
    }

    [Test]
    public async Task Rejects_a_quiet_zone_below_ten_modules()
    {
        // 2 px modules: 19 px is half a module short.
        await Assert.That(Decode(RunLayout.Row(19, Elements(B("AB"))), new Code128Options())).IsEmpty();
        await Assert.That(Decode(RunLayout.Row(20, Elements(B("AB"))), new Code128Options())).Count().IsEqualTo(1);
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
        // All symbol values from 0 to 99 appear in the two texts.
        string[] texts = [string.Concat(Enumerable.Range(32, 95).Select(c => (char)c)), "9596979899"];

        foreach (var text in texts)
        {
            var symbols = text.All(char.IsAsciiDigit) ? C(text) : B(text);
            var runs = RunLayout.Row(20 * module, RunLayout.Spread(Elements(symbols, module), spread));
            var decoded = Decode(runs, new Code128Options(maxLength: 128));

            await Assert.That(decoded.Select(d => d.Text)).IsEquivalentTo([text]);
            await Assert.That(decoded[0].Validation.IsValid).IsTrue();
        }
    }

    [Test]
    public async Task MinimumModuleWidth_rejects_small_symbols()
    {
        var runs = Row(B("AB")); // 2 px modules

        await Assert.That(Decode(runs, new Code128Options(minimumModuleWidth: 2))).Count().IsEqualTo(1);
        await Assert.That(Decode(runs, new Code128Options(minimumModuleWidth: 3))).IsEmpty();
    }

    [Test]
    public async Task Finds_every_symbol_in_one_row()
    {
        var decoded = Decode(B("first"), C("1234"), B("last"));

        await Assert.That(decoded.Select(d => d.Text))
            .IsEquivalentTo(["first", "1234", "last"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    public static IEnumerable<Func<Code128Options>> InvalidOptions()
    {
        yield return () => new Code128Options(quietZoneModules: 9);
        yield return () => new Code128Options(quietZoneModules: float.NaN);
        yield return () => new Code128Options(minimumModuleWidth: 0);
        yield return () => new Code128Options(exactLength: 0);
        yield return () => new Code128Options(exactLength: 129);
        yield return () => new Code128Options(minLength: 0);
        yield return () => new Code128Options(minLength: 10, maxLength: 9);
        yield return () => new Code128Options(maxLength: 200);
    }

    [Test]
    [MethodDataSource(nameof(InvalidOptions))]
    public async Task ValidateOptions_rejects(Code128Options options)
    {
        await Assert.That(() => Code128Decoder.ValidateOptions(options)).Throws<ArgumentException>();
    }
}
