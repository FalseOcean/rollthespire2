using System.Runtime.CompilerServices;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// One ordinary three-card group, exact disjoint pools, no missing draw.
// Other openings (notably extra groups and extra Powers) use the full replay.
internal sealed class CombatRewardCpuWindow
{
    private readonly record struct Need(ulong Common, ulong Uncommon, ulong Rare, int Kind);
    private readonly Need[] _cards;
    private readonly int _ascension, _horizon, _common, _uncommon, _rare;
    private readonly bool _anyBattle;
    private readonly Beta110FastPotionPool? _potions;
    private readonly int[]? _slots;
    private readonly int _missing, _specific, _anyDrop, _noDrop;
    internal string Revision => _slots is null ? ".TrackedCardRanks.20261222.v1" : ".PotionSlots.20261222.v2";

    private CombatRewardCpuWindow(Beta110FastCardPool pool, int ascension, Need[] cards, bool anyBattle)
    {
        _cards = cards; _horizon = cards.Length; _anyBattle = anyBattle; _ascension = ascension;
        _common = pool.Common.Length; _uncommon = pool.Uncommon.Length; _rare = pool.Rare.Length;
    }

    private CombatRewardCpuWindow(Beta110FastPotionPool pool, int[] slots, int horizon, int missing,
        int specific, int anyDrop, int noDrop)
    {
        _cards = []; _potions = pool; _slots = slots; _horizon = horizon; _missing = missing;
        _specific = specific; _anyDrop = anyDrop; _noDrop = noDrop;
    }

    internal static CombatRewardCpuWindow? TryPrepare(Beta110CombatRewardFastPlan p, Beta110FastEffectCatalog c, int ascension)
    {
        if (!p.Enabled || !p.CardPoolAuthorityExact || !p.PotionPoolAuthorityExact || p.MaximumBattleOrdinal is < 1 or > 6 ||
            p.CollectionFilterRequested && !p.CollectionFilterCovered || p.CardAssignmentTargets.Length != 0 ||
            p.Predicates.Any(r => r.HasGoldPredicate)) return null;
        var pool = c.CombatRewardCardPool;
        var potions = c.CombatRewardPotionPool;
        bool Valid(ushort id) => id != Beta110FastDenseId.Invalid && id < c.DenseKeys.Length && c.DenseKeys[id].IsValid;
        if (pool.Common.Length is < 3 or > 64 || pool.Uncommon.Length is < 3 or > 64 || pool.Rare.Length is < 3 or > 64 ||
            !potions.HasEveryRarity || !potions.Common.Concat(potions.Uncommon).Concat(potions.Rare).All(Valid)) return null;
        var distinct = new HashSet<ushort>();
        foreach (ushort card in pool.Common.Concat(pool.Uncommon).Concat(pool.Rare))
            if (!Valid(card) || !distinct.Add(card)) return null;
        if (p.PotionAssignmentTargets.Length is > 0 and <= 6)
        {
            int n = p.PotionAssignmentTargets.Length;
            if (n != p.PredicateCount || n != p.PotionAssignmentRequirements.Length ||
                p.PotionAssignmentWindow < n || p.PotionAssignmentWindow != p.MaximumBattleOrdinal ||
                p.Predicates.Any(r => !r.IsAnyBattle || r.HasCardPredicate || r.PotionBan.Length > 0 ||
                    r.AnyBattleWindow > 0 && r.AnyBattleWindow != p.PotionAssignmentWindow)) return null;
            int[] slots = new int[c.DenseKeys.Length];
            int specific = 0, any = 0, none = 0;
            for (int j = 0; j < n; j++)
            {
                switch ((CombatPotionSlotRequirement)p.PotionAssignmentRequirements[j])
                {
                    case CombatPotionSlotRequirement.NoDrop: none++; break;
                    case CombatPotionSlotRequirement.DropAny: any++; break;
                    case CombatPotionSlotRequirement.DropSpecific when Valid(p.PotionAssignmentTargets[j]):
                        slots[p.PotionAssignmentTargets[j]] |= 1 << j; specific |= 1 << j; break;
                    default: return null;
                }
            }
            return new(potions, slots, p.MaximumBattleOrdinal, n, specific, any, none);
        }
        if (p.Predicates.Any(r => r.HasPotionDropPredicate || r.HasPotionIdentityPredicate)) return null;
        bool anyBattle = p.Predicates.Length == 1 && p.Predicates[0].IsAnyBattle;
        var needs = new Need[p.MaximumBattleOrdinal];
        foreach (var row in p.Predicates)
        {
            if (row.IsAnyBattle != anyBattle || row.AnyBattleWindow != 0 || row.CardAll.Length > 1 ||
                (row.CardAny.Length > 0 ? 1 : 0) + row.CardAll.Length + (row.CardBan.Length > 0 ? 1 : 0) != 1) return null;
            var ids = row.CardAny.Concat(row.CardAll).Concat(row.CardBan).ToHashSet();
            if (!ids.All(Valid)) return null;
            ulong Mask(ushort[] lane)
            {
                ulong bits = 0;
                for (int j = 0; j < lane.Length; j++)
                    if (ids.Contains(lane[j])) bits |= 1UL << j;
                return bits;
            }
            var need = new Need(Mask(pool.Common), Mask(pool.Uncommon), Mask(pool.Rare), row.CardBan.Length > 0 ? -1 : 1);
            if (anyBattle) Array.Fill(needs, need);
            else if (row.BattleOrdinal <= needs.Length && needs[row.BattleOrdinal - 1].Kind == 0) needs[row.BattleOrdinal - 1] = need;
            else return null;
        }
        return new(pool, ascension, needs, anyBattle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool MatchesInitial(ulong seed) => _slots is null
        ? Cards(new(seed), PotionDropRules.InitialChance, CardRarityRules.InitialOffset, false)
        : Potions(new(seed), PotionDropRules.InitialChance, false);

    internal bool Matches(in Beta110OpeningRewardState opening)
    {
        bool forced = (opening.InfluenceFlags & Beta110CombatRewardInfluenceFlags.ForcePotionReward) != 0;
        return _slots is null ? Cards(opening.Rewards, opening.PotionOdds, opening.CardRarityOffset, forced) :
            Potions(opening.Rewards, opening.PotionOdds, forced);
    }

    // A specific potion can only fill its own slot or a generic drop slot.
    // Swap an earlier matching generic assignment with any later specific one:
    // therefore a specific slot can always be served first. Duplicate slots
    // consume separate battles. No-drop battles are in a disjoint class.
    private bool Potions(Beta110FastRng rng, float odds, bool forced)
    {
        int missing = _missing, specific = _specific, any = _anyDrop, none = _noDrop;
        for (int left = _horizon - 1; left >= 0; left--)
        {
            bool dropped = forced || PotionDropRules.Drops(rng.NextFloat(), odds);
            // With no spare battle, a drop cannot satisfy a no-drop
            // requirement, nor can a no-drop fill any specific potion slot.
            if (missing > left && (dropped ? none == missing : none == 0)) return false;
            if (!forced) odds = PotionDropRules.Advance(odds, dropped);
            if (dropped)
            {
                _ = rng.NextUnit53(); // gold
                var pool = PotionRarityRules.Evaluate(rng.NextFloat()) switch
                {
                    EffectPotionRarity.Rare => _potions!.Rare,
                    EffectPotionRarity.Uncommon => _potions!.Uncommon,
                    _ => _potions!.Common
                };
                int hit = _slots![pool[rng.NextInt(pool.Length)]] & specific;
                if (hit != 0) { specific ^= hit & -hit; missing--; }
                else if (any > 0) { any--; missing--; }
            }
            else
            {
                if (none > 0) { none--; missing--; }
                _ = rng.NextUnit53(); // gold
            }
            if (missing == 0) return true;
            if (missing > left) return false;
            // Each ordinary card always consumes rarity, identity, upgrade.
            for (int i = 0; i < 9; i++) _ = rng.NextUnit53();
        }
        return false;
    }

    // A disjoint lane has no fallback even after the two prior selections.
    // Remove the selected rank from its target bits, preserving order. No
    // identity or position expansion is needed for an unobserved lane.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Draw(ref Beta110FastRng rng, ref ulong wanted, ref int count)
    {
        if (wanted == 0) { _ = rng.NextUnit53(); return false; }
        ulong picked = 1UL << rng.NextInt(count--);
        bool found = (wanted & picked) != 0;
        ulong below = picked - 1;
        wanted = (wanted & below) | ((wanted >> 1) & ~below);
        return found;
    }

    private bool Cards(Beta110FastRng rng, float odds, float offset, bool forced)
    {
        for (int battle = 0; battle < _horizon; battle++)
        {
            bool dropped = forced || PotionDropRules.Drops(rng.NextFloat(), odds);
            if (!forced) odds = PotionDropRules.Advance(odds, dropped);
            _ = rng.NextUnit53(); // gold
            if (dropped) { _ = rng.NextUnit53(); _ = rng.NextUnit53(); }
            var need = _cards[battle];
            ulong common = need.Common, uncommon = need.Uncommon, rare = need.Rare;
            int c = _common, u = _uncommon, r = _rare;
            bool found = false;
            for (int j = 0; j < 3; j++)
            {
                var rolled = CardRarityRules.EvaluateWithOffset(rng.NextFloat(), CardBaseOddsType.Regular, _ascension, offset).Rarity;
                offset = CardRarityRules.AdvanceOffset(offset, rolled, _ascension);
                found |= rolled switch
                {
                    EffectCardRarity.Rare => Draw(ref rng, ref rare, ref r),
                    EffectCardRarity.Uncommon => Draw(ref rng, ref uncommon, ref u),
                    _ => Draw(ref rng, ref common, ref c)
                };
                _ = rng.NextUnit53(); // upgrade
            }
            bool pass = need.Kind == 0 || found == (need.Kind > 0);
            if (_anyBattle ? pass : !pass) return pass;
        }
        return !_anyBattle;
    }
}
