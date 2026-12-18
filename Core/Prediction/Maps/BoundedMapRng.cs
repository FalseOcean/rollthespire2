using System.Numerics;
using RolltheSpire2.Core.Rng;

namespace RolltheSpire2.Core.Prediction.Maps;

// Value-type physical RNG; initialization reuses the canonical SplitMix primitive.
// Differential checks compare all four words with the frozen oracle's consumed stream.
internal struct BoundedMapRng
{
    private ulong _s0, _s1, _s2, _s3;
    internal int Calls { get; private set; }
    internal readonly (ulong S0, ulong S1, ulong S2, ulong S3) State => (_s0, _s1, _s2, _s3);
    internal BoundedMapRng(ulong seed)
    {
        _s0 = SplitMix64.Next(ref seed); _s1 = SplitMix64.Next(ref seed);
        _s2 = SplitMix64.Next(ref seed); _s3 = SplitMix64.Next(ref seed); Calls = 0;
    }
    internal (int First, int Second) Directions(bool usesChildShuffle)
    {
        int last, middle;
        if (usesChildShuffle)
        {
            // A three-element Fisher-Yates consumes two outputs. Xoshiro**
            // reads s1 and then s1 ^ s0 ^ s2. No fourth SplitMix word or
            // persistent child state is needed. The parent advances once.
            ulong seed = NextUInt64();
            ulong a = SplitMix64.Next(ref seed), b = SplitMix64.Next(ref seed), c = SplitMix64.Next(ref seed);
            last = (int)((Output(b) >> 11) * 1.1102230246251565E-16 * 3);
            middle = (int)(Output(a ^ b ^ c) >> 63);
        }
        else
        {
            last = Int(3);
            middle = (int)(NextUInt64() >> 63);
        }
        int left = last == 0 ? 1 : -1;
        int right = last == 1 ? 1 : 0;
        return middle == 0 ? (right, left) : (left, right);
    }

    private static ulong Output(ulong word) => unchecked(BitOperations.RotateLeft(word * 5, 7) * 9);
    private ulong NextUInt64()
    {
        unchecked
        {
            Calls++;
            ulong result = Output(_s1);
            ulong t = _s1 << 17;
            _s2 ^= _s0; _s3 ^= _s1; _s1 ^= _s2; _s0 ^= _s3; _s2 ^= t;
            _s3 = BitOperations.RotateLeft(_s3, 45);
            return result;
        }
    }
    internal double Double() => (NextUInt64() >> 11) * 1.1102230246251565E-16;
    internal void Shuffle<T>(Span<T> values, bool usesChildShuffle)
    {
        if (usesChildShuffle)
        {
            var child = new BoundedMapRng(NextUInt64());
            child.ShuffleInPlace(values);
            return;
        }
        ShuffleInPlace(values);
    }

    private void ShuffleInPlace<T>(Span<T> values)
    {
        for (int i = values.Length - 1; i > 0; i--)
        {
            int j = Int(i + 1);
            (values[i], values[j]) = (values[j], values[i]);
        }
    }
    internal int Int(int upper) => (int)(Double() * upper);
    internal int Gaussian(int mean, int min, int max)
    {
        int result;
        do
        {
            double a = 1 - Double(), b = 1 - Double();
            result = (int)Math.Round(mean + Math.Sqrt(-2 * Math.Log(a)) * Math.Sin(Math.PI * 2 * b));
        } while (result < min || result > max);
        return result;
    }
}
