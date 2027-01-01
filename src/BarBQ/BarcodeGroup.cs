namespace BarBQ;

public struct BarcodeGroup
{
    internal BarcodeTextBuffer Text;
    internal BarcodeSymbology Symbology;
    internal int ProfileId, TextLength, Count, FirstRow, LastRow;
    internal int LastStart, LastEnd, MinX, MaxX;

    // Row count and last row of the strongest finished group that covers the same columns; 0 = none.
    internal int RivalCount, RivalLastRow;
    internal float NarrowSum, MinWide, MaxWide;
    internal double QualitySum;
    internal BarcodeValidationResult Validation;
}
