using System.Collections.Immutable;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using static RolltheSpire2.Core.Events.CrystalSphereSeedSearch;

namespace RolltheSpire2.Search.FamilyExecution;

// An envelope of the same menu offsets that the full board solver
// tests in AllPossible. An offer somewhere in the envelope is never
// proof that one legal reveal order can actually earn the card(s).
internal sealed class CrystalCardWindow(ulong seedOffset, int skip, int length, CrystalCardWindow.Target[] goals)
{
    private static readonly PredictorCrystalItemKind[]? Placement = PredictorCrystalBoard.ProveSinglePass();
    internal readonly record struct Target(int Pool, int Index)
    {
        internal bool Appears(ReadOnlySpan<ulong> words)
        {
            // Menu draws are interleaved with upgrade rolls. Each earlier
            // selection removes one entry from the ordered rarity pool.
            for (int i = 0; i <= words.Length - 6; i++)
            {
                int rank = Index;
                int a = Beta110FastRng.Rank(words[i], Pool);
                if (a == rank) return true;
                if (a < rank) rank--;
                int b = Beta110FastRng.Rank(words[i + 2], Pool - 1);
                if (b == rank) return true;
                if (b < rank) rank--;
                if (Beta110FastRng.Rank(words[i + 4], Pool - 2) == rank) return true;
            }
            return false;
        }
    }

    internal static CrystalCardWindow? Prepare(SearchModel model)
    {
        var a = model.Authority;
        const EventResultConditionKind kind = EventResultConditionKind.CrystalSphereRewards;
        if (!EventOpportunitySemantics.SupportsProfile(kind, model.ProfileId, a.VersionResolution.SemanticProfileId) ||
            a.PlayerSlotIndex < 0 || a.PlayerSlotIndex >= a.PlayersCount) return null;
        foreach (var branch in model.Evaluation.EventResultConditions
            .Where(c => c.Kind == kind && c.IsValid && c.CrystalTargetCards is { Count: > 0 })
            .GroupBy(CrystalSphereSearchSemantics.BranchKey))
        {
            var pool = CrystalSphereSearchSemantics.Pool(a.EffectAuthority, a.PlayersCount, branch.Key.Relics, a.Character.CharacterKey);
            if (pool is null) continue;
            var cards = branch.SelectMany(c => c.CrystalTargetCards!).Distinct().ToImmutableArray();
            if (CrystalSphereSeedCardTargets.Create(pool, cards) is not { } targets) continue;
            return Compile(targets, a.PlayerSlotIndex, branch.Key.Relics.HasFlag(CrystalSphereSearchRelics.Driftwood));
        }
        return null;
    }

    internal static CrystalCardWindow? Compile(CrystalSphereSeedCardTargets targets, int slot, bool driftwood)
    {
        if (Placement is not { } items) return null;
        var goals = new List<Target>();
        Add(targets.UncommonPool, targets.Uncommon);
        Add(targets.RarePool, targets.Rare);
        if (goals.Count == 0) return null;
        int calls = items.Sum(item => MaximumCalls(item, driftwood));
        if (calls is < 6 or > 64) return null;
        // One price draw, then one NextItem per successful placement.
        return new(Beta109WorldRng.DeriveEventLocalSeed(0, slot, false, "CRYSTAL_SPHERE"),
            1 + items.Length, calls, goals.OrderByDescending(g => g.Pool).ToArray());

        void Add(ImmutableArray<ModelKey> pool, ImmutableArray<ModelKey> requested)
        {
            foreach (var key in requested) goals.Add(new(pool.Length, pool.IndexOf(key)));
        }
    }

    internal bool MayMatch(ulong root)
    {
        var rng = new Beta110FastRng(unchecked(root + seedOffset));
        for (int i = 0; i < skip; i++) rng.NextUnit53();
        Span<ulong> words = stackalloc ulong[length];
        for (int i = 0; i < words.Length; i++) words[i] = rng.NextUnit53();
        foreach (var target in goals)
            if (!target.Appears(words)) return false;
        return true;
    }

    internal double Survival => goals.Aggregate(1d, (p, g) => p * (1 - Math.Pow(1 - 3d / g.Pool, length - 5)));
    internal double Work => 3 * (skip + length) + 5 * (length - 5) * goals.Length;
}
