using System.Numerics;
using System.Runtime.CompilerServices;

namespace RolltheSpire2.Search.FamilyExecution;

// Among the first slack + 1 observations at least one must be a possible
// hit. Check only padded high words and leave all true or uncertain hits to
// the original matcher. This is the same state recurrence as CountPrefixShader.
internal sealed class CpuCountPrefix
{
    private readonly ulong _offset;
    private readonly uint _lower, _width, _lower2, _width2;
    private readonly int _draws;

    private CpuCountPrefix(ulong offset, uint[] words, int draws, double firstDensity)
    {
        _offset = offset;
        _lower = words[2];
        _width = words[3];
        if (words.Length == 6) { _lower2 = words[4]; _width2 = words[5]; }
        _draws = draws;
        // On a conditioned stream the first rank need not be a hit. The
        // overlap with the source is at most the whole accepted interval.
        // Use this only for pricing. Every word still runs the padded test.
        double width = Math.ScaleB((double)_width + _width2, -32);
        ReachBound = width / firstDensity + (draws - 1) * width;
    }

    // A CPU thread stops as soon as one high word is possible. A warp
    // pays for every live lane and benefits from a much stronger bound.
    // Compare the CPU's expected replay work at its own, earlier boundary.
    private double ReachBound { get; }
    internal double Cost => _draws + 12 * ReachBound;

    // The early loop uses just the high words, not full NextInt calls.
    // Replay of the original numerical test only follows a possible hit.
    internal double DenseNanoseconds(double original) => 7 + 1.1 * _draws + ReachBound * original;

    internal static CpuCountPrefix? TryCreate(TransformationCountPrefix? prefix, SearchCandidateSource source)
    {
        if (prefix is not { IntervalCount: 1 or 2, Skip: 0 }) return null;
        ulong offset = prefix.Words[0] | ((ulong)prefix.Words[1] << 32);
        int draws = prefix.Draws - prefix.Minimum + 1;
        var guard = new CpuCountPrefix(offset, prefix.Words, draws,
            source.ConditionsStream(offset) ? source.Density : 1);
        return guard.ReachBound <= .125 ? guard : null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Hit(ulong b, bool two)
    {
        uint hi = unchecked((uint)(b >> 32) * XoshiroDrawHighWord.Margin);
        return unchecked(hi - _lower) < _width || two && unchecked(hi - _lower2) < _width2;
    }

    // Bind once. A one-interval request keeps one comparison per word.
    internal Func<ulong, bool> Before(Func<ulong, bool> replay) => _width2 == 0
        ? root => MayMatch(root, false) && replay(root)
        : root => MayMatch(root, true) && replay(root);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool MayMatch(ulong root, bool two)
    {
        var (a, b, c, d) = new Beta110FastRng(unchecked(root + _offset)).CaptureCheckpoint();
        if (Hit(b, two)) return true;
        if (_draws == 1) return false;
        c ^= a ^ b;
        if (Hit(c, two)) return true;
        ulong f = a ^ d;
        for (int i = 2; i < _draws; i++)
        {
            ulong next = f ^ (b << 17);
            if (Hit(next, two)) return true;
            d = BitOperations.RotateLeft(d ^ b, 45);
            f ^= b ^ d;
            b = c;
            c = next;
        }
        return false;
    }
}
