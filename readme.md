# BarBQ

🔥HOT OFF THE GRILL🔥

BarBQ is a high-performance, allocation-conscious 1D barcode reader for .NET 11. It reads an image one row at a time, turns each row into run lengths, and decodes the runs with static, generic decoders. Streamable images are never held as a full bitmap, and no managed objects are created per row.

## Capabilities

### Symbologies

| Symbology | Length | Check character | Notes |
|---|---|---|---|
| Interleaved 2 of 5 (ITF-25 / ITF-14) | Even, 2-64 by default | MOD 10, only with `ValidateMod10()` | Optional thick-bar width limits. |
| Code 128 | 1-80 by default | Modulo 103, always checked | Code sets A, B and C, Shift and code-set switches. A leading FNC1 is dropped (GS1-128 is not a separate type); a later FNC1 becomes `\u001D` (GS). FNC4 adds 128 to the following characters, so `ü` and the rest of Latin-1 are read. |
| Code 39 | 1-64 by default | MOD 43, only with `ValidateCheckDigit()` | `Standard`, `FullAscii` and `Auto` modes. Gaps between characters may be up to 5.3 narrow elements wide. |
| EAN-13 | Exactly 13 | MOD 10, always checked | The first digit comes from the parity pattern of the left half. |
| Patch codes | 1 (`1`, `2`, `3`, `4`, `6`, `T`) | None | Selectable types, quiet-zone, height and ratio filters. At most one per profile. |

### Input

The default reader (`ImageRowReader`) looks at the first four bytes of the stream:

- **TIFF and BigTIFF** go to [LibTiff.NET](https://www.nuget.org/packages/BitMiracle.LibTiff.NET). Stripped, top-left, single-sample grayscale TIFFs (1-bit, and 8/16/32/64-bit integer or float) are streamed row by row with any codec (G3, G4, LZW, ZIP, PackBits, RLE, JPEG, uncompressed). Tiled, flipped, palette, RGB, CMYK and alpha TIFFs fall back to a full decode. One page is read per scan: the first, or the one set with `LibTiffDecoderOptions.DirectoryIndex`.
- **Everything else** (JPEG, progressive JPEG, PNG, BMP, and WebP or the first GIF frame where the native Skia build supports them) goes to [SkiaSharp](https://www.nuget.org/packages/SkiaSharp). Top-down images with an upright orientation are streamed by scanline. Bottom-up BMPs and EXIF-rotated photos fall back to a full decode, with the EXIF orientation applied.
- Rows reach the decoders as packed bilevel or 8-bit grayscale. Colour is converted to luma per row.
- The stream must be readable and seekable.
- **Images in memory** are scanned without a file through `ImageBuffer` (see below).

### Behaviour

- Scans the whole image and returns every barcode it finds, not just the first.
- Decoding is forward-only: bars must be vertical, so a barcode is read left to right along a row. Rotated barcodes are not supported, and patch codes printed as horizontal stripes are not seen.
- A bad check character never suppresses a barcode. Read `Validation` on the result and decide what to do.
- Several profiles, including several of the same symbology, run in one pass. A profile that reaches its `MaxBarcodes` stops decoding and frees its group slots for the remaining profiles.

## Requirements

- .NET 11
- `BitMiracle.LibTiff.NET` 2.4.660
- `SkiaSharp` 4.159.0 with `SkiaSharp.NativeAssets.Win32` and `SkiaSharp.NativeAssets.Linux.NoDependencies` (the package brings both, whatever system it is built on)
- Platforms: x64 and ARM64. The library is AOT-compatible and does not use `unsafe` code.

## Quick start

```csharp
using BarBQ;

var config = new BarcodeReaderBuilder()
    .AddItf25(o => o.ExactLength(8))   // Interleaved 2 of 5
    .AddPatchCode()                    // patch codes, same image pass
    .Build();

using var stream = File.OpenRead("scan.tif");

foreach (var barcode in config.Scan(stream))
{
    Console.WriteLine($"{barcode.Symbology}: {barcode.Value} at {barcode.Bounds}");
}
```

`Build()` throws `InvalidOperationException` if no barcode type was added. It takes a snapshot: later `Add...` calls on the same builder do not change a configuration that was already built. Build it once at startup and reuse it for every image.

Barcode option values are validated when a scan starts, not in `Build()`. For example, `AddItf25(o => o.ExactLength(7))` builds fine, and `Scan` then throws `ArgumentException` ("ITF exact length must be even and at least two").

## Examples

Each `Add...` method has three forms that give the same result: no arguments (defaults), an options struct, or a lambda that configures a builder. The lambda runs once, inside `Add...`.

```csharp
var config = new BarcodeReaderBuilder()
    .AddItf25()                                     // defaults
    .AddItf25(new Itf25Options(exactLength: 14))    // options struct
    .AddItf25(o => o.ExactLength(14))               // builder lambda
    .Build();
```

### Tuned for warehouse and shipping labels

```csharp
var config = new BarcodeReaderBuilder()
    // ITF-14 on cartons: exactly 14 digits, check digit verified, up to 3 per image
    .AddItf25(o => o.ExactLength(14).ValidateMod10().MaxBarcodes(3))

    // Code 128 order numbers, 8-20 characters, ignore tiny symbols
    .AddCode128(o => o.Length(8, 20).MinModuleWidth(2))

    // Code 39 asset tags with lowercase letters: Full ASCII, check character verified
    .AddCode39(o => o.FullAscii().ValidateCheckDigit().Length(4, 30))

    // Patch 2 or Patch T separator sheets only
    .AddPatchCode(o => o.AcceptedTypes(PatchCodeTypes.Patch2 | PatchCodeTypes.PatchT).MinHeight(40))
    .Build();
```

### Two profiles of the same symbology

Use this when different label families share a symbology but differ in length or mode.

```csharp
var config = new BarcodeReaderBuilder()
    .AddCode39(o => o.Standard().ExactLength(10))
    .AddCode39(o => o.FullAscii().Length(11, 30))
    .Build();
```

The length ranges do not overlap, so each label matches only one profile. If both match, the barcode is reported once, through the profile that was added first. `ProfileId` tells them apart: it is the zero-based position of the `Add...` call (`AddItf25().AddPatchCode()` gives ITF profile 0 and patch profile 1).

### Scanner options and row readers

`Build` has four overloads. All of them throw `InvalidOperationException` when no barcode type was added.

| Overload | Returns | Scanner |
|---|---|---|
| `Build()` | `BarcodeReaderConfiguration` | A new `BarcodeScanner` with default options. |
| `Build(BarcodeScannerOptions)` | `BarcodeReaderConfiguration` | A new `BarcodeScanner` with these options. |
| `Build(BarcodeScanner)` | `BarcodeReaderConfiguration` | The scanner you pass in. |
| `Build<TReader>(BarcodeScanner<TReader>)` | `BarcodeReaderConfiguration<TReader>` | The scanner you pass in, with its row reader. |

`BarcodeReaderConfiguration` derives from `BarcodeReaderConfiguration<ImageRowReader>`, so all four results have the same `Scan` and `Enumerate` methods.

```csharp
using BarBQ.BarcodeDecoder;

var builder = new BarcodeReaderBuilder()
    .AddItf25(o => o.ExactLength(8))
    .AddPatchCode();

// Scanner options
var fast = builder.Build(new BarcodeScannerOptions
{
    RowStep = 2,          // run extraction and decoding on every second row
    MinimumContrast = 20, // accept fainter prints
});

// One scanner shared by several configurations
var scanner = new BarcodeScanner(new BarcodeScannerOptions { GroupCapacity = 64 });
var labels = builder.Build(scanner);

// TIFF only: skips the format probe
var tiffOnly = builder.Build(new BarcodeScanner<LibTiffRowReader>());
```

`Build(BarcodeScannerOptions)` creates the scanner immediately, so invalid scanner options fail in `Build`: `RowStep = 0` throws `ArgumentOutOfRangeException`, and `null` throws `ArgumentNullException`. The overloads that take a scanner throw `ArgumentNullException` in `Build` for a `null` scanner. Every overload first checks for at least one barcode type, so an empty builder throws `InvalidOperationException` even when the scanner is also `null`.

`LibTiffRowReader` reads TIFF only: a PNG passed to `tiffOnly.Scan` throws `InvalidDataException`. `SkiaRowReader` is the non-TIFF counterpart. Scanners hold no per-scan state, so one instance can serve every configuration and image.

### Decoder options

`Tiff` and `Skia` in `BarcodeScannerOptions` reach the reader that opens the file:

```csharp
using BarBQ.ImageDecoder;
using BarBQ.ImageDecoder.TiffImageDecoder;

var config = builder.Build(new BarcodeScannerOptions
{
    // Second page, and a damaged strip does not end the scan
    Tiff = new LibTiffDecoderOptions(directoryIndex: 1, stopOnError: false, diagnostics: m => logger.LogWarning("{Tiff}", m)),

    // Read what is there of a truncated JPEG or PNG
    Skia = new SkiaDecoderOptions(stopOnError: false),
});
```

`diagnostics` receives every LibTiff warning and error of the scan. Without it they go to the console, as LibTiff does by default. An `InvalidDataException` for a broken TIFF contains the first and the last LibTiff error in either case.

### Images in memory

`ImageBuffer` describes pixels you already have, for example a TWAIN memory transfer. Nothing is copied or encoded:

```csharp
// 1 bit per pixel, 1 = white
var image = new ImageBuffer(width, height, strideBytes, SourcePixelFormat.BilevelPacked, pixels, blackIsZero: true);

foreach (var barcode in config.Enumerate(image))
    Console.WriteLine(barcode.Value);
```

`Grayscale8` and `Rgb24` work the same way. Rows must be stored top-down. `Scan(image)` returns the list instead. The pixels must stay unchanged until the scan ends.

### Cancelling a scan

`Scan` and `Enumerate` accept a `CancellationToken` as second argument and throw `OperationCanceledException`. The token is checked before every row. An image that needs a full decode first, such as an EXIF-rotated JPEG, cannot be interrupted during that decode.

```csharp
var results = config.Scan(stream, cancellationToken);
```

### Using the scanner directly

Without the builder, pass the options structs to the scanner as profiles:

```csharp
using BarBQ.Barcodes.Patchcode;
using BarBQ.Barcodes.TwoOfFiveInterleaved;

var scanner = new BarcodeScanner();

using var stream = File.OpenRead("scan.tif");

var results = scanner.Scan(stream,
    new Itf25Options(exactLength: 8, maximumBarcodes: 1),
    new PatchCodeOptions(PatchCodeTypes.Patch2));
```

A configuration converts implicitly to `ReadOnlySpan<BarcodeOptionProfile>`, which binds to the `params ReadOnlySpan<BarcodeOptionProfile>` parameter of `Scan` and `Enumerate`. A built profile set can therefore go straight to any scanner without a copy:

```csharp
var config = new BarcodeReaderBuilder()
    .AddItf25(o => o.ExactLength(8))
    .AddPatchCode()
    .Build();

var results = scanner.Scan(stream, config);
```

The span is read-only, so a configuration cannot be changed after `Build`. The conversion carries only the profiles, not the configuration's scanner or row reader: profiles from `tiffOnly` passed to a default `BarcodeScanner` also read PNG files. Converting a `null` configuration throws `NullReferenceException`.

## Reading results

There are two ways to get results. Both carry the same data.

| Method | Returns | Use when |
|---|---|---|
| `Scan(stream)` | `IReadOnlyList<ManagedBarcodeResult>` | You want a simple list. Each result is a record with a `string` value. |
| `Enumerate(stream)` | `BarcodeScan<TReader>` (`BarcodeScan<ImageRowReader>` by default), yielding `BarcodeResult` | You want results as they are found, with no string allocation. |

`BarcodeResult` is a `readonly ref struct`. Its `Value` is a `ReadOnlySpan<char>` that is only valid inside the loop body. To keep a result after the loop, call `ToManaged()`:

```csharp
var kept = new List<ManagedBarcodeResult>();

foreach (var barcode in config.Enumerate(stream))
{
    if (barcode.Symbology == BarcodeSymbology.Code128 && barcode.Value.StartsWith("PO-"))
        kept.Add(barcode.ToManaged());
}
```

A `BarcodeScan` can be enumerated once. A second `foreach` throws `InvalidOperationException`; call `Enumerate` again for a new pass. Results arrive when a barcode's group of rows is complete, so the order follows where barcodes end on the page, not strictly top to bottom.

### Result fields

| Field | Meaning |
|---|---|
| `Value` | The decoded text. A Code 39 or ITF check character is part of the text; the Code 128 check character is not. |
| `Symbology` | Which barcode type matched (`Interleaved2Of5`, `Code128`, `Code39`, `Ean13`, `PatchCode`). |
| `ProfileId` | The zero-based profile that produced the result. |
| `Bounds` | `Rectangle(X, Y, Width, Height)` in image pixels. `X + Width` is the first column after the barcode. With `RowStep > 1` the height is accurate to `RowStep` rows. |
| `Confidence` | Average match quality over all rows and symbols, from 0 to 1. Each symbology measures it differently, so compare values only within one. |
| `Validation` | The check-character outcome (see below). |
| `RecommendedMinThickBarWidth`, `RecommendedMaxThickBarWidth` | Measured wide-bar width range, widened by 10 percent either way. Feed them into `ThickBarWidth(min, max)` on an ITF-25 profile to tighten later scans of similar images. |

### Validation

`Validation` is a `BarcodeValidationResult`:

| Field | Meaning |
|---|---|
| `Performed` | `false` when nothing was checked: patch codes, ITF without `ValidateMod10()`, Code 39 without `ValidateCheckDigit()`. |
| `IsValid` | `true` when the check character matches. |
| `Algorithm` | `Mod10` (ITF, EAN-13), `Modulo103` (Code 128), `Mod43` (Code 39) or `None`. |
| `ActualCheckCharacter`, `ExpectedCheckCharacter` | What was printed and what it should be. For Code 128 these are the symbol values (0-102) as `char`. |

Example: EAN-13 `4006381333932` decodes with `IsValid == false` and `ExpectedCheckCharacter == '1'`.

## Options reference

All lengths count decoded characters. Quiet zones are measured in narrow elements (modules) of the barcode being read.

**Interleaved 2 of 5** (`AddItf25`, `Itf25Options`)

| Method | Default | Meaning |
|---|---|---|
| `ExactLength(int)` | none | Accept only this length. Must be even and at least 2. |
| `Length(int min, int max)` | 2-64 | Accepted range; must contain an even length. Clears `ExactLength`. |
| `ValidateMod10(bool)` | false | Verify the MOD 10 check digit (weights 3, 1 from the right). |
| `ThickBarWidth(int? min, int? max)` | none | Accepted wide-bar width in pixels. |
| `QuietZone(float)` | 10 | Minimum quiet zone on each side. |
| `MaxBarcodes(int)` | none | Cap on barcodes for this profile. At least 1. |

**Code 128** (`AddCode128`, `Code128Options`)

| Method | Default | Meaning |
|---|---|---|
| `QuietZone(float)` | 10 | Minimum quiet zone on each side. At least 10. |
| `MinModuleWidth(int)` | 1 | Rejects symbols with a smaller average module, in pixels. |
| `ExactLength(int)` | none | Accept only this length. The builder accepts 0-255; the scan requires 1-128. |
| `Length(int min, int max)` | 1-80 | Accepted range, at most 128. Clears `ExactLength`. |
| `MaxBarcodes(int)` | none | Cap on barcodes for this profile. At least 1. |

**Code 39** (`AddCode39`, `Code39Options`)

| Method | Default | Meaning |
|---|---|---|
| `Standard()` / `FullAscii()` / `AutoDetect()` / `Mode(...)` | Standard | How `$ / + %` are interpreted (see below). |
| `ValidateCheckDigit(bool)` | false | Verify the MOD 43 check character (the last character). |
| `QuietZone(float)` | 10 | Minimum quiet zone. At least 10. |
| `MinNarrowWidth(int)` | 1 | Rejects symbols with a narrower element, in pixels. |
| `ExactLength(int)` / `Length(min, max)` | 1-64 | Accepted decoded length. `+A+B+C+D` is 4 characters in Full ASCII mode. |
| `MaxBarcodes(int)` | none | Cap on barcodes for this profile. At least 1. |

**EAN-13** (`AddEan13`, `Ean13Options`)

| Method | Default | Meaning |
|---|---|---|
| `QuietZone(float)` | 11 | Minimum quiet zone on the left. At least 7. The right side needs 7, as in the specification. |
| `MinModuleWidth(int)` | 1 | Rejects symbols with a smaller module, in pixels. |
| `MaxBarcodes(int)` | none | Cap on barcodes for this profile. At least 1. |

**Patch codes** (`AddPatchCode`, `PatchCodeOptions`)

| Method | Default | Meaning |
|---|---|---|
| `AcceptedTypes(PatchCodeTypes)` | All | Flags: `Patch1` = 1, `Patch2` = 2, `Patch3` = 4, `Patch4` = 8, `Patch6` = 16, `PatchT` = 32, `All` = 63. |
| `QuietZone(float)` | 3 | White space on both sides, in narrow bar widths. At least 1. |
| `MinHeight(int)` | 30 | Rows a patch must span. |
| `MinWideRatio(float)` | 1.5 | Smallest ratio between the narrowest wide bar and the widest narrow bar, 1.1-2.4. The mean wide:narrow ratio must also be 1.8-3.5. |
| `MinNarrowWidth(float)` | 6 | Smallest mean width of the two narrow bars, in pixels. Keeps parts of ordinary barcodes from being read as a patch. Use 12 at 200 dpi and 18 at 300 dpi; 0 disables it. |

`MaxBarcodes` is fixed at 1 for patch codes.

**Scanner** (`BarcodeScannerOptions`)

Pass these to `Build(BarcodeScannerOptions)` or to the `BarcodeScanner` constructor.

| Property | Default | Meaning |
|---|---|---|
| `GroupCapacity` | 32 | Barcodes that can be tracked at the same time. When all are in use, a new candidate replaces the one seen in the fewest rows. |
| `RowStep` | 1 | Decode every Nth row. Must be between 1 and `Grouping.MaximumLineDistance`. Every row is still read, because codecs such as G4 need it. |
| `MinimumContrast` | 40 | Rows whose darkest and brightest gray differ by less than this are blank. 0-255; 0 disables it. Bilevel rows are not affected. |
| `Grouping` | `ScanGroupingOptions.Default` | How row hits are merged into one barcode (below). |
| `Tiff` | `LibTiffDecoderOptions.Default` | Page, error handling, memory limit and diagnostics for TIFF files. |
| `Skia` | `SkiaDecoderOptions.Default` | Error handling and memory limit for all other files. |

`ScanGroupingOptions(minimumMatchingLines, maximumLineDistance, minimumOverlapFraction, maximumNarrowWidthDifference)` defaults to `(2, 8, 0.5, 0.35)`. A barcode needs hits on 2 rows. Hits up to 8 rows apart with at least 50 percent horizontal overlap and a narrow-width difference of at most 35 percent join the same group. A smaller distance splits one label into two results on scans with damaged rows.

Damaged rows can also decode to a different value. If two groups of one profile cover the same columns and their rows interleave, only the group with more rows is reported. Directly above or below a stronger group, this applies to groups up to `maximumLineDistance` (8) rows high; taller ones count as a second label.

### Limits

| Limit | Value | When exceeded |
|---|---|---|
| Profiles per scan | 16 | `ArgumentException` when the scan starts (also for a built configuration with 17 `Add...` calls). |
| Decoded text length | 128 characters | `ArgumentOutOfRangeException` for `ExactLength`, `ArgumentException` for `Length`, when the scan starts. |
| Image width | 65,535 pixels | `InvalidDataException` when the scan starts, `ArgumentOutOfRangeException` from the `ImageBuffer` constructor. |
| Active groups | `GroupCapacity` (32) | The candidate seen in the fewest rows is dropped and the scan continues. |

## Code 39 modes

Standard Code 39 and Full ASCII Code 39 print identically, so the reader cannot tell them apart from the bars alone. Choose a mode that matches your labels.

| Mode | Behaviour |
|---|---|
| `Standard` | Every character is literal. `H+E+L+L+O` stays `H+E+L+L+O`. |
| `FullAscii` | `$ / + %` followed by a letter decode to one ASCII character. `H+E+L+L+O` becomes `Hello`, `%U` becomes NUL. An invalid or dangling prefix (`A$5`, `/P`, `AB+`) rejects the candidate. |
| `Auto` | Uses Full ASCII only if the text has at least one prefix, every prefix has a legal partner, and the text does not start with `+` (HIBC labels start with a literal `+`). Otherwise it stays literal: `+A123`, `A$5` and `AB+` are returned as printed. |

With a check character, MOD 43 is computed over the raw symbols, not the decoded text: the check for `H+E+L+L+O` is `3`, and the result reads `Hello3`. A check character that happens to be `$`, `/`, `+` or `%` is treated as the check, not as a prefix (`Z6+` is valid).

Prefer `Standard` or `FullAscii` when you know the label format. `Auto` is a heuristic and can guess wrong on an ambiguous label such as `A+B`.

## Tips

- When several profiles match the same barcode, only the first one reports it. Add the specific profile before the general one, or keep their length ranges disjoint.
- Use `ExactLength` whenever the format is fixed (ITF-14 is 14 digits). It rejects look-alikes early.
- Set `MaxBarcodes` when you know how many labels a page has. The profile stops decoding as soon as it is reached, so you can take the meat off the grill early.
- Raise `MinModuleWidth` or `MinNarrowWidth` to reject noise on scans with a known resolution, and raise `QuietZone` to reduce false positives on busy pages.
- Lower `MinimumContrast` for faint prints. Gray 120 bars on gray 140 paper (contrast 20) are blank at the default 40 and found at 0.
- Gray bars are read next to black areas in the same rows, such as the black edge a scanner leaves beside the sheet. Black print closer than about 128 pixels can still hide them, or cut an ITF code short: use `ExactLength` there.
- `RowStep = 2` halves decoding work. Rare, medium or well-done: you pick the `RowStep`. On the generated page with five ITF labels it still finds all 5.

## Design

- Rows are decoded from run lengths held in bounded stack storage or pooled buffers. The scan path allocates little and copies no pixel data.
- Decoders implement a static-abstract generic interface (`IBarcode1DDecoder<TSelf, TOptions>`), so each symbology is specialised at compile time and decoded without virtual dispatch.
- Row thresholding compares up to 64 pixels per instruction with `Vector128`, `Vector256` and `Vector512`.
- Options are `readonly struct`s. Each one is boxed once, when it becomes a `BarcodeOptionProfile`; a configuration that is reused does not box again. The fluent builders exist only at setup time.
- `BarcodeResult` is a `readonly ref struct` that points at scratch memory, so streaming results need no per-barcode allocation.
- No `unsafe` code. Skia's scanline API needs a raw address, so its single row buffer is allocated on the pinned object heap.

## Project layout

| Folder | Contents |
|---|---|
| `src/BarBQ` | The library. |
| `src/Tests` | TUnit tests: one file per symbology (`Itf25Tests`, `Code128Tests`, `Code39FullAsciiTests`, `Ean13Tests`, `PatchCodeTests`), plus `SymbologyCrossTests` (no label is read by a foreign decoder), `TiffMessageTests`, `ScannerInputTests`, `BarcodeScannerTests` and `FluentApiTests`. |
| `src/Tests/TestPages.cs` | Generated test pages, encoded in memory: three pages in 12 encodings (BMP, JPG, progressive JPG, PNG and 8 TIFF compressions), and six sheets with scanner defects as G4 TIFF and JPG. The repository holds no test images. |
| `src/Benchmarks` | BenchmarkDotNet runs on a generated G4 page with five ITF labels: ITF plus patch code, each alone, row decoding only, and TIFF open only (baseline). |

## Testing

Tests use [TUnit](https://github.com/thomhurst/TUnit) on Microsoft.Testing.Platform. Run them with:

```
dotnet run --project src/Tests -p:Platform=x64
```

The test encoders (`Itf25TestEncoder`, `Code128TestEncoder`, `Code39TestEncoder`, `Ean13TestEncoder`, `PatchCodeTestEncoder`) build bar patterns from the specifications, not from the decoder tables. `SyntheticPage` renders them into pages for full-scanner tests, and `PageEncoder` writes those in every tested format.

## Benchmarks

```
dotnet run -c Release --project src/Benchmarks -p:Platform=x64
```
