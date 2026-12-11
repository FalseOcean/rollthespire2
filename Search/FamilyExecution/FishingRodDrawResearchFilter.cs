using System.Numerics;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class FishingRodDrawResearchFilter
{
    internal static FilterBodyDescription Prepare(SearchModel model, FilterExecutionPreferences preferences)
    {
        const string id = FishingRodDrawResearch.Id;
        const string revision = id + ".Cpu.PreparedDraws.v3";
        const int capacity = 65536;
        var rows = model.CompiledSearch.NormalizedQuery.FishingRodDrawRequirements ?? FishingRodDrawResearch.DefaultRequirements;
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        var preparation = new PreparedFilter(id)
        {
            Survival = FamilySurvivalProjection.Resolved(id, Math.Max(double.Epsilon, FishingRodDrawResearch.LastSlotProbability(rows)),
                "FishingRod.NormalizedLastSlotIntervals;DistinctDrawWordsAssumedIndependent")
        };
        return new(preparation, revision, model.ProfileId)
        {
            InputIdentity = model.SnapshotFingerprint,
            WindowCapacity = capacity,
            CpuChunkCapacity = CpuFilterExecution.Capacity,
            CpuWorkers = workers,
            PerformanceProjection = compact => CpuFilterExecution.Describe(id, revision,
                workers, capacity, numericalRoots: true, packedRoots: false, compact: compact),
            CreateExecution = (body, _) => new CpuFilterExecution(body, Beta111Profile.Instance,
                CompileDraws(rows), numericalRoots: true)
        };
    }

    internal static Func<ulong, bool> CompileDraws(IReadOnlyList<FishingRodDrawRequirement> rows)
    {
        var observations = rows.Where(row => row.PoolSize > 1).ToArray();
        if (observations.Length == 0) return _ => true;
        ulong salt = Beta111Profile.Instance.DeriveNamedStreamSeed(0, FishingRodDrawResearch.Stream);
        var early = observations.TakeWhile(row => row.DrawOrdinal <= FishingRodDrawAdvance.StepLimit).ToArray();
        bool MatchesEarly(ulong root)
        {
            var rng = new Beta110FastRng(unchecked(root + salt));
            int consumed = 0;
            foreach (var row in early)
            {
                for (; consumed < row.DrawOrdinal - 1; consumed++) _ = rng.NextUnit53();
                if (rng.NextInt(row.PoolSize) != row.PoolSize - 1) return false;
                consumed = row.DrawOrdinal;
            }
            return true;
        }
        if (early.Length == observations.Length) return MatchesEarly;

        // Positions are absolute. After the cheap prefix, project just one
        // output word at the most selective far draw. Other positions keep
        // their original absolute ordinals and can still be tested on survivors.
        var target = observations.Skip(early.Length).MaxBy(row => row.PoolSize)!;
        var remaining = observations.Skip(early.Length).Where(row => row != target).ToArray();
        var words = FishingRodDrawAdvance.CompileOutputWord(target.DrawOrdinal - 1);
        return root =>
        {
            if (early.Length > 0 && !MatchesEarly(root)) return false;
            ulong seed = unchecked(root + salt);
            ulong word = 0;
            for (int lane = 0; lane < 4; lane++)
            {
                ulong part = SplitMix64.Next(ref seed);
                for (int b = 0; b < 8; b++, part >>= 8)
                    word ^= words[(lane * 8 + b) * 256 + (byte)part];
            }
            ulong output = unchecked(BitOperations.RotateLeft(word * 5, 7) * 9);
            int slot = (int)((output >> 11) * (1d / (1UL << 53)) * target.PoolSize);
            return slot == target.PoolSize - 1 && (remaining.Length == 0 || FishingRodDrawResearch.Matches(root, remaining));
        };
    }
}
