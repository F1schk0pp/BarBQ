namespace BarBQ.Barcodes;

// ReSharper disable once UnusedTypeParameter
public interface IBarcodeOption<TSelf> : IBarcodeOption where TSelf : struct;

public interface IBarcodeOption
{
    BarcodeSearchOptions BarcodeSearchOptions { get; }

    // Optional. Once this many barcodes were returned for this profile it stops searching, and the scan
    // ends early when every profile has reached its limit. null = unlimited.
    int? MaximumBarcodes { get; }
}