using System.Numerics;
using RolltheSpire2.Core.Events;

namespace RolltheSpire2.Search.Selectivity;

// Only the pool size and the zero-based position survive projection from live card identities.
internal readonly record struct CrystalOddsCard(int Size, int Position)
{
    internal bool Named => Size != 0;
    internal double Rank => (double)Position / (Size - 1);
}

internal readonly record struct CrystalOddsBranch(int Moves, bool Driftwood, CrystalSphereSeedCards Groups,
    int RelicTier, CrystalOddsCard Uncommon, CrystalOddsCard Rare)
{
    // With the same reward tape, extra flips can always be spent on empty squares without changing the settlement. Driftwood rerolls are optional.
    internal bool Implies(CrystalOddsBranch other) =>
        Moves <= other.Moves && (!Driftwood || other.Driftwood || (!other.Uncommon.Named && !other.Rare.Named)) &&
        (other.RelicTier == 0 || RelicTier == other.RelicTier) && (Groups & other.Groups) == other.Groups &&
        (!other.Uncommon.Named || Uncommon == other.Uncommon) && (!other.Rare.Named || Rare == other.Rare);
}

internal static partial class CrystalSphereOddsModel
{
    // The first possible menu has exact chance 3/N. Rank and the dispersion of the number
    // of extra opportunities approximate the overlap among menus reached by different orders.
    private readonly record struct MenuCurve(double Extra, double Center, double Curvature, double Tilt,
        double Dispersion, double SmallPool)
    {
        internal double Chance(CrystalOddsCard card)
        {
            double rank = card.Rank, middle = 4 * rank * (1 - rank);
            double extra = Math.Max(0.02, (Extra + Center * middle + Curvature * middle * middle +
                Tilt * (rank - 0.5)) * (1 + SmallPool / card.Size));
            double draw = 3d / card.Size;
            return 1 - (1 - draw) * Math.Exp(-Dispersion * double.LogP1(draw * extra / Dispersion));
        }
    }

    private readonly record struct PairCurve(double Base, double Rank, double Sum, double Difference, double Power,
        double Free, double Shared, double Balance, double Saturation, double SharedPower);

    private readonly record struct Regime(double Empty, double One, double Both,
        MenuCurve SingleMenu, MenuCurve BothMenus, PairCurve Pair);

    internal static double Estimate(CrystalOddsBranch branch)
    {
        bool common = branch.Groups.HasFlag(CrystalSphereSeedCards.Common);
        int index = (branch.Driftwood ? 2 : 0) + (common ? 1 : 0);
        var regime = Regimes[branch.Moves == 3 ? index : 4 + 4 * index + branch.RelicTier];
        int groups = BitOperations.PopCount((uint)(branch.Groups & (CrystalSphereSeedCards.Uncommon | CrystalSphereSeedCards.Rare)));
        double geometry = groups switch { 0 => regime.Empty, 1 => regime.One, _ => regime.Both };
        var u = branch.Uncommon;
        var r = branch.Rare;
        if (!u.Named && !r.Named) return geometry;
        var curve = groups == 2 ? regime.BothMenus : regime.SingleMenu;
        if (!u.Named || !r.Named) return geometry * curve.Chance(u.Named ? u : r);

        double s = curve.Chance(u), t = curve.Chance(r);
        var pair = regime.Pair;
        double tail = (1 - s) * (1 - t);
        double middle = 2 * (u.Rank * (1 - u.Rank) + r.Rank * (1 - r.Rank));
        var (free, shared) = DrawOverlap(u, r);
        double sizeBalance = (double)Math.Min(u.Size, r.Size) / Math.Max(u.Size, r.Size);
        double route = pair.Base + pair.Rank * middle + pair.Sum * (s + t) + pair.Difference * Math.Abs(s - t);
        double collision = pair.Free * free + (pair.Shared + pair.Balance * sizeBalance + pair.Saturation * (s + t)) * shared;
        double compatible = Math.Exp(-route * Math.Pow(tail, pair.Power) - collision * Math.Pow(tail, pair.SharedPower));
        return geometry * Math.Min(Math.Min(s, t), s * t * compatible);
    }

    // One reward word can select the target from both ordered pools. Before draw 1, 2 or 3
    // the number of removed cards preceding it is hypergeometric. The two overlaps model
    // different starting offsets and aligned draws on the shared reward stream.
    private readonly record struct Interval(double Low, double High, double Mass);

    private static (double Free, double Shared) DrawOverlap(CrystalOddsCard u, CrystalOddsCard r)
    {
        Span<Interval> us = stackalloc Interval[6], rs = stackalloc Interval[6];
        FillIntervals(u, us);
        FillIntervals(r, rs);
        double free = 0, shared = 0;
        for (int i = 0; i < us.Length; i++)
            for (int j = 0; j < rs.Length; j++)
                free += CommonWidth(us[i].Low, us[i].High, rs[j].Low, rs[j].High) * us[i].Mass * rs[j].Mass;
        int start = 0;
        for (int removed = 0; removed <= 2; removed++)
        {
            double uLow = 0;
            for (int i = start; i <= start + removed; i++)
            {
                double rLow = 0;
                for (int j = start; j <= start + removed; j++)
                {
                    shared += CommonWidth(uLow, uLow + us[i].Mass, rLow, rLow + rs[j].Mass)
                        * CommonWidth(us[i].Low, us[i].High, rs[j].Low, rs[j].High);
                    rLow += rs[j].Mass;
                }
                uLow += us[i].Mass;
            }
            start += removed + 1;
        }
        int scale = Math.Max(u.Size, r.Size);
        return (free * scale / 9, shared * scale / 3);
    }

    private static double CommonWidth(double lo, double hi, double otherLo, double otherHi) =>
        Math.Max(0, Math.Min(hi, otherHi) - Math.Max(lo, otherLo));

    private static void FillIntervals(CrystalOddsCard card, Span<Interval> output)
    {
        int i = 0;
        for (int removed = 0; removed <= 2; removed++)
            for (int before = 0; before <= removed; before++)
            {
                double mass = Choose(card.Position, before) * Choose(card.Size - 1 - card.Position, removed - before)
                    / Choose(card.Size - 1, removed);
                double size = card.Size - removed;
                output[i++] = new((card.Position - before) / size, (card.Position - before + 1) / size, mass);
            }
    }

    private static double Choose(int n, int k) => k switch { 0 => 1, 1 => n, _ => n * (n - 1d) / 2 };
}
