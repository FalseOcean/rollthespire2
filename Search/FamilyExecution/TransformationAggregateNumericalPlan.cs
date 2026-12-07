using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

/// <summary>One semantic Coverage atom. All card identities/counters are local;
/// only ordered logical ordinals leave this CPU realization.</summary>
internal sealed partial class TransformationAggregateNumericalPlan
{
    private readonly TransformationAggregateCondition _condition;
    private readonly NeowReplayPlan? _neow;
    private readonly NeowIdentityCpuPlan? _neowIdentity;
    private readonly NeowCpuPreGate? _neowIdentityOnly;
    private readonly int[] _leafyStrike = [], _leafyDefend = [], _newLeaf = [];
    private readonly Dictionary<ModelKey, int> _cardIds = [];
    private readonly List<bool> _rare = [];
    private readonly int[] _targets;
    private readonly (ulong Hash, int Prefix, int[][] Pools)[] _events;
    private readonly bool _closedNeow;
    private readonly bool _probabilityClosedNeow;
    internal SearchModel Model { get; }
    internal bool UsesModern113 { get; }
    private bool NewLeafFirst => _condition.Opening == TransformationOpening.BonesLeafyNewLeaf &&
        (_condition.PickupOrder == TransformationPickupOrder.NewLeafThenLeafy ||
         _condition.PickupOrder == TransformationPickupOrder.Any && Model.Evaluation.RequiredBonesAcquisitionOrder is [var first, _] &&
         first == BaseGameModelKeys.Relics.NewLeaf);
    internal bool HasTwoSharedTransformOrders => UsesModern113 && _condition.Opening == TransformationOpening.BonesLeafyNewLeaf &&
        _condition.PickupOrder == TransformationPickupOrder.Any && Model.Evaluation.RequiredBonesAcquisitionOrder.Count != 2;
    internal string RuleRevision => UsesModern113 ? ".Modern113" : "";
    // Probability may use the captured marginal pools under the Owner's neutral
    // unspecified-output premise. Runtime Closed/Matches keep their stricter
    // continuation proof and are deliberately not widened by this projection.
    internal bool ProbabilityClosed => !HasTwoSharedTransformOrders &&
        (_neow is null || _probabilityClosedNeow) && _events.All(group => group.Pools.All(pool => pool.Length > 0));
    private static readonly ulong TransformationsHash = XxHash64.Hash("transformations"u8, 0);
    private static readonly ulong NicheHash = XxHash64.Hash("niche"u8, 0);

    internal TransformationAggregateNumericalPlan(SearchModel request)
    {
        Model = request;
        _condition = request.Evaluation.TransformationAggregate ?? throw new ArgumentException("MissingAggregate");
        UsesModern113 = request.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113;
        var keys = _cardIds;
        int Key(ModelKey key, bool rare)
        {
            if (keys.TryGetValue(key, out int id))
            {
                if (_rare[id] != rare) throw new InvalidOperationException("TransformationAggregate.InconsistentCardRarity");
                return id;
            }
            id = keys.Count; keys.Add(key, id); _rare.Add(rare); return id;
        }
        if (_condition.UsesNeow)
        {
            ModelKey selected = _condition.Opening switch {
                TransformationOpening.LeafyPoultice => BaseGameModelKeys.Relics.LeafyPoultice,
                TransformationOpening.NewLeaf => BaseGameModelKeys.Relics.NewLeaf, _ => BaseGameModelKeys.Relics.NeowsBones };
            // Donor compilation only: these are not hidden Query/Family obligations.
            var e = ExactSearchEvaluationProjection.Empty with { NeowRoute = new(selected),
                RequiredBonesCombination = _condition.IsBones
                    ? [BaseGameModelKeys.Relics.LeafyPoultice, _condition.BonesCompanion] : [] };
            _neow = NeowReplayPlan.Compile(request with { Evaluation = e }, false);
            _neowIdentity = NeowIdentityCpuPlan.TryCompile(_neow);
            // A necessary pre-gate alone cannot replace the complete identity predicate.
            if (_neowIdentity is null && NeowCpuPreGate.TryCompile(_neow) is { IdentityOnly: true } identityOnly)
                _neowIdentityOnly = identityOnly;
            bool leafy = _condition.Opening != TransformationOpening.NewLeaf;
            bool newLeaf = _condition.Opening is TransformationOpening.NewLeaf or TransformationOpening.BonesLeafyNewLeaf;
            int[] Map(NeowEffectCardSnapshot[] pool) =>
                pool.Select(card => Key(card.CardKey, card.Rarity == EffectCardRarity.Rare)).ToArray();
            if (leafy && SearchOpeningTransformations.CapturePools(request.Authority.EffectAuthority,
                BaseGameModelKeys.Relics.LeafyPoultice) is [var strike, var defend])
            {
                _leafyStrike = Map(strike);
                _leafyDefend = Map(defend);
            }
            if (newLeaf && SearchOpeningTransformations.CapturePools(request.Authority.EffectAuthority,
                BaseGameModelKeys.Relics.NewLeaf) is [var pool]) _newLeaf = Map(pool);
            _closedNeow = (!leafy || _leafyStrike.Length > 0 && _leafyDefend.Length > 0) &&
                (!newLeaf || _newLeaf.Length > 0);
            _probabilityClosedNeow = _closedNeow;
        }
        var events = new List<(ulong, int, int[][])>();
        if (_condition.EventScenario is { } scenario)
        {
            foreach (var kind in EventResultTransformSemantics.Selected(_condition))
            {
                int draws = EventResultTransformSemantics.DrawCount(kind);
                var captured = ScopedTransformationPools.Event(kind, scenario);
                int[][] pools = captured?.Select(pool => pool.Select(card => Key(card.CardKey, card.Rarity == "Rare")).ToArray()).ToArray()
                    ?? Enumerable.Range(0, draws).Select(_ => Array.Empty<int>()).ToArray();
                int prefix = kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains ? 2 :
                    kind == EventResultConditionKind.WhisperingHollowInitialBasicTransform ? 1 : 0;
                events.Add((XxHash64.HashUtf8(EventResultTransformSemantics.Entry(kind), 0), prefix, pools));
            }
        }
        _events = events.ToArray();
        _targets = _condition.TargetMultiset.Select(k => keys.TryGetValue(k, out int id) ? id : -2).ToArray();
        PrepareStreaming();
    }

    internal bool Matches(ulong root) => _streamingMatches is { } matches ? matches(root) : MatchesCollected(root);

    // Retain the complete collector as the non-closed path and direct numerical oracle.
    internal bool MatchesCollected(ulong root) => MatchesCollectedOrder(root, NewLeafFirst) ||
        HasTwoSharedTransformOrders && MatchesCollectedOrder(root, true);

    private bool MatchesCollectedOrder(ulong root, bool newLeafFirst)
    {
        Span<int> outputs = stackalloc int[10]; int count = 0;
        if (_neow is { } n)
        {
            // The opening replay supplies identity. Each order starts at the same
            // personal Transformations checkpoint and advances through its pickups.
            if (!(_neowIdentity?.Matches(root) ?? _neowIdentityOnly?.Matches(root) ?? NeowFamilyReplay.Observe(root, n).IdentityPass)) return false;
            int nc = _condition.Opening == TransformationOpening.BonesLeafyNewLeaf ? 3 : _condition.Opening is TransformationOpening.LeafyPoultice or TransformationOpening.BonesLeafyOther ? 2 : 1;
            if (!_closedNeow) { outputs[..nc].Fill(-1); count = nc; }
            else
            {
                var transformations = new Beta110FastRng(unchecked(root + (ulong)n.Authority.PlayerSlotIndex + TransformationsHash));
                if (UsesModern113 && newLeafFirst && _condition.Opening == TransformationOpening.BonesLeafyNewLeaf)
                    outputs[count++] = _newLeaf[transformations.NextInt(_newLeaf.Length)];
                if (_condition.Opening != TransformationOpening.NewLeaf)
                {
                    outputs[count++] = _leafyStrike[transformations.NextInt(_leafyStrike.Length)];
                    outputs[count++] = _leafyDefend[transformations.NextInt(_leafyDefend.Length)];
                }
                if ((!UsesModern113 || !newLeafFirst) && _condition.Opening is TransformationOpening.NewLeaf or TransformationOpening.BonesLeafyNewLeaf)
                {
                    var rng = new Beta110FastRng(unchecked(root + NicheHash));
                    outputs[count++] = _newLeaf[UsesModern113 ? transformations.NextInt(_newLeaf.Length) : rng.NextInt(_newLeaf.Length)];
                }
            }
        }
        foreach (var e in _events)
        {
            var rng = new Beta110FastRng(unchecked(root + e.Hash));
            if (e.Prefix == 1) rng.NextInt(19);
            if (e.Prefix == 2 && rng.NextInt(3) != 2) return false;
            foreach (int[] pool in e.Pools)
            {
                int draw = rng.NextInt(pool.Length == 0 ? 1 : pool.Length);
                outputs[count++] = pool.Length == 0 ? -1 : pool[draw];
            }
        }
        if (count != _condition.OpportunityCount) throw new InvalidOperationException("TransformationAggregate.NumericalOutputCount");
        int unknown = 0, rare = 0;
        foreach (int value in outputs[..count]) { if (value == -1) unknown++; else if (_rare[value]) rare++; }
        if (_condition.Predicate == TransformationAggregatePredicate.RareCountAtLeast) return rare + unknown >= _condition.MinimumRareCount;
        Span<bool> used = stackalloc bool[10]; used.Clear(); int missing = 0;
        foreach (int target in _targets)
        {
            int found = -1;
            for (int i = 0; i < count; i++) if (!used[i] && outputs[i] == target) { found = i; break; }
            if (found < 0) missing++; else used[found] = true;
        }
        if (missing > unknown) return false;
        if (_condition.RequiresRareRemainder)
            for (int i = 0; i < count; i++)
                if (!used[i] && outputs[i] >= 0 && !_rare[outputs[i]]) return false;
        return true;
    }
}
