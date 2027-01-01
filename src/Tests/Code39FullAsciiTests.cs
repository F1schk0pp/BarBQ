using BarBQ;
using BarBQ.Barcodes.Code39;

namespace Tests;

[Category("Code39 Full-Ascii")]
public sealed class Code39FullAsciiTests
{
    private static Code39Options Options(Code39Mode mode, bool check = false, byte maxLength = 64)
        => new(code39Mode: mode, validateCheckDigit: check, maxLength: maxLength);

    [Test]
    [Arguments(3, true)]   // 1X
    [Arguments(6, true)]   // 2X
    [Arguments(9, true)]   // 3X
    [Arguments(15, true)]  // 5X
    [Arguments(16, false)] // 5.33X: beyond the 5.3X of ISO/IEC 16388
    public async Task Character_gaps_up_to_5_3_narrow_elements_are_read(int gap, bool read)
    {
        var runs = RunLayout.Row(40, Code39TestEncoder.Elements("ABC123", gap: gap));
        var texts = RowDecode.All<Code39Decoder, Code39Options>(runs, Options(Code39Mode.Standard)).Select(r => r.Text);

        await Assert.That(texts).IsEquivalentTo(read ? ["ABC123"] : Array.Empty<string>());
    }

    [Test]
    [Arguments("code39", "ABC-1234")]
    public async Task ScanCode39(string name, string result)
    {
        var scanner = new BarcodeScanner();

        await using var fs = TestPages.Open("PNG", name);

        var results = scanner.Scan(fs, Options(Code39Mode.Standard));
        await Assert.That(results).Count().IsEqualTo(1);

        var barcode = results[0];

        await Assert.That(barcode.Symbology).IsStrictlyEqualTo(BarcodeSymbology.Code39);
        await Assert.That(barcode.Value).IsStrictlyEqualTo(result);
    }

    [Test]
    [Arguments("code39_full_ascii", "Aa-1234")]
    public async Task ScanCode39FullAscii(string name, string result)
    {
        var scanner = new BarcodeScanner();

        await using var fs = TestPages.Open("PNG", name);

        var results = scanner.Scan(fs, Options(Code39Mode.FullAscii, true));
        await Assert.That(results).Count().IsEqualTo(1);

        var barcode = results[0];

        await Assert.That(barcode.Symbology).IsStrictlyEqualTo(BarcodeSymbology.Code39);
        await Assert.That(barcode.Value).IsStrictlyEqualTo(result);

        await Assert.That(barcode.Validation.Performed).IsTrue();
        await Assert.That(barcode.Validation.IsValid).IsFalse();
    }

    [Test]
    [Arguments("code39", "ABC-1234")]
    [Arguments("code39_full_ascii", "Aa-1234")]
    public async Task ScanCode39_Auto_Detect(string name, string result)
    {
        var scanner = new BarcodeScanner();

        await using var fs = TestPages.Open("PNG", name);

        var results = scanner.Scan(fs, Options(Code39Mode.Auto, true));
        await Assert.That(results).Count().IsEqualTo(1);

        var barcode = results[0];

        await Assert.That(barcode.Symbology).IsStrictlyEqualTo(BarcodeSymbology.Code39);
        await Assert.That(barcode.Value).IsStrictlyEqualTo(result);

        await Assert.That(barcode.Validation.Performed).IsTrue();
        await Assert.That(barcode.Validation.IsValid).IsFalse();
    }

    // ---- Mode behaviour -------------------------------------------------------------------------------

    [Test]
    [Arguments(Code39Mode.Standard, "H+E+L+L+O", "H+E+L+L+O")]
    [Arguments(Code39Mode.FullAscii, "H+E+L+L+O", "Hello")]
    [Arguments(Code39Mode.Auto, "H+E+L+L+O", "Hello")]
    [Arguments(Code39Mode.Auto, "+A123", "+A123")]       // HIBC-style leading '+', stays literal
    [Arguments(Code39Mode.Auto, "A$5", "A$5")]           // "$5" is not a legal pair
    [Arguments(Code39Mode.Auto, "AB+", "AB+")]           // dangling prefix
    [Arguments(Code39Mode.Auto, "ABC123", "ABC123")]     // no prefix at all
    [Arguments(Code39Mode.FullAscii, "ABC123", "ABC123")]
    [Arguments(Code39Mode.FullAscii, "%U", "\0")]
    [Arguments(Code39Mode.FullAscii, "$A$Z", "\u0001\u001a")]
    public async Task Decodes_as_expected(Code39Mode mode, string raw, string expected)
    {
        var ok = TryDecodeFirst(Code39TestEncoder.Build(raw), Options(mode), out var text);

        await Assert.That(ok).IsTrue();
        await Assert.That(text).IsEqualTo(expected);
    }

    [Test]
    [Arguments(Code39Mode.FullAscii, "A$5")]   // illegal partner
    [Arguments(Code39Mode.FullAscii, "/P")]    // '/' only pairs with A-O and Z
    [Arguments(Code39Mode.FullAscii, "AB+")]   // dangling prefix
    [Arguments(Code39Mode.FullAscii, "$")]     // lone prefix
    public async Task Rejects_invalid_full_ascii(Code39Mode mode, string raw)
    {
        var ok = TryDecodeFirst(Code39TestEncoder.Build(raw), Options(mode), out _);

        await Assert.That(ok).IsFalse();
    }

    // ---- All 128 ASCII codes --------------------------------------------------------------------------

    public static IEnumerable<int> AsciiCodes() => Enumerable.Range(0, 128);

    [Test]
    [MethodDataSource(nameof(AsciiCodes))]
    public async Task Every_ascii_code_round_trips(int code)
    {
        var raw = Code39TestEncoder.EncodeFullAscii(code);

        var ok = TryDecodeFirst(Code39TestEncoder.Build(raw), Options(Code39Mode.FullAscii), out var text);

        await Assert.That(ok).IsTrue();
        await Assert.That(text).IsEqualTo(((char)code).ToString());
    }

    // ---- Check digit ----------------------------------------------------------------------------------

    [Test]
    public async Task Valid_check_digit_over_raw_symbols()
    {
        // MOD 43 of "H+E+L+L+O" is '3'. It is computed over the raw symbols, not over "Hello".
        var options = Options(Code39Mode.FullAscii, check: true);

        var ok = TryDecodeFirst(Code39TestEncoder.Build("H+E+L+L+O3"), options, out var text, out var validation);

        await Assert.That(ok).IsTrue();
        await Assert.That(text).IsEqualTo("Hello3");
        await Assert.That(validation.IsValid).IsTrue();
    }

    [Test]
    public async Task Wrong_check_digit_still_decodes_but_is_invalid()
    {
        var options = Options(Code39Mode.FullAscii, check: true);

        var ok = TryDecodeFirst(Code39TestEncoder.Build("H+E+L+L+O4"), options, out var text, out var validation);

        await Assert.That(ok).IsTrue();
        await Assert.That(text).IsEqualTo("Hello4");
        await Assert.That(validation.IsValid).IsFalse();
    }

    [Test]
    public async Task Check_character_may_be_a_shift_prefix()
    {
        // "Z6": 35 + 6 = 41, which is '+'. As the last character it is the check, not a prefix.
        var raw = "Z6+";

        var withCheck = TryDecodeFirst(Code39TestEncoder.Build(raw), Options(Code39Mode.FullAscii, check: true),
            out var text, out var validation);
        var withoutCheck = TryDecodeFirst(Code39TestEncoder.Build(raw), Options(Code39Mode.FullAscii, check: false),
            out _);

        await Assert.That(withCheck).IsTrue();
        await Assert.That(text).IsEqualTo("Z6+");
        await Assert.That(validation.IsValid).IsTrue();
        await Assert.That(withoutCheck).IsFalse();           // trailing '+' is a dangling prefix
    }

    [Test]
    public async Task Standard_mode_validates_decoded_text()
    {
        var options = Options(Code39Mode.Standard, check: true);

        var ok = TryDecodeFirst(Code39TestEncoder.Build("Z6+"), options, out _, out var validation);

        await Assert.That(ok).IsTrue();
        await Assert.That(validation.IsValid).IsTrue();
    }

    // ---- Limits and scanning --------------------------------------------------------------------------

    [Test]
    public async Task Raw_length_may_exceed_max_length_when_decoded_fits()
    {
        // 8 raw characters decode to 4. maxLength = 4 must accept it.
        var ok = TryDecodeFirst(Code39TestEncoder.Build("+A+B+C+D"), Options(Code39Mode.FullAscii, maxLength: 4),
            out var text);

        await Assert.That(ok).IsTrue();
        await Assert.That(text).IsEqualTo("abcd");
    }

    [Test]
    public async Task Rejects_when_decoded_length_exceeds_max_length()
    {
        var ok = TryDecodeFirst(Code39TestEncoder.Build("+A+B+C+D+E"), Options(Code39Mode.FullAscii, maxLength: 4),
            out _);

        await Assert.That(ok).IsFalse();
    }

    [Test]
    public async Task Finds_two_barcodes_in_one_row()
    {
        var decoded = RowDecode.All<Code39Decoder, Code39Options>(Code39TestEncoder.Build("H+E+L+L+O", "AB"),
            Options(Code39Mode.FullAscii));

        await Assert.That(decoded.Select(d => d.Text))
            .IsEquivalentTo(["Hello", "AB"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    // ---- Standard mode ----------------------------------------------------------------------------------

    [Test]
    public async Task Standard_mode_rejects_a_quiet_zone_below_the_option()
    {
        // Narrow elements are 3 px: 29 px is just under 10 narrow elements, 30 px meets it.
        var tooSmall = RowDecode.All<Code39Decoder, Code39Options>(RunLayout.Row(29, Code39TestEncoder.Elements("AB")),
            Options(Code39Mode.Standard));
        var enough = RowDecode.All<Code39Decoder, Code39Options>(RunLayout.Row(30, Code39TestEncoder.Elements("AB")),
            Options(Code39Mode.Standard));

        await Assert.That(tooSmall).IsEmpty();
        await Assert.That(enough.Select(d => d.Text)).IsEquivalentTo(["AB"]);
    }

    [Test]
    public async Task Standard_mode_MinimumNarrowWidth_rejects_small_symbols()
    {
        var runs = Code39TestEncoder.Build("AB"); // 3 px narrow elements

        await Assert.That(RowDecode.All<Code39Decoder, Code39Options>(runs, new Code39Options(minimumNarrowWidth: 3)))
            .Count().IsEqualTo(1);
        await Assert.That(RowDecode.All<Code39Decoder, Code39Options>(runs, new Code39Options(minimumNarrowWidth: 4)))
            .IsEmpty();
    }

    [Test]
    [Arguments("ABCD", 4, true)]
    [Arguments("ABC", 4, false)]
    [Arguments("ABCDE", 4, false)]
    public async Task Standard_mode_ExactLength_filters(string raw, int exactLength, bool found)
    {
        var decoded = RowDecode.All<Code39Decoder, Code39Options>(Code39TestEncoder.Build(raw),
            new Code39Options(exactLength: (byte)exactLength));

        await Assert.That(decoded.Count == 1).IsEqualTo(found);
    }

    public static IEnumerable<Func<Code39Options>> InvalidOptions()
    {
        yield return () => new Code39Options(quietZoneModules: 9);
        yield return () => new Code39Options(minimumNarrowWidth: 0);
        yield return () => new Code39Options(code39Mode: (Code39Mode)42);
        yield return () => new Code39Options(minLength: 5, maxLength: 4);
    }

    [Test]
    [MethodDataSource(nameof(InvalidOptions))]
    public async Task ValidateOptions_rejects(Code39Options options)
    {
        await Assert.That(() => Code39Decoder.ValidateOptions(options)).Throws<ArgumentException>();
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    // RowDecode prefers candidate.Validation: the MOD 43 result over the raw symbols, which
    // Code39Decoder.Validate can only recompute from text in Standard mode.
    private static bool TryDecodeFirst(int[] runs, Code39Options options, out string text)
        => TryDecodeFirst(runs, options, out text, out _);

    private static bool TryDecodeFirst(int[] runs, Code39Options options, out string text,
        out BarcodeValidationResult validation)
    {
        var first = RowDecode.First<Code39Decoder, Code39Options>(runs, options);
        text = first?.Text ?? string.Empty;
        validation = first?.Validation ?? default;
        return first is not null;
    }
}
