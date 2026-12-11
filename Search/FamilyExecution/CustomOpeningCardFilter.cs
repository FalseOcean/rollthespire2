using System.Globalization;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed class CustomOpeningCardFilter
{
    internal const string Id = "CustomOpeningCards";
    internal static string Domain(string? source) => Id + "." + (source ?? "CombinedSources");
    private const int Capacity = 1 << 20;
    private readonly List<uint> _targets = [], _uniformPool = [];
    private readonly List<(RuntimeContextAuthoritySnapshot Authority, SearchQuery Query)> _seats = [];
    private readonly StringBuilder _program = new();
    private int _maxTargets = 1;
    private double _estimatedNs;
    private double _survival = 1;

    internal static FilterBodyDescription? Prepare(SearchModel model, FilterExecutionPreferences preferences)
    {
        var compiled = model.CompiledSearch;
        var config = compiled.Context.AppliedCustomRun!;
        var players = compiled.Context.Party?.Players ?? [model.Authority];
        if (CustomOpeningSearch.HasNeow(players) != true) return null;
        var filter = new CustomOpeningCardFilter();
        try
        {
            if (compiled.Context.Party == null)
                filter.AddSeat(model.Authority, compiled.NormalizedQuery, config);
            else
                foreach (var seat in compiled.NormalizedQuery.Players)
                    filter.AddSeat(players[seat.Slot], seat.Conditions, config);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            FamilyAuxiliaryEvidence.Report(error, Id, "OpeningCardPreparation", model.SnapshotFingerprint);
            return null;
        }
        if (filter._seats.Count == 0) return null;
        var profile = RuntimeProfileRegistry.Select(model.Detection);
        bool Reference(ulong root) => filter._seats.All(s => CustomOpeningSearch.ForSeat(s.Authority,
            s.Query, config, TrustedRootHashInput.RootOnly(root), true, default).Disposition == SearchDisposition.Match);
        var preparation = new PreparedFilter(Id)
        {
            Obligations = filter._seats.SelectMany(s => s.Query.CustomOpeningCardGoals!
                .Select(g => new FilterObligation(Domain(g.Source), s.Authority.PlayerSlotIndex))).Distinct().ToArray(),
            Survival = FamilySurvivalProjection.Resolved(Id, filter._survival,
                "CustomOpening.MinimumNecessaryCardOrRarityMarginal;SeatAndActionProductApproximation")
        };
        uint[][] buffers = [filter._targets.ToArray(), filter._uniformPool.ToArray()];
        return new(preparation, Id + ".Gpu.Rewards.v1", profile.ProfileId)
        {
            UsesGpu = true, NumericRequirements = GpuNumericRequirements.Int64,
            PlayersCount = players.Count, CpuWorkers = preferences.WorkerCount, InputIdentity = model.SnapshotFingerprint,
            SupportsStandaloneLargeWindow = true, LargeWindowRole = GpuLargeWindowRole.Dense,
            Cost = new() { Quote = (_, geometry, _) => geometry.PrivateInput || geometry.PrivateOutput ? null :
                FamilyCoarsePricing.Gpu(Id, "OpeningDraws", filter._estimatedNs, Capacity, geometry,
                    "OrderedOpeningActions;Reference=OpeningGpuProbe.20261207") },
            CreateExecution = (body, _) => new GpuFilterExecution<PublicOrdinalGpuExecutor>(body,
                device => new(device, Id, buffers, filter.ShaderSource(), Capacity),
                (resource, input, token) => {
                    var output = resource.Execute(input, token, out var metrics);
                    return new(output, metrics.CanonicalMs, metrics.DispatchSyncMs, metrics.ReadbackMs, metrics.ReadbackBytes);
                }, resource => resource.Dispose(), Reference, profile, resource => (resource.Device, resource.SetupMs), 64)
        };
    }

    private void AddSeat(RuntimeContextAuthoritySnapshot authority, SearchQuery query, CustomRunSearchConfig config)
    {
        var goals = query.CustomOpeningCardGoals ?? [];
        var sources = goals.Where(g => g.Source != null).Select(g => g.Source!).ToHashSet();
        if (sources.Count == 0) return;
        var ids = config.Modifiers.Where(m => CustomRunPredicates.GivesCards(m.Id)).Select(m => m.Id).ToArray();
        if (ids.Distinct().Count() != ids.Length) return;
        int last = Array.FindLastIndex(ids, sources.Contains);
        var actions = CustomOpeningSearch.PrepareFilterPools(authority, config).Take(last + 1).ToArray();
        last = Array.FindLastIndex(actions, a => sources.Contains(a.Source));
        if (last < 0) return;
        var retained = new List<CustomOpeningCardGoal>();
        ulong stream = unchecked(NeowFamilyReplay.RewardsHash + (ulong)authority.PlayerSlotIndex);
        _program.AppendLine($"rng_initialize(root + make_u64(0x{(uint)stream:x8}u,0x{(uint)(stream >> 32):x8}u));");
        foreach (var (source, action, pool) in actions.Take(last + 1))
        {
            var local = goals.Where(g => g.Source == source).ToArray();
            if (local.Length == 0)
            {
                // Each offer spends one identity draw, plus one rarity draw for selection grids.
                int advance = action.Groups * action.Recipe.CardCount * (action.OffersSelection ? 2 : 1);
                _program.AppendLine($"for(int i=0;i<{advance};++i) next_u64();");
                _estimatedNs += .05 * advance;
                continue;
            }
            retained.AddRange(local);
            AddAction(authority.Ascension, action, pool, local, config.Has("HOARDER"));
        }
        _seats.Add((authority, SearchQuery.Empty with { CustomOpeningCardGoals = retained.ToArray() }));
    }

    private void AddAction(int ascension, OpeningCardAction action, NeowEffectCardSnapshot[] pool,
        CustomOpeningCardGoal[] goals, bool hoarder)
    {
        int copies = action.Copies * (hoarder ? 3 : 1);
        int Picks(int minimum) => minimum == 0 ? 0 : 1 + (minimum - 1) / copies;
        var required = goals.SelectMany(g => g.Cards.Select(c => (c.Card, c.Minimum, g.CandidatesOnly)))
            .GroupBy(row => row.Card).ToArray();
        // At most 30 different identities can appear in any one opening source.
        if (required.Length > action.Groups * action.Recipe.CardCount)
        {
            _survival = 0;
            _program.AppendLine("return false;");
            _estimatedNs += .2;
            return;
        }
        _maxTargets = Math.Max(_maxTargets, required.Length);
        int start = _targets.Count, poolStart = _uniformPool.Count;
        EffectCardRarity[] rarities = [EffectCardRarity.Common, EffectCardRarity.Uncommon, EffectCardRarity.Rare];
        var lanes = rarities.Select(r => pool.Where(c => c.Rarity == r).ToArray()).ToArray();
        var uniform = new uint[pool.Length];
        double actionSurvival = 1;
        long mandatoryPicks = 0, mandatoryRarePicks = 0;
        int draws = action.Recipe.CardCount;
        var odds = CardBaseOddsPolicyEvaluator.GetBaseOdds(CardBaseOddsType.Regular, ascension);
        bool hasFallback = lanes.Any(lane => lane.Length < draws);
        double rareBound = hasFallback ? 1 : Math.Clamp(odds.Rare + (action.Groups == 1 ? .4 : 0), 0, 1);
        for (int t = 0; t < required.Length; ++t)
        {
            var rows = required[t];
            int index = Array.FindIndex(pool, c => c.CardKey == rows.Key);
            int lane = index < 0 ? -1 : Array.IndexOf(rarities, pool[index].Rarity);
            int rank = lane < 0 ? -1 : Array.FindIndex(lanes[lane], c => c.CardKey == rows.Key);
            if (index >= 0) uniform[index] = (uint)t + 1;
            int shown = rows.Where(r => r.CandidatesOnly).Select(r => r.Minimum).DefaultIfEmpty().Max();
            int picked = Picks(rows.Where(r => !r.CandidatesOnly).Select(r => r.Minimum).DefaultIfEmpty().Max());
            mandatoryPicks += picked;
            if (lane == 2) mandatoryRarePicks += picked;
            _targets.AddRange([(uint)lane, (uint)rank, (uint)shown, (uint)picked]);
            // A grid cannot show the same identity twice in one round. Even
            // when rarity odds evolve, its marginal is bounded by the number
            // of draws from that lane divided by the lane size.
            double hit = index < 0 ? 0 : 1d / pool.Length;
            if (action.OffersSelection && lane >= 0)
            {
                double laneBound = lane == 2 ? rareBound : lane == 1 && !hasFallback ? odds.Uncommon : 1;
                hit = Math.Min(1, draws * laneBound / lanes[lane].Length);
            }
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups, hit, action.OffersSelection ? Math.Max(shown, picked) : picked));
        }
        int shownRare = goals.Where(g => g.CandidatesOnly).Select(g => g.MinimumRare).DefaultIfEmpty().Max();
        int pickedRare = Picks(goals.Where(g => !g.CandidatesOnly).Select(g => g.MinimumRare).DefaultIfEmpty().Max());
        if (action.OffersSelection)
        {
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups * draws, rareBound, Math.Max(shownRare, pickedRare)));
            _program.AppendLine(FormattableString.Invariant(
                $"if(!grid({start}u,{required.Length},{action.Groups},{action.Recipe.CardCount},uvec3({lanes[0].Length},{lanes[1].Length},{lanes[2].Length}),{shownRare}u,{pickedRare}u,{odds.Rare:R},{odds.Uncommon:R},{(ascension >= 7 ? .005f : .01f):R})) return false;"));
            _estimatedNs += action.Groups == 1 ? 3 : 3.2;
        }
        else
        {
            for (int i = 0; i < pool.Length; ++i)
                if (pool[i].Rarity == EffectCardRarity.Rare) uniform[i] |= 0x80000000u;
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups, lanes[2].Length / (double)pool.Length, pickedRare));
            _uniformPool.AddRange(uniform);
            _program.AppendLine($"if(!awards({start}u,{required.Length},{action.Groups},{poolStart}u,{pool.Length}u,{pickedRare}u)) return false;");
            _estimatedNs += .2 + .01 * action.Groups;
        }
        int availablePicks = action.Groups * Math.Max(1, action.Picks);
        long requiredPicks = mandatoryPicks + Math.Max(0, pickedRare - mandatoryRarePicks);
        _survival *= requiredPicks > availablePicks ? 0 : actionSurvival;
    }

    private static double AtLeast(int draws, double chance, int minimum)
    {
        if (minimum <= 0) return 1;
        if (minimum > draws) return 0;
        // Absorbing bin at the threshold avoids cancellation for rare targets.
        var mass = new double[minimum + 1];
        mass[0] = 1;
        for (int i = 0; i < draws; i++)
        {
            mass[minimum] += mass[minimum - 1] * chance;
            for (int hits = minimum - 1; hits > 0; hits--)
                mass[hits] = mass[hits] * (1 - chance) + mass[hits - 1] * chance;
            mass[0] *= 1 - chance;
        }
        return Math.Clamp(mass[minimum], 0, 1);
    }

    private string ShaderSource() => InitialRoomsGpuNumericalSource.Adapt(
        PublicOrdinalGpuExecutor.ShaderSource("CustomOpeningCards.glsl", countByWorkgroup: true)
            .Replace("__TARGET_CAPACITY__", _maxTargets.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("/*__OPENING_ACTIONS__*/", _program.ToString(), StringComparison.Ordinal));
}
