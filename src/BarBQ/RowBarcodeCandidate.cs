namespace BarBQ;

public readonly record struct RowBarcodeCandidate(
    int TextLength,
    int StartX,
    int EndXExclusive,
    float NarrowElementWidth,
    float MinWideElementWidth,
    float MaxWideElementWidth,
    float Confidence,
    int ProfileId = 0,
    // Set by decoders whose check character cannot be recomputed from the decoded text
    // (Code 128, Code 39 Full ASCII). Performed == false means: let TDecoder.Validate decide.
    BarcodeValidationResult Validation = default);
