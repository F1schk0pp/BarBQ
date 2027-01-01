using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes;
using BarBQ.Barcodes.Code128;
using BarBQ.Barcodes.Code39;
using BarBQ.Barcodes.Ean13;
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

namespace Tests;

// A label of one symbology must never be read by the decoder of another one.
public sealed class SymbologyCrossTests
{
    private const int Labels = 2_000;

    [Test]
    [Arguments("ITF")]
    [Arguments("Code128")]
    [Arguments("Code39")]
    [Arguments("EAN13")]
    public async Task Random_labels_are_not_read_by_foreign_decoders(string symbology)
    {
        var random = new Random(16388);
        var hits = new List<string>();
        var own = 0;

        for (var i = 0; i < Labels; i++)
        {
            var (text, elements) = Label(symbology, random);
            var runs = RunLayout.Row(100, elements);

            own += Read<Itf25Decoder, Itf25Options>("ITF", new Itf25Options());
            own += Read<Code128Decoder, Code128Options>("Code128", new Code128Options());
            own += Read<Code39Decoder, Code39Options>("Code39", new Code39Options());
            own += Read<Ean13Decoder, Ean13Options>("EAN13", new Ean13Options());
            own += Read<PatchCodeDecoder, PatchCodeOptions>("Patch", new PatchCodeOptions());

            int Read<TDecoder, TOptions>(string decoder, TOptions options)
                where TDecoder : struct, IBarcode1DDecoder<TDecoder, TOptions>
                where TOptions : struct, IBarcodeOption<TOptions>
            {
                var found = RowDecode.All<TDecoder, TOptions>(runs, options);

                if (decoder == symbology)
                    return found.Count(f => f.Text == text);

                hits.AddRange(found.Select(f => $"{symbology} {text} read as {decoder} {f.Text}"));
                return 0;
            }
        }

        await Assert.That(hits).IsEmpty();
        await Assert.That(own).IsEqualTo(Labels);
    }

    private static (string Text, int[] Elements) Label(string symbology, Random random)
    {
        const string code39 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

        switch (symbology)
        {
            case "ITF":
                var digits = Text("0123456789", random.Next(2, 9) * 2);
                return (digits, Itf25TestEncoder.Elements(digits));
            case "Code39":
                var raw = Text(code39, random.Next(3, 15));
                return (raw, Code39TestEncoder.Elements(raw, gap: random.Next(3, 16)));
            case "EAN13":
                var ean = Ean13TestEncoder.WithCheckDigit(Text("0123456789", 12));
                return (ean, Ean13TestEncoder.Elements(ean, 3));
            default:
                var printable = Text(code39 + "abcdefghijklmnopqrstuvwxyz", random.Next(3, 20));
                return (printable, Code128TestEncoder.Elements(Code128TestEncoder.B(printable), 3));
        }

        string Text(string alphabet, int length)
            => string.Create(length, (alphabet, random), static (span, state) =>
            {
                foreach (ref var c in span)
                    c = state.alphabet[state.random.Next(state.alphabet.Length)];
            });
    }
}
