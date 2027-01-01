namespace BarBQ.ImageDecoder.TiffImageDecoder;

internal enum TiffSampleKind : byte
{
    None,
    U8,
    S8,
    U16,
    S16,
    U32,
    S32,
    U64,
    S64,
    F32,
    F64
}
