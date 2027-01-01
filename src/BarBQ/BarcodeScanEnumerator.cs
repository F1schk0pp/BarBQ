using BarBQ.BarcodeDecoder;
using BarBQ.Barcodes;

namespace BarBQ;

// Reads a source row by row, groups the hits of neighbouring rows and yields one result per barcode.
internal ref struct BarcodeScanEnumerator<TDecoder, TOptions, TSource>
    where TDecoder : struct, IBarcode1DDecoder<TDecoder, TOptions>
    where TOptions : struct, IBarcodeOption<TOptions>
    where TSource : struct, IRunSource, allows ref struct
{
    private TSource _source;
    private readonly Span<int> _runs;
    private readonly Span<char> _candidateText;
    private readonly Span<char> _resultText;
    private readonly Span<BarcodeGroup> _groups;
    private readonly Span<int> _remaining;
    private readonly ScanGroupingOptions _grouping;
    private readonly int _width;
    private readonly int _height;
    private readonly int _rowStep;
    private readonly int _profileCount;
    private readonly bool _tracking;
    private int _row;
    private int _currentLength;
    private int _currentProfile;
    private BarcodeSymbology _currentSymbology;
    private bool _complete;
    private Rectangle _bounds;
    private float _minWide;
    private float _maxWide;
    private double _confidence;
    private BarcodeValidationResult _validation;
    private bool _hasCurrent;
    private readonly CancellationToken _cancellationToken;

    // Not readonly: RegisterResult switches completed profiles off in this per-enumeration copy.
    // readonly members (ProcessRow) still pass it by `in` without a defensive copy.
    private TOptions _options;

    internal BarcodeScanEnumerator(
        TSource source,
        Span<int> runBuffer,
        Span<char> candidateText,
        Span<char> resultText,
        Span<BarcodeGroup> groups,
        scoped in TOptions options,
        ScanGroupingOptions grouping,
        int rowStep,
        Span<int> profileRemaining,
        CancellationToken cancellationToken)
    {
        _source = source;
        _width = source.Width;
        _height = source.Height;

        if (_width <= 0 || _height <= 0)
            throw new ArgumentException("An initialized image source is required.", nameof(source));

        TDecoder.ValidateOptions(options);

        grouping.Validate();

        if (rowStep < 1 || rowStep > grouping.MaximumLineDistance)
            throw new ArgumentOutOfRangeException(nameof(rowStep),
                "rowStep must be between 1 and the maximum grouping line distance.");

        //if (runBuffer.Length < _width + 2 ||
        //    candidateText.Length < options.BarcodeSearchOptions.MaximumDecodedLength ||
        //    resultText.Length < options.BarcodeSearchOptions.MaximumDecodedLength || groups.IsEmpty)
        //    throw new ArgumentException("Insufficient scanner workspace.");

        if (candidateText.Overlaps(resultText))
            throw new ArgumentException("Candidate and result text must not overlap.");

        _profileCount = TDecoder.ProfileCount(options);
        var tracking = false;

        for (var i = 0; i < _profileCount; i++)
        {
            if (TDecoder.ResultLimit(options, i) != int.MaxValue)
                tracking = true;
        }

        if (tracking)
        {
            if (profileRemaining.Length < _profileCount)
                throw new ArgumentException("Insufficient profile counter workspace.", nameof(profileRemaining));

            for (var i = 0; i < _profileCount; i++)
            {
                profileRemaining[i] = TDecoder.ResultLimit(options, i);
            }
        }

        _remaining = profileRemaining;
        _tracking = tracking;

        _runs = runBuffer;
        _candidateText = candidateText;
        _resultText = resultText;
        _groups = groups;
        _options = options;
        _grouping = grouping;
        _rowStep = rowStep;
        _cancellationToken = cancellationToken;

        _groups.Clear();
    }

    public readonly BarcodeScanEnumerator<TDecoder, TOptions, TSource> GetEnumerator() => this;

    public readonly BarcodeResult Current => _hasCurrent
        ? new BarcodeResult(_resultText[.._currentLength], _currentSymbology, _currentProfile, _bounds, _minWide, _maxWide, _confidence, _validation)
        : throw new InvalidOperationException("MoveNext must return true before accessing Current.");

    public bool MoveNext()
    {
        _hasCurrent = false;

        if (_complete)
            return false;

        while (true)
        {
            // Drain every expired group before reading another row, including singletons.
            for (var i = 0; i < _groups.Length; i++)
            {
                ref var group = ref _groups[i];

                if (group.Count == 0)
                    continue;

                if (_row < _height && _row - group.LastRow <= _grouping.MaximumLineDistance)
                    continue;

                if (TryFinalizeGroup(i))
                    return true;
            }

            if (_row >= _height)
                return false;

            _cancellationToken.ThrowIfCancellationRequested();

            var runCount = _source.ExtractRuns(_row, _runs);

            if (runCount > 0)
                ProcessRow(_runs[..runCount], _row);

            _row += _rowStep;
        }
    }

    public void Dispose() => _source.Dispose();

    private readonly void ProcessRow(scoped ReadOnlySpan<int> runs, int row)
    {
        int nextIndex = 0, nextX = 0;
        Span<ResumePoint> resume = stackalloc ResumePoint[BarcodeOptionProfiles.MaxProfiles];
        resume.Clear();

        while (true)
        {
            var previous = nextIndex;

            if (!TDecoder.TryDecodeNext(runs, ref nextIndex, ref nextX, _options, resume, _candidateText, out var candidate))
                return;

            if (nextIndex <= previous || nextIndex > runs.Length ||
                candidate.TextLength < 1 || candidate.TextLength > _candidateText.Length ||
                candidate.ProfileId < 0 || candidate.ProfileId >= _profileCount ||
                candidate.StartX < 0 || candidate.EndXExclusive <= candidate.StartX ||
                candidate.EndXExclusive > _width ||
                !float.IsFinite(candidate.NarrowElementWidth) || candidate.NarrowElementWidth <= 0 ||
                !float.IsFinite(candidate.MinWideElementWidth) || candidate.MinWideElementWidth <= 0 ||
                !float.IsFinite(candidate.MaxWideElementWidth) ||
                candidate.MaxWideElementWidth < candidate.MinWideElementWidth ||
                !float.IsFinite(candidate.Confidence))
                throw new InvalidOperationException("The row decoder violated its contract.");

            AddCandidate(_candidateText[..candidate.TextLength], in candidate, row);
        }
    }

    private readonly void AddCandidate(scoped ReadOnlySpan<char> text, in RowBarcodeCandidate candidate, int row)
    {
        var free = -1;
        var weakest = 0;

        for (var i = 0; i < _groups.Length; i++)
        {
            ref var group = ref _groups[i];

            if (group.Count == 0)
            {
                if (free < 0)
                    free = i;

                continue;
            }

            if (group.Count < _groups[weakest].Count)
                weakest = i;

            // The profile identifies the symbology, so profile + text + geometry is the group key.
            if (group.ProfileId != candidate.ProfileId || group.TextLength != text.Length || group.LastRow == row ||
                row - group.LastRow > _grouping.MaximumLineDistance)
                continue;

            ReadOnlySpan<char> stored = group.Text;
            if (!stored[..group.TextLength].SequenceEqual(text))
                continue;

            var overlap = Math.Min(group.LastEnd, candidate.EndXExclusive) - Math.Max(group.LastStart, candidate.StartX);
            var minimumLength = Math.Min(group.LastEnd - group.LastStart, candidate.EndXExclusive - candidate.StartX);

            if (overlap < minimumLength * _grouping.MinimumOverlapFraction)
                continue;

            var narrow = group.NarrowSum / group.Count;

            if (Math.Abs(narrow - candidate.NarrowElementWidth) > Math.Max(narrow, candidate.NarrowElementWidth) * _grouping.MaximumNarrowWidthDifference)
                continue;

            Update(ref group, in candidate, row);
            return;
        }

        // Halftones and noise fill the groups with candidates that were seen in one row only. Dropping the weakest
        // one keeps the real barcodes of the image, while an exception would lose all of them.
        if (free < 0)
            free = weakest;

        ref var created = ref _groups[free];
        created = default;
        Span<char> destination = created.Text;
        text.CopyTo(destination);

        created.TextLength = text.Length;
        created.Symbology = TDecoder.ProfileSymbology(_options, candidate.ProfileId);
        created.ProfileId = candidate.ProfileId;
        created.FirstRow = row;
        created.MinX = candidate.StartX;
        created.MaxX = candidate.EndXExclusive;
        created.MinWide = candidate.MinWideElementWidth;

        Update(ref created, in candidate, row);
    }

    private static void Update(ref BarcodeGroup group, in RowBarcodeCandidate candidate, int row)
    {
        group.Count++;
        group.LastRow = row;
        group.LastStart = candidate.StartX;
        group.LastEnd = candidate.EndXExclusive;
        group.MinX = Math.Min(group.MinX, candidate.StartX);
        group.MaxX = Math.Max(group.MaxX, candidate.EndXExclusive);
        group.NarrowSum += candidate.NarrowElementWidth;
        group.MinWide = Math.Min(group.MinWide, candidate.MinWideElementWidth);
        group.MaxWide = Math.Max(group.MaxWide, candidate.MaxWideElementWidth);
        group.QualitySum += candidate.Confidence;

        // Every row of a group decodes to the same text; keep a failed check if any row reported one.
        if (candidate.Validation.Performed && (!group.Validation.Performed || group.Validation.IsValid))
            group.Validation = candidate.Validation;
    }

    private bool TryFinalizeGroup(int index)
    {
        ref var group = ref _groups[index];
        var count = group.Count;

        if (count >= _grouping.MinimumMatchingLines && IsDisplaced(index, out var undecided))
        {
            // Still waiting for the neighbour to grow or to end; the group is checked again after the next row.
            if (undecided)
                return false;

            count = 0;
        }

        group.Count = 0;

        if (count < _grouping.MinimumMatchingLines)
            return false;

        var profile = group.ProfileId;
        if (_tracking && _remaining[profile] == 0)
            return false; // Quota was filled while this group was open.

        // With rowStep > 1 each sample stands for rowStep rows, so the height is accurate to that granularity.
        var height = Math.Min(_height - group.FirstRow, group.LastRow - group.FirstRow + _rowStep);
        if (height < TDecoder.MinimumHeight(_options, profile))
            return false;

        ReadOnlySpan<char> text = group.Text;
        text[..group.TextLength].CopyTo(_resultText);
        _currentLength = group.TextLength;
        _currentProfile = profile;
        _currentSymbology = group.Symbology;
        _validation = group.Validation.Performed
            ? group.Validation
            : TDecoder.Validate(_resultText[.._currentLength], _options, profile);
        _bounds = new Rectangle(group.MinX, group.FirstRow, group.MaxX - group.MinX, height);
        _minWide = group.MinWide;
        _maxWide = group.MaxWide;
        _confidence = group.QualitySum / count;
        _hasCurrent = true;
        MarkRivals(index, count);

        if (_tracking)
            RegisterResult(profile);

        return true;
    }

    // A few damaged rows of a label can decode to another value and form a group of their own. That group often ends
    // before the label does, so it must not be reported, or use up MaxBarcodes, while a stronger one is open.
    private readonly bool IsDisplaced(int index, out bool undecided)
    {
        undecided = false;
        ref readonly var group = ref _groups[index];

        if (group.RivalCount > group.Count && IsSameLabel(in group, int.MinValue, group.RivalLastRow))
            return true;

        for (var i = 0; i < _groups.Length; i++)
        {
            ref readonly var other = ref _groups[i];

            if (i == index || other.Count == 0 || !SharesColumns(in group, in other) ||
                !IsSameLabel(in group, other.FirstRow, other.LastRow))
                continue;

            if (other.Count > group.Count)
            {
                undecided = false;
                return true;
            }

            // The neighbour has just started and may still outgrow this group.
            if (_row < _height && _row - other.LastRow <= _grouping.MaximumLineDistance)
                undecided = true;
        }

        return undecided;
    }

    // Damage at the lower edge of a label ends after the label itself, so the finished group leaves a note.
    private readonly void MarkRivals(int index, int count)
    {
        ref readonly var finished = ref _groups[index];

        for (var i = 0; i < _groups.Length; i++)
        {
            ref var other = ref _groups[i];

            if (i == index || other.Count == 0 || other.RivalCount >= count || !SharesColumns(in finished, in other))
                continue;

            other.RivalCount = count;
            other.RivalLastRow = finished.LastRow;
        }
    }

    private readonly bool SharesColumns(in BarcodeGroup a, in BarcodeGroup b)
    {
        if (a.ProfileId != b.ProfileId)
            return false;

        var overlap = Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX);
        return overlap >= Math.Min(a.MaxX - a.MinX, b.MaxX - b.MinX) * _grouping.MinimumOverlapFraction;
    }

    // Rows that interleave always belong to one label. Rows above or below it count as damage only if the group is
    // no taller than MaximumLineDistance: a taller one is a second label printed close to the first.
    private readonly bool IsSameLabel(in BarcodeGroup group, int firstRow, int lastRow)
    {
        if (group.FirstRow <= lastRow && group.LastRow >= firstRow)
            return true;

        var distance = group.FirstRow > lastRow ? group.FirstRow - lastRow : firstRow - group.LastRow;
        return distance <= _grouping.MaximumLineDistance &&
            group.LastRow - group.FirstRow < _grouping.MaximumLineDistance;
    }

    private void RegisterResult(int profile)
    {
        if (_remaining[profile] == int.MaxValue)
            return; // Unlimited profile.

        if (--_remaining[profile] > 0)
            return;

        // Stop decoding the profile: otherwise every later row still decodes it, opens groups that are
        // discarded at finalization, and can exhaust the group capacity for the profiles still running.
        TDecoder.CompleteProfile(ref _options, profile);

        for (var i = 0; i < _groups.Length; i++)
        {
            if (_groups[i].Count != 0 && _groups[i].ProfileId == profile)
                _groups[i].Count = 0;
        }

        for (var i = 0; i < _profileCount; i++)
        {
            if (_remaining[i] != 0)
                return; // Another profile may still produce results.
        }

        _complete = true;
    }
}
