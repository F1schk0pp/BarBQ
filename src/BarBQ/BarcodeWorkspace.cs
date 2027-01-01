using System.Buffers;

namespace BarBQ;

internal sealed class BarcodeWorkspace : IDisposable
{
    private int[]? _runs;
    private int[]? _profileRemaining;
    private char[]? _candidateText;
    private char[]? _resultText;
    private BarcodeGroup[]? _groups;
    private int _disposed;

    public int GroupCapacity { get; private init; }
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;
    public int[] Runs => _runs!;
    public int[] ProfileRemaining => _profileRemaining!;
    public char[] CandidateText => _candidateText!;
    public char[] ResultText => _resultText!;
    public BarcodeGroup[] Groups => _groups!;

    private BarcodeWorkspace()
    {
    }

    public static BarcodeWorkspace Rent(int width, int groupCapacity, int profileCount)
    {
        var workspace = new BarcodeWorkspace { GroupCapacity = groupCapacity };
        try
        {
            workspace._runs = ArrayPool<int>.Shared.Rent(checked(width + 2));
            workspace._profileRemaining = ArrayPool<int>.Shared.Rent(profileCount);
            workspace._candidateText = ArrayPool<char>.Shared.Rent(BarcodeLimits.MaxTextLength);
            workspace._resultText = ArrayPool<char>.Shared.Rent(BarcodeLimits.MaxTextLength);
            workspace._groups = ArrayPool<BarcodeGroup>.Shared.Rent(groupCapacity);
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        int[]? runs = _runs, remaining = _profileRemaining;
        char[]? candidate = _candidateText, result = _resultText;
        var groups = _groups;
        _runs = null;
        _profileRemaining = null;
        _candidateText = null;
        _resultText = null;
        _groups = null;
        if (runs is not null)
            ArrayPool<int>.Shared.Return(runs);
        if (remaining is not null)
            ArrayPool<int>.Shared.Return(remaining);
        if (candidate is not null)
            ArrayPool<char>.Shared.Return(candidate, true);
        if (result is not null)
            ArrayPool<char>.Shared.Return(result, true);
        if (groups is not null)
            ArrayPool<BarcodeGroup>.Shared.Return(groups, true);
    }
}
