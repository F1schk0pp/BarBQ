namespace BarBQ.ImageDecoder.TiffImageDecoder;

internal static class TiffSampleConverter
{
    public static bool TryGetKind(int bits, int format, out TiffSampleKind kind)
    {
        kind = (bits, format) switch
        {
            (8, 1) => TiffSampleKind.U8,
            (8, 2) => TiffSampleKind.S8,
            (16, 1) => TiffSampleKind.U16,
            (16, 2) => TiffSampleKind.S16,
            (32, 1) => TiffSampleKind.U32,
            (32, 2) => TiffSampleKind.S32,
            (64, 1) => TiffSampleKind.U64,
            (64, 2) => TiffSampleKind.S64,
            (32, 3) => TiffSampleKind.F32,
            (64, 3) => TiffSampleKind.F64,
            _ => TiffSampleKind.None
        };
        return kind != TiffSampleKind.None;
    }

    // Samples are in host byte order (LibTiff swaps while decoding).
    public static void Convert(ReadOnlySpan<byte> source, Span<byte> destination, TiffSampleKind kind,
        bool invert, double floatBlack, double floatScale)
    {
        switch (kind)
        {
            case TiffSampleKind.U8:
                source[..destination.Length].CopyTo(destination);
                break;
            case TiffSampleKind.S8:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)(source[i] ^ 0x80);
                }

                break;
            case TiffSampleKind.U16:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)(BitConverter.ToUInt16(source[(i * 2)..]) >> 8);
                }

                break;
            case TiffSampleKind.S16:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)((BitConverter.ToUInt16(source[(i * 2)..]) ^ 0x8000) >> 8);
                }

                break;
            case TiffSampleKind.U32:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)(BitConverter.ToUInt32(source[(i * 4)..]) >> 24);
                }

                break;
            case TiffSampleKind.S32:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)((BitConverter.ToUInt32(source[(i * 4)..]) ^ 0x80000000u) >> 24);
                }

                break;
            case TiffSampleKind.U64:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)(BitConverter.ToUInt64(source[(i * 8)..]) >> 56);
                }

                break;
            case TiffSampleKind.S64:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = (byte)((BitConverter.ToUInt64(source[(i * 8)..]) ^ 0x8000000000000000UL) >> 56);
                }

                break;
            case TiffSampleKind.F32:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = FloatToByte(BitConverter.ToSingle(source[(i * 4)..]), floatBlack, floatScale);
                }

                break;
            case TiffSampleKind.F64:
                for (var i = 0; i < destination.Length; i++)
                {
                    destination[i] = FloatToByte(BitConverter.ToDouble(source[(i * 8)..]), floatBlack, floatScale);
                }

                break;
            default:
                throw new InvalidOperationException("Unsupported sample kind.");
        }

        if (invert)
            for (var i = 0; i < destination.Length; i++)
            {
                destination[i] = (byte)(255 - destination[i]);
            }
    }

    private static byte FloatToByte(double value, double black, double scale)
    {
        var normalized = (value - black) * scale;
        if (!(normalized > 0))
            return 0; // Also maps NaN to black.
        return normalized >= 1 ? (byte)255 : (byte)(normalized * 255 + 0.5);
    }
}
