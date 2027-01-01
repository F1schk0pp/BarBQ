using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;
using BarBQ.BarcodeDecoder;

namespace BarBQ;

// Struct row reader. Rows are requested in strictly increasing order and are never retained.
// TSelf is the reader itself, so the facade needs a single type argument.
public interface IRasterRowReader<out TSelf> : IDisposable
    where TSelf : struct, IRasterRowReader<TSelf>
{
    static abstract TSelf Open(Stream stream);

    // Used by the scanner. Override it to support decoder options, or cancellation while the whole image is decoded.
    static virtual TSelf Open(Stream stream, in RowReaderOptions options, CancellationToken cancellationToken)
        => TSelf.Open(stream);

    int Width { get; }
    int Height { get; }

    // BilevelPacked (MSB-first) or Grayscale8 only.
    SourcePixelFormat Format { get; }
    bool BlackIsZero { get; }

    // Minimum destination length: (Width + 7) / 8 for BilevelPacked, Width for Grayscale8.
    int RowByteLength { get; }

    // false = the row is unreadable (lenient mode only); it is then treated as blank.
    bool TryReadRow(int row, byte[] destination);
}

// Supplies the alternating run lengths of one scanline. Run zero is black (possibly empty).
public interface IRunSource : IDisposable
{
    int Width { get; }
    int Height { get; }
    int ExtractRuns(int row, Span<int> runs); // runs.Length >= Width + 2
}

// In-memory image (caller owns the pixels). Rows are handed to the run extractors as spans.
public readonly ref struct ImageBufferRuns(
    ImageBuffer image,
    int minimumContrast = GrayRunExtractor.DefaultMinimumContrast) : IRunSource
{
    private readonly ImageBuffer _image = image;
    private readonly int _minimumContrast = minimumContrast;

    public int Width => _image.Width;
    public int Height => _image.Height;

    public int ExtractRuns(int row, Span<int> runs)
    {
        var pixels = _image.GetRow(row);
        return _image.Format switch
        {
            SourcePixelFormat.BilevelPacked =>
                PackedRunExtractor.Extract(pixels, _image.Width, _image.BlackIsZero, runs),
            SourcePixelFormat.Grayscale8 => GrayRunExtractor.Extract(pixels, runs, _minimumContrast),
            SourcePixelFormat.Rgb24 => Rgb24RunExtractor.Extract(pixels, runs, _minimumContrast),
            _ => throw new NotSupportedException("Unsupported pixel format.")
        };
    }

    public void Dispose()
    {
    }
}

// Pulls one row at a time from a reader and converts it to runs. Owns the reader and the row buffer.
// Keep exactly one live copy: the enumerator that receives it.
public struct StreamingRuns<TReader> : IRunSource
    where TReader : struct, IRasterRowReader<TReader>
{
    private TReader _reader;
    private byte[]? _rowBuffer;
    private readonly int _rowByteLength;
    private readonly bool _packed;
    private readonly bool _blackIsZero;
    private readonly int _minimumContrast;

    public int Width { get; }
    public int Height { get; }

    public StreamingRuns(TReader reader, int minimumContrast = GrayRunExtractor.DefaultMinimumContrast)
    {
        var format = reader.Format;
        int width = reader.Width, height = reader.Height, rowBytes = reader.RowByteLength;
        if (width <= 0 || width > int.MaxValue - 2 || height <= 0)
            throw new InvalidDataException("The reader reported invalid image dimensions.");
        var required = format switch
        {
            SourcePixelFormat.BilevelPacked => (int)(((long)width + 7) / 8),
            SourcePixelFormat.Grayscale8 => width,
            _ => throw new NotSupportedException("Row readers must produce bilevel-packed or 8-bit grayscale rows.")
        };
        if (rowBytes < required)
            throw new InvalidDataException("The reader reported an insufficient row length.");
        _reader = reader;
        Width = width;
        Height = height;
        _rowByteLength = rowBytes;
        _packed = format == SourcePixelFormat.BilevelPacked;
        _blackIsZero = reader.BlackIsZero;
        _minimumContrast = minimumContrast;
        _rowBuffer = ArrayPool<byte>.Shared.Rent(rowBytes);
    }

    public int ExtractRuns(int row, Span<int> runs)
    {
        var buffer = _rowBuffer ?? throw new ObjectDisposedException(nameof(StreamingRuns<>));
        if (!_reader.TryReadRow(row, buffer))
            return 0;
        return _packed
            ? PackedRunExtractor.Extract(buffer.AsSpan(0, _rowByteLength), Width, _blackIsZero, runs)
            : GrayRunExtractor.Extract(buffer.AsSpan(0, Width), runs, _minimumContrast);
    }

    public void Dispose()
    {
        var buffer = _rowBuffer;
        _rowBuffer = null;
        try
        {
            _reader.Dispose();
        }
        finally
        {
            if (buffer is not null)
                ArrayPool<byte>.Shared.Return(buffer, true);
        }
    }
}

// Word-at-a-time run extraction for MSB-first packed pixels: all colour changes of a 64-pixel word are
// found with one XOR, then only the set bits are visited. Replaces a per-pixel loop.
public static class PackedRunExtractor
{
    public static int Extract(ReadOnlySpan<byte> row, int width, bool blackIsZero, Span<int> runs)
    {
        if (width <= 0 || row.Length < (width + 7) / 8 || runs.Length < width + 1)
            throw new ArgumentException("Row or run buffer is too small.");
        int count = 1, runStart = 0;
        runs[0] = 0;
        ulong previous = 1; // A virtual black pixel left of x = 0, so run zero is black (maybe empty).
        var invert = blackIsZero ? ulong.MaxValue : 0; // After the XOR, bit 1 always means black.
        for (var offset = 0; offset < row.Length; offset += 8)
        {
            var bitBase = offset << 3;
            var valid = Math.Min(64, width - bitBase);
            if (valid <= 0)
                break;
            var word = LoadBigEndian(row, offset) ^ invert;
            var left = (word >> 1) | (previous << 63); // Every pixel's left neighbour.
            var changes = word ^ left;
            if (valid < 64)
                changes &= ulong.MaxValue << (64 - valid);
            while (changes != 0)
            {
                var lead = BitOperations.LeadingZeroCount(changes);
                var position = bitBase + lead;
                runs[count - 1] = position - runStart;
                runStart = position;
                count++;
                changes &= ~(0x8000_0000_0000_0000UL >> lead);
            }

            previous = (word >> (64 - valid)) & 1;
        }

        runs[count - 1] = width - runStart;
        return count;
    }

    private static ulong LoadBigEndian(ReadOnlySpan<byte> row, int offset)
    {
        if (offset + 8 <= row.Length)
            return BinaryPrimitives.ReadUInt64BigEndian(row[offset..]);
        ulong value = 0;
        var shift = 56;
        for (var i = offset; i < row.Length; i++, shift -= 8)
        {
            value |= (ulong)row[i] << shift;
        }

        return value;
    }
}

public static class GrayRunExtractor
{
    // Rows whose darkest and brightest pixel differ by less than this carry no bars. Without the floor a
    // white row of 250..255 gets threshold 252 and paper or JPEG noise turns into black runs.
    public const int DefaultMinimumContrast = 40;

    // Local contrast that overrides the row threshold, as a fraction (1/n) of the row's contrast. Only matters for a low
    // MinimumContrast, where paper noise would otherwise become bars next to black print.
    private const int LocalContrastDivisor = 8;

    private const int BlockSize = 64;

    // Black = value below the midpoint of the darkest and brightest pixel. The midpoint is taken over the row, unless the
    // surroundings of a 64-pixel block need their own: gray bars in the same row as black print lie entirely above the
    // midpoint of the row. Up to 64 pixels are compared per instruction (Vector512, else Vector256, else Vector128) and
    // 64 pixels become one word; only the set transition bits are visited.
    public static int Extract(ReadOnlySpan<byte> gray, Span<int> runs,
        int minimumContrast = DefaultMinimumContrast)
    {
        if (gray.IsEmpty || runs.Length < gray.Length + 1)
            throw new ArgumentException("Row or run buffer is too small.");

        var content = Content(gray, out var row);
        if (row.Contrast < minimumContrast)
            return BlankRow(gray.Length, runs);

        var localContrast = Math.Max(minimumContrast, row.Contrast / LocalContrastDivisor);
        var previousRange = GrayRange.Empty;
        var range = BlockRange(gray, content, 0);
        var count = 1;
        var runStart = 0;
        runs[0] = 0;
        ulong previous = 1; // A virtual black pixel left of x = 0, so run zero is black (maybe empty).

        for (var blockStart = 0; blockStart < gray.Length; blockStart += BlockSize)
        {
            // The neighbours belong to the window: a wide bar can fill a block completely.
            var nextRange = BlockRange(gray, content, blockStart + BlockSize);
            var threshold = Threshold(row, previousRange.Union(range).Union(nextRange), localContrast);
            previousRange = range;
            range = nextRange;

            var limit128 = Vector128.Create((byte)threshold);
            var limit256 = Vector256.Create((byte)threshold);
            var limit512 = Vector512.Create((byte)threshold);
            var valid = Math.Min(BlockSize, gray.Length - blockStart);
            ulong word = 0; // Bit i set = pixel blockStart + i is black.
            var k = 0;

            if (Vector512.IsHardwareAccelerated && valid == 64)
            {
                word = Vector512.LessThan(Vector512.Create(gray.Slice(blockStart, 64)), limit512)
                    .ExtractMostSignificantBits();
                k = 64;
            }
            else if (Vector256.IsHardwareAccelerated)
            {
                for (; k + 32 <= valid; k += 32)
                {
                    var pixels = Vector256.Create(gray.Slice(blockStart + k, 32));
                    word |= (ulong)Vector256.LessThan(pixels, limit256).ExtractMostSignificantBits() << k;
                }
            }

            for (; k + 16 <= valid; k += 16)
            {
                var pixels = Vector128.Create(gray.Slice(blockStart + k, 16));
                word |= (ulong)Vector128.LessThan(pixels, limit128).ExtractMostSignificantBits() << k;
            }

            for (; k < valid; k++)
            {
                if (gray[blockStart + k] < threshold)
                    word |= 1UL << k;
            }

            var changes = word ^ ((word << 1) | previous);
            if (valid < 64)
                changes &= (1UL << valid) - 1;
            while (changes != 0)
            {
                var position = blockStart + BitOperations.TrailingZeroCount(changes);
                runs[count - 1] = position - runStart;
                runStart = position;
                count++;
                changes &= changes - 1;
            }

            previous = (word >> (valid - 1)) & 1;
        }

        runs[count - 1] = gray.Length - runStart;
        return count;
    }

    // The part of the row between the quiet zones. A dark run at either end is the scanner background beside the sheet,
    // never a bar, because a barcode needs white space on both sides. It must not take part in the threshold.
    private static Range Content(ReadOnlySpan<byte> gray, out GrayRange range)
    {
        range = Measure(gray);
        var paper = range.Middle;
        if (gray[0] >= paper && gray[^1] >= paper)
            return ..;

        var start = gray.IndexOfAnyInRange(paper, byte.MaxValue);
        var end = gray.LastIndexOfAnyInRange(paper, byte.MaxValue) + 1;
        range = Measure(gray[start..end]);
        return start..end;
    }

    private static GrayRange BlockRange(ReadOnlySpan<byte> gray, Range content, int blockStart)
    {
        var start = Math.Max(blockStart, content.Start.GetOffset(gray.Length));
        var end = Math.Min(blockStart + BlockSize, content.End.GetOffset(gray.Length));
        return start < end ? Measure(gray[start..end]) : GrayRange.Empty;
    }

    // The row's midpoint stays in use as long as it separates the local dark and bright pixels clearly, so ordinary black
    // on white is not affected by gray specks around it.
    private static int Threshold(GrayRange row, GrayRange local, int minimumContrast)
    {
        var margin = local.Contrast / 4;
        return local.Contrast < minimumContrast || (row.Middle >= local.Min + margin && row.Middle <= local.Max - margin)
            ? row.Middle
            : local.Middle;
    }

    private readonly record struct GrayRange(byte Min, byte Max)
    {
        public static GrayRange Empty => new(byte.MaxValue, byte.MinValue);

        public int Contrast => Max - Min; // Negative when empty.
        public byte Middle => (byte)((Min + Max) / 2);

        public GrayRange Union(GrayRange other) => new(Math.Min(Min, other.Min), Math.Max(Max, other.Max));
    }

    private static GrayRange Measure(ReadOnlySpan<byte> gray)
    {
        int min = 255, max = 0;
        var i = 0;

        if (Vector256.IsHardwareAccelerated && gray.Length >= 32)
        {
            var minimum = Vector256.Create((byte)255);
            var maximum = Vector256<byte>.Zero;
            for (; i + 32 <= gray.Length; i += 32)
            {
                var pixels = Vector256.Create(gray.Slice(i, 32));
                minimum = Vector256.Min(minimum, pixels);
                maximum = Vector256.Max(maximum, pixels);
            }

            min = ReduceMin(Vector128.Min(minimum.GetLower(), minimum.GetUpper()));
            max = ReduceMax(Vector128.Max(maximum.GetLower(), maximum.GetUpper()));
        }

        if (i + 16 <= gray.Length)
        {
            var minimum = Vector128.Create((byte)255);
            var maximum = Vector128<byte>.Zero;
            for (; i + 16 <= gray.Length; i += 16)
            {
                var pixels = Vector128.Create(gray.Slice(i, 16));
                minimum = Vector128.Min(minimum, pixels);
                maximum = Vector128.Max(maximum, pixels);
            }

            min = Math.Min(min, ReduceMin(minimum));
            max = Math.Max(max, ReduceMax(maximum));
        }

        for (; i < gray.Length; i++)
        {
            min = Math.Min(min, gray[i]);
            max = Math.Max(max, gray[i]);
        }

        return new GrayRange((byte)min, (byte)max);
    }

    // Horizontal reductions: fold 64-bit halves, then shift by 32, 16 and 8 bits. Only lane 0 is
    // meaningful afterwards. Replaces 16 GetElement calls per row.
    private static byte ReduceMin(Vector128<byte> v)
    {
        v = Vector128.Min(v, Vector128.Shuffle(v.AsUInt64(), Vector128.Create(1UL, 0UL)).AsByte());
        v = Vector128.Min(v, Vector128.ShiftRightLogical(v.AsUInt64(), 32).AsByte());
        v = Vector128.Min(v, Vector128.ShiftRightLogical(v.AsUInt64(), 16).AsByte());
        v = Vector128.Min(v, Vector128.ShiftRightLogical(v.AsUInt64(), 8).AsByte());
        return v.ToScalar();
    }

    private static byte ReduceMax(Vector128<byte> v)
    {
        v = Vector128.Max(v, Vector128.Shuffle(v.AsUInt64(), Vector128.Create(1UL, 0UL)).AsByte());
        v = Vector128.Max(v, Vector128.ShiftRightLogical(v.AsUInt64(), 32).AsByte());
        v = Vector128.Max(v, Vector128.ShiftRightLogical(v.AsUInt64(), 16).AsByte());
        v = Vector128.Max(v, Vector128.ShiftRightLogical(v.AsUInt64(), 8).AsByte());
        return v.ToScalar();
    }

    // One empty black run and one white run spanning the row.
    private static int BlankRow(int width, Span<int> runs)
    {
        runs[0] = 0;
        runs[1] = width;
        return 2;
    }
}

// RGB input only exists for in-memory images, never for the TIFF readers. One luma row goes through the gray extractor.
public static class Rgb24RunExtractor
{
    public static int Extract(ReadOnlySpan<byte> rgb, Span<int> runs,
        int minimumContrast = GrayRunExtractor.DefaultMinimumContrast)
    {
        var width = rgb.Length / 3;
        if (width <= 0 || runs.Length < width + 1)
            throw new ArgumentException("Row or run buffer is too small.");

        var buffer = ArrayPool<byte>.Shared.Rent(width);
        try
        {
            var luma = buffer.AsSpan(0, width);
            for (int x = 0, offset = 0; x < luma.Length; x++, offset += 3)
                luma[x] = Luma(rgb.Slice(offset, 3));

            return GrayRunExtractor.Extract(luma, runs, minimumContrast);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static byte Luma(ReadOnlySpan<byte> pixel)
        => (byte)((pixel[0] * 77 + pixel[1] * 150 + pixel[2] * 29) >> 8);
}
