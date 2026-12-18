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

internal sealed partial class CustomOpeningCardFilter
{
    internal const string Id = "CustomOpeningCards";
    internal static string Domain(string? source) => Id + "." + (source ?? "CombinedSources");
    private const int Capacity = 1 << 20;
    private readonly List<uint> _targets = [], _cardLookup = [];
    private sealed record Seat(RuntimeContextAuthoritySnapshot Authority, SearchQuery Query, ulong Stream, CpuAction[] Actions);
    private readonly List<Seat> _seats = [];
    private readonly StringBuilder _program = new();
    private int _maxTargets = 1;
    private bool _usesNewGpuCheck;
    private double _estimatedNs;
    private double _survival = 1;

    internal static FilterBodyDescription? Prepare(SearchModel model, FilterExecutionPreferences preferences, bool preferGpu)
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
                "CustomOpening.CardRarityMinimaAndDistinctPickSlots;SeatAndActionProductApproximation")
        };
        int workers = Math.Clamp(preferences.WorkerCount, 1, 32);
        const int cpuWindow = 65536;
        string cpuRevision = Id + ".Cpu.Rewards.v1";
        bool numericalRoots = profile.ProfileId == RuntimeProfileId.Beta111;
        var cpus = Enumerable.Range(1, workers).Select(n => new FilterBodyDescription(preparation, cpuRevision, profile.ProfileId)
        {
            CpuWorkers = n, WindowCapacity = cpuWindow, PlayersCount = players.Count,
            InputIdentity = model.SnapshotFingerprint, SmallTailCpuMatcher = filter.Matches,
            PerformanceProjection = compact => CpuFilterExecution.Describe(Id, cpuRevision, n, cpuWindow, numericalRoots, false, compact),
            Cost = new() { Quote = (_, geometry, _) => FamilyCoarsePricing.Cpu(Id, "OpeningDraws",
                filter._estimatedCpuNs, n, geometry, "VisibleRoot;OrderedRewardsAndDistinctRoundBudget;P1OpeningSearch.20261213") },
            CreateExecution = (body, _) => new CpuFilterExecution(body, profile, filter.Matches, numericalRoots)
        }).ToArray();
        if (!preferGpu) return cpus[^1] with { CpuAlternatives = cpus };
        uint[][] buffers = [filter._targets.ToArray(), filter._cardLookup.ToArray()];
        string gpuRevision = Id + (filter._usesNewGpuCheck ? ".Gpu.Rewards.v2" : ".Gpu.Rewards.v1") +
            PublicOrdinalGpuExecutor.MirrorRevision;
        return new(preparation, gpuRevision, profile.ProfileId)
        {
            UsesGpu = true, NumericRequirements = GpuNumericRequirements.Int64,
            PlayersCount = players.Count, CpuWorkers = preferences.WorkerCount, InputIdentity = model.SnapshotFingerprint,
            CpuAlternatives = cpus, SmallTailCpuMatcher = filter.Matches,
            SupportsStandaloneLargeWindow = true, LargeWindowRole = GpuLargeWindowRole.Dense,
            Cost = new() { Quote = (_, geometry, _) => geometry.PrivateInput || geometry.PrivateOutput ? null :
                FamilyCoarsePricing.Gpu(Id, "OpeningDraws", filter._estimatedNs, Capacity, geometry,
                    "OrderedOpeningActions;DraftRoundBudget;Reference=OpeningGpuProbe.20261207+OpeningSearch.20261213") },
            CreateExecution = (body, _) => new GpuFilterExecution<PublicOrdinalGpuExecutor>(body,
                device => new(device, Id, buffers, filter.ShaderSource(), Capacity, mirrorSmallOutputs: true),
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
        var cpuActions = new List<CpuAction>();
        _program.AppendLine($"rng_initialize(root + make_u64(0x{(uint)stream:x8}u,0x{(uint)(stream >> 32):x8}u));");
        foreach (var (source, action, pool) in actions.Take(last + 1))
        {
            var local = goals.Where(g => g.Source == source).ToArray();
            if (local.Length == 0)
            {
                // Each offer spends one identity draw, plus one rarity draw for selection grids.
                int advance = action.Groups * action.Recipe.CardCount * (action.OffersSelection ? 2 : 1);
                _program.AppendLine($"for(int i=0;i<{advance};++i) next_u64();");
                cpuActions.Add((ref Beta110FastRng rng) => Advance(ref rng, advance));
                _estimatedCpuNs += _survival * 1.5 * advance;
                _estimatedNs += WaveActive(_survival) * .05 * advance;
                continue;
            }
            retained.AddRange(local);
            cpuActions.Add(AddAction(authority.Ascension, action, pool, local, config.Has("HOARDER")));
        }
        _seats.Add(new(authority, SearchQuery.Empty with { CustomOpeningCardGoals = retained.ToArray() },
            stream, cpuActions.ToArray()));
    }

    private CpuAction AddAction(int ascension, OpeningCardAction action, NeowEffectCardSnapshot[] pool,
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
            return static (ref Beta110FastRng _) => false;
        }
        _maxTargets = Math.Max(_maxTargets, required.Length);
        int start = _targets.Count, poolStart = _cardLookup.Count;
        EffectCardRarity[] rarities = [EffectCardRarity.Common, EffectCardRarity.Uncommon, EffectCardRarity.Rare];
        var lanes = rarities.Select(r => pool.Where(c => c.Rarity == r).ToArray()).ToArray();
        var uniform = new uint[pool.Length];
        var targets = new Target[required.Length];
        int targetLanes = 0;
        var laneTargets = lanes.Select(cards => new int[cards.Length]).ToArray();
        double actionSurvival = 1, assignmentBound = 1, requiredOfferChance = 0;
        int remainingSlots = action.Groups;
        // Each assignment of mandatory picks to distinct rounds is one way to pass.
        // Sum their probabilities for an upper estimate. Sealed draws 30 cards without replacement in one grid.
        void AssignSlots(int picks, double offerChance)
        {
            if (action.OffersSelection && action.Groups == 1) return;
            if (picks > remainingSlots) { assignmentBound = 0; return; }
            for (int n = 1; n <= picks; ++n) assignmentBound *= offerChance * remainingSlots-- / n;
        }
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
            targets[t] = new(lane, shown, picked);
            if (rank >= 0)
            {
                laneTargets[lane][rank] = t + 1;
                targetLanes |= 1 << lane;
            }
            _targets.AddRange([(uint)lane, (uint)rank, (uint)shown, (uint)picked]);
            // A grid cannot show the same identity twice in one round. Even
            // when rarity odds evolve, its marginal is bounded by the number
            // of draws from that lane divided by the lane size.
            double hit = index < 0 ? 0 : 1d / pool.Length;
            if (action.OffersSelection && lane >= 0)
            {
                double laneBound = lane == 2 ? rareBound : hasFallback ? 1 : lane == 1 ? odds.Uncommon :
                    action.Groups > 1 ? 1 - odds.Rare - odds.Uncommon : 1;
                hit = Math.Min(1, draws * laneBound / lanes[lane].Length);
            }
            AssignSlots(picked, hit);
            if (picked > 0) requiredOfferChance += hit;
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups, hit, action.OffersSelection ? Math.Max(shown, picked) : picked));
        }
        int shownRare = goals.Where(g => g.CandidatesOnly).Select(g => g.MinimumRare).DefaultIfEmpty().Max();
        int pickedRare = Picks(goals.Where(g => !g.CandidatesOnly).Select(g => g.MinimumRare).DefaultIfEmpty().Max());
        int availablePicks = action.Groups * Math.Max(1, action.Picks);
        long extraRare = Math.Max(0, pickedRare - mandatoryRarePicks);
        long requiredPicks = mandatoryPicks + extraRare;
        if (requiredPicks > availablePicks)
        {
            _usesNewGpuCheck = true;
            _program.AppendLine("return false;");
            _survival = 0;
            _estimatedNs += .2;
            return static (ref Beta110FastRng _) => false;
        }
        double rareOffer = action.OffersSelection ? Math.Min(1, draws * rareBound) : lanes[2].Length / (double)pool.Length;
        AssignSlots((int)extraRare, rareOffer);
        actionSurvival = Math.Min(actionSurvival, assignmentBound);
        CpuAction cpuAction;
        if (action.OffersSelection)
        {
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups * draws, rareBound, Math.Max(shownRare, pickedRare)));
            bool lookup = action.Groups > 1 && draws == 3 && targets.Length >= 3;
            _usesNewGpuCheck |= lookup || action.Groups > 1 && requiredPicks > 0;
            if (lookup)
            {
                _cardLookup.AddRange(laneTargets.SelectMany(cards => cards).Select(id =>
                    (uint)id | (id > 0 && targets[id - 1].Picked > 0 ? 0x80000000u : 0u)));
            }
            int spareRounds = action.Groups > 1 ? action.Groups - (int)requiredPicks : 0;
            uint lookupBase = lookup ? (uint)poolStart : uint.MaxValue;
            float increment = ascension >= 7 ? .005f : .01f;
            _program.AppendLine(FormattableString.Invariant(
                $"if(!grid({start}u,{required.Length},{action.Groups},{action.Recipe.CardCount},uvec3({lanes[0].Length},{lanes[1].Length},{lanes[2].Length}),{shownRare}u,{pickedRare}u,{odds.Rare:R},{odds.Uncommon:R},{increment:R},{lookupBase}u,{spareRounds},{(extraRare > 0 ? "true" : "false")})) return false;"));
            cpuAction = (ref Beta110FastRng rng) => GridMatches(ref rng, targets, action, laneTargets, targetLanes, odds, increment, shownRare, pickedRare, spareRounds, extraRare > 0);
            PriceSelection(action.Groups, laneTargets, targetLanes, spareRounds,
                Math.Min(1, requiredOfferChance + (extraRare > 0 ? rareOffer : 0)));
        }
        else
        {
            for (int i = 0; i < pool.Length; ++i)
                if (pool[i].Rarity == EffectCardRarity.Rare) uniform[i] |= 0x80000000u;
            actionSurvival = Math.Min(actionSurvival, AtLeast(action.Groups, lanes[2].Length / (double)pool.Length, pickedRare));
            _cardLookup.AddRange(uniform);
            _program.AppendLine($"if(!awards({start}u,{required.Length},{action.Groups},{poolStart}u,{pool.Length}u,{pickedRare}u)) return false;");
            cpuAction = (ref Beta110FastRng rng) => AwardsMatch(ref rng, targets, action.Groups, uniform, pickedRare);
            _estimatedCpuNs += _survival * 5.5 * action.Groups;
            _estimatedNs += WaveActive(_survival) * (.2 + .01 * action.Groups);
        }
        _survival *= actionSurvival;
        return cpuAction;
    }

    private void PriceSelection(int groups, int[][] lanes, int targetLanes, int spareRounds, double eligible)
    {
        if (groups == 1)
        {
            bool wordRanks = System.Runtime.Intrinsics.X86.Bmi2.X64.IsSupported &&
                Enumerable.Range(0, lanes.Length).All(lane => (targetLanes & (1 << lane)) == 0 || lanes[lane].Length <= 64);
            _estimatedCpuNs += _survival * (wordRanks ? 580 : 1600);
            _estimatedNs += WaveActive(_survival) * 3;
            return;
        }
        double cpuRounds = 0, gpuRounds = 0;
        for (int completed = 0; completed < groups; completed++)
        {
            double active = AtLeast(completed, eligible, completed - spareRounds);
            cpuRounds += active;
            gpuRounds += WaveActive(_survival * active);
        }
        _estimatedCpuNs += _survival * (120 + 39 * cpuRounds);
        _estimatedNs += 3.2 * gpuRounds / groups;
    }

    // A CPU seed stops individually. A GPU wave still issues the work if one lane needs it.
    private static double WaveActive(double fraction) => fraction < 1e-8 ? 32 * fraction : 1 - Math.Pow(1 - fraction, 32);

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
