namespace BarBQ;

public enum BarcodeChecksumAlgorithm : byte
{
    None,
    Mod10,
    Modulo103,
    Mod43
}
