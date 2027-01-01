using System.Buffers.Binary;
using BarBQ;
using BarBQ.BarcodeDecoder;
using BarBQ.ImageDecoder.TiffImageDecoder;
using BitMiracle.LibTiff.Classic;

namespace Tests;

// LibTiff reports the cause of a failure to a process-wide handler, by default on the console.
public sealed class TiffMessageTests
{
    private static byte[] Page()
        => PageEncoder.TiffBilevel(new SyntheticPage(600, 100).Draw(Itf25TestEncoder.Elements("123456"), 60, 5, 90).Render(),
            Compression.CCITTFAX4);

    // 400,000,000 pixels wide: LibTiff refuses to open the file.
    private static byte[] TooWide()
    {
        var file = Page();
        BarcodeScannerTests.SetTiffWidth(file, 400_000_000);
        return file;
    }

    private static byte[] Corrupt()
    {
        var file = Page();
        var directory = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        for (var i = 8; i < directory; i++)
            file[i] = (byte)(i * 37);
        return file;
    }

    [Test]
    public async Task The_cause_is_part_of_the_exception()
    {
        await Assert.That(() => new BarcodeScanner().Scan(new MemoryStream(TooWide())))
            .Throws<InvalidDataException>().WithMessageContaining("Integer overflow in VStripSize");
    }

    [Test]
    public async Task A_corrupt_row_reports_what_LibTiff_found()
    {
        await Assert.That(() => new BarcodeScanner().Scan(new MemoryStream(Corrupt())))
            .Throws<InvalidDataException>().WithMessageContaining("Fax4Decode");
    }

    [Test]
    public async Task Diagnostics_receives_the_messages_of_its_own_scan_only()
    {
        var messages = new List<string>[8];

        Parallel.For(0, messages.Length, i =>
        {
            var own = messages[i] = [];
            var options = new LibTiffDecoderOptions(stopOnError: false, diagnostics: own.Add);

            for (var round = 0; round < 20; round++)
            {
                // Even scans read a good file and must not see the messages of the odd ones.
                var reader = LibTiffRowReader.Open(new MemoryStream(i % 2 == 0 ? Page() : Corrupt()), options);
                var row = new byte[reader.RowByteLength];
                for (var y = 0; y < reader.Height; y++)
                    reader.TryReadRow(y, row);
                reader.Dispose();
            }
        });

        for (var i = 0; i < messages.Length; i++)
            await Assert.That(messages[i].Any(m => m.Contains("Fax4Decode"))).IsEqualTo(i % 2 != 0);

        await Assert.That(messages.Where((_, i) => i % 2 == 0).SelectMany(m => m)).IsEmpty();
    }
}
