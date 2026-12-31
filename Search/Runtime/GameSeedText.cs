using System.Numerics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Runtime;

// STS2 uses non-cryptographic xxHash64 for these short ASCII game seeds.
// In the 12..14 byte path a four-byte word and zero to two final characters
// determine the first eight bytes uniquely. Test their alphabet before allocating.
internal static class GameSeedText
{
    private const string Letters = ProfileSeedRules.Alphabet;
    private const ulong P1 = 11400714785074694791UL, P2 = 14029467366897019727UL,
        P3 = 1609587929392839161UL, P4 = 9650029242287828579UL, P5 = 2870177450012600261UL;
    private static readonly ulong I1 = Reciprocal(P1), I2 = Reciprocal(P2), I3 = Reciprocal(P3);
    private static readonly bool[] Allowed = Enumerable.Range(0, 256).Select(i => Letters.Contains((char)i)).ToArray();

    private static ulong Reciprocal(ulong n)
    {
        ulong v = n;
        for (int i = 0; i < 6; i++) v = unchecked(v * (2 - n * v));
        return v;
    }

    internal static bool IsBlocked(string text) => GeneratedSeedWordFilter.IsBlocked(text);

    internal static bool Natural(string text) => text.Length == 12 &&
        ProfileSeedRules.TryCanonicalize(text, 12, out var canonical, out _) && canonical == text &&
        !IsBlocked(text);

    internal static string? Find(ulong root, SearchSeedRange range, CancellationToken token,
        bool showBlockedSeeds = false, bool includeBlockedFallback = false)
    {
        unchecked
        {
            ulong h = (root ^ (root >> 32)) * I3;
            h = (h ^ (h >> 29) ^ (h >> 58)) * I2;
            h ^= h >> 33;
            // A blocked spelling is only a fallback after exhausting the natural aliases.
            string? blocked = null;
            Span<char> chars = stackalloc char[14];
            for (int length = 12; length <= (range == SearchSeedRange.Natural ? 12 : 14); length++)
            {
                int count = length == 12 ? 1 : length == 13 ? 34 : 34 * 34;
                for (int extra = 0; extra < count; extra++)
                {
                    ulong state = h;
                    int digits = extra;
                    for (int i = length - 1; i >= 12; i--)
                    {
                        chars[i] = Letters[digits % 34];
                        digits /= 34;
                        state = BitOperations.RotateRight(state * I1, 11) ^ (chars[i] * P5);
                    }
                    state = BitOperations.RotateRight((state - P3) * I2, 23);
                    foreach (ulong d in Letters)
                    {
                        token.ThrowIfCancellationRequested();
                        foreach (ulong c in Letters)
                        foreach (ulong b in Letters)
                        foreach (ulong a in Letters)
                        {
                            ulong tail = (d << 24) | (c << 16) | (b << 8) | a;
                            ulong lane = BitOperations.RotateRight(((state ^ tail * P1) - P4) * I1, 27) ^ (P5 + (ulong)length);
                            ulong word = BitOperations.RotateRight(lane * I1, 31) * I2;
                            int i = 0;
                            for (; i < 8 && Allowed[(byte)word]; i++, word >>= 8) chars[i] = (char)(byte)word;
                            if (i != 8) continue;
                            chars[8] = (char)a; chars[9] = (char)b; chars[10] = (char)c; chars[11] = (char)d;
                            string text = new(chars[..length]);
                            if (length != 12 || range == SearchSeedRange.Extended && showBlockedSeeds || !IsBlocked(text)) return text;
                            if (range == SearchSeedRange.Natural && includeBlockedFallback) blocked ??= text;
                        }
                    }
                }
            }
            return blocked;
        }
    }
}
