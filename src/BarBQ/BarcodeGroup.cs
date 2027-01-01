namespace BarBQ;

public struct BarcodeGroup
{
    internal BarcodeTextBuffer Text;
    internal BarcodeSymbology Symbology;
    internal int ProfileId, TextLength, Count, FirstRow, LastRow;
    internal int LastStart, LastEnd, MinX, MaxX;
    internal float NarrowSum, MinWide, MaxWide;
    internal double QualitySum;
    internal BarcodeValidationResult Validation;
}
