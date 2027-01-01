using BarBQ;
using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes.Patchcode;
using BarBQ.ImageDecoder.TiffImageDecoder;
using BarBQ.Barcodes.TwoOfFiveInterleaved;
using BenchmarkDotNet.Attributes;
using BitMiracle.LibTiff.Classic;
using Microsoft.VSDiagnostics;
using Tests;

namespace Benchmarks;

[CPUUsageDiagnoser]
[MemoryDiagnoser]
public class Benchmarks
{
    private BarcodeScanner _scanner = null!;
    private MemoryStream _stream = null!;
    
    [GlobalSetup]
    public void Setup()
    {
        _scanner = new BarcodeScanner();
        _stream = new MemoryStream(PageEncoder.TiffBilevel(SamplePages.ItfMultiple().Render(), Compression.CCITTFAX4));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _stream.Dispose();
    }

    [Benchmark]
    public void ReadPatchcodeWithBarcode()
    {
        _stream.Position = 0;

        foreach (var _ in _scanner.Enumerate(_stream,
                     new Itf25Options(exactLength: 8, maximumBarcodes: 1),
                     new PatchCodeOptions(PatchCodeTypes.Patch2))) // patch codes, same pass
        {
        }
    }

    [Benchmark]
    public void ReadPatchcode()
    {
        _stream.Position = 0;

        foreach (var _ in _scanner.Enumerate(_stream, new PatchCodeOptions(PatchCodeTypes.Patch2)))
        {
        }
    }

    [Benchmark]
    public void ReadBarcode()
    {
        _stream.Position = 0;

        foreach (var _ in _scanner.Enumerate(_stream, new Itf25Options(exactLength: 8, maximumBarcodes: 1)))
        {
        }
    }

    [Benchmark]
    public int DecodeOnly()
    {
        _stream.Position = 0;

        var reader = LibTiffRowReader.Open(_stream);

        var row = new byte[reader.RowByteLength];
        var rows = 0;
        try
        {
            for (var y = 0; y < reader.Height; y++)
            {
                reader.TryReadRow(y, row);
                rows++;
            }
        }
        finally
        {
            reader.Dispose();
        }

        return rows;
    }

    [Benchmark(Baseline = true)]
    public void LoadOnly()
    {
        _stream.Position = 0;

        using var tiff = Tiff.ClientOpen("borrowed-stream", "rB", _stream, TiffSupport.Adapter)
            ?? throw new InvalidDataException("Cannot open TIFF stream.");
    }
}
