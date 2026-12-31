using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

// Captures the numerical T obligation. N offers, W occurrence, A menus and
// whole-query confirmation keep their existing owners.
internal sealed partial class ScopedTransformationGeneralPlan
{
    private readonly record struct Card(ModelKey Key, bool? Rare);
    private sealed record Block(string? Source, Card[] Pool, int Count);
    private sealed record Stream(ulong Offset, int PrefixRange, int RequiredPlusOne, List<Block> Blocks);
    private readonly List<Stream> _streams = [];
    private readonly List<EventResultConditionKind> _events = [];
    private readonly SearchModel _model;
    private readonly TransformationAggregateCondition _condition;
    private readonly TransformationResultRequirement[] _requirements;
    private readonly HashSet<string> _observed;
    private readonly string? _openingSource;
    private readonly string _ancientSource;
    private readonly ModelKey? _opening;
    private readonly ulong _openingStream;
    private ModelKey[][] _openingPools = [];
    private int _openingDraws;
    private Dictionary<ModelKey, bool?>? _openingRarity;
    private TransformationRelicProjector? _ancient;

    internal string? PartialCoverage { get; private set; }

    private ScopedTransformationGeneralPlan(SearchModel model, TransformationAggregateCondition condition,
        TransformationResultRequirement[] requirements)
    {
        _model = model;
        _requirements = requirements;
        _condition = condition with { ResultRequirements = requirements };
        _observed = _requirements.SelectMany(r => r.Sources).ToHashSet(StringComparer.Ordinal);
        _openingSource = _observed.FirstOrDefault(s => s.StartsWith("N.", StringComparison.Ordinal));
        _ancientSource = "A." + condition.RequiredAncientKey.Entry;
        _opening = condition.UsesNeow ? condition.RequiredOpeningKey : model.Evaluation.NeowRoute?.RouteRelicKey;
        bool legacyLeaf = model.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern110 &&
            _opening == BaseGameModelKeys.Relics.NewLeaf;
        _openingStream = Beta111Profile.Instance.DeriveNamedStreamSeed(0, legacyLeaf ? "niche" : "transformations");
    }

    internal static ScopedTransformationGeneralPlan? TryCreate(SearchModel model, out string reason,
        bool allowPartial = false)
    {
        if (model.Evaluation.TransformationAggregate is not { } condition)
        { reason = "T.NoScopedRequirement"; return null; }
        if (TransformationAggregateCondition.UsesRewardOpening(model))
        { reason = "T.RewardOpeningOffsetRequiresRoute"; return null; }
        if (model.Authority.PlayersCount != 1 || model.Authority.PlayerSlotIndex != 0 ||
            model.Authority.ProfileId != RuntimeProfileId.Beta111 ||
            model.Authority.VersionResolution.SemanticProfileId is not (RngSemanticProfileId.Modern110 or RngSemanticProfileId.Modern113))
        { reason = "T.PersonalStreamProfileUnsupported"; return null; }
        TransformationResultRequirement[] rows = condition.ResultRequirements.Count == 0 ?
            [new(condition.SourceCounts().Keys.ToArray(), condition.Predicate, condition.MinimumRareCount, condition.TargetMultiset)] :
            condition.ResultRequirements.ToArray();

        ScopedTransformationGeneralPlan? Bind(TransformationResultRequirement[] requirements, out string failure)
        {
            var plan = new ScopedTransformationGeneralPlan(model, condition, requirements);
            failure = plan.Capture() ?? plan.CompileCounters() ?? "";
            return failure.Length == 0 ? plan : null;
        }

        var complete = Bind(rows, out reason);
        if (complete is not null)
        {
            if (!condition.UsesExtendedRequirements && condition.UsesNeow)
            {
                if (!allowPartial) { reason = "T.OpeningOfferOwnedByExact"; return null; }
                complete.PartialCoverage = "AllCardRowsChecked;OpeningOffer=ProductionExact";
            }
            return complete;
        }
        if (!allowPartial) return null;
        // Rows are conjoined. An independently known row or the required Trial
        // case can reject a seed even while Exact must resolve the rest.
        var known = rows.Length > 1 ? rows.Where(row => Bind([row], out _) is not null).ToArray() : [];
        if (known.Length == 0 && !condition.TrialNondescript) return null;
        var partial = Bind(known, out _);
        if (partial is not null)
            partial.PartialCoverage = $"CheckedRows={known.Length}/{rows.Length};TrialCase={condition.TrialNondescript};DeferredReason={reason}";
        return partial;
    }

    private string? Capture()
    {
        bool observeAncient = _observed.Contains(_ancientSource) && _condition.AncientOpportunityCount > 0;
        // The historical Ancient cursor and compound Bones pickup require their
        // own continuation. A direct pickup and E have independently known streams.
        if ((observeAncient || _openingSource is not null && _opening == BaseGameModelKeys.Relics.NeowsBones) &&
            _model.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113)
            return "T.PersonalStreamProfileUnsupported";
        var effects = _model.Authority.EffectAuthority;
        if (_openingSource is not null || observeAncient)
        {
            var personal = new Stream(_openingStream, 0, 0, []);
            _openingDraws = ScopedTransformationPools.OpeningDrawCount(_model, _opening);
            if (_openingSource is not null)
            {
                if (effects is null || effects.CapturedProfileId != _model.Authority.ProfileId)
                    return "T.OpeningTransformPoolUnknown";
                if (_opening == BaseGameModelKeys.Relics.NeowsBones)
                {
                    if (_model.Evaluation.TransformationAggregate is { UsesExtendedRequirements: false } &&
                        (!_model.Authority.HasExactModernNeowIdentityInputs || !effects.HasExactBonesOffer ||
                         effects.BonesEligibleRelics is not { Count: >= 2 }))
                        return "T.BonesOfferAuthorityUnknown";
                    var pickups = ScopedTransformationPools.Bones(_model, _condition);
                    if (pickups is null) return "T.OpeningTransformPoolUnknown";
                    if (pickups.Value.Second is not null) return "T.BonesDistinctPickupOrdersRequireJointReplay";
                    _openingPools = pickups.Value.First;
                }
                else if (ScopedTransformationPools.Opening(_model, _opening, effects) is { } openingPools)
                    _openingPools = openingPools;
                else return "T.OpeningTransformPoolUnknown";
                _openingRarity = effects.TransformPool?.GroupBy(card => card.CardKey)
                    .ToDictionary(group => group.Key, group => (bool?)(group.First().Rarity == EffectCardRarity.Rare));
                foreach (var pool in _openingPools)
                    personal.Blocks.Add(new(_openingSource,
                        pool.Select(key => new Card(key, _openingRarity?.GetValueOrDefault(key))).ToArray(), 1));
            }
            else if (_openingDraws > 0)
                personal.Blocks.Add(new(null, [new(default, null)], _openingDraws));
            if (observeAncient)
            {
                if (_condition.AncientOpportunityCount > TransformationRelicProjector.ProjectionDrawBudget)
                    return "T.AncientDrawBudgetExceeded";
                _ancient = TransformationRelicProjector.Capture(effects, assumeAuthoredBasics: true);
                if (_ancient is null) return "T.AncientOrderedCardPoolUnknown";
                personal.Blocks.Add(new(_ancientSource, _ancient.OrderedCandidates.ToArray()
                    .Select(card => new Card(card.CardKey, card.Rarity == EffectCardRarity.Rare)).ToArray(),
                    _condition.AncientOpportunityCount));
            }
            if (personal.Blocks.Count > 0) _streams.Add(personal);
        }
        foreach (var kind in EventResultTransformSemantics.Selected(_condition))
        {
            string entry = EventResultTransformSemantics.Entry(kind);
            string source = "E." + entry;
            bool trial = kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains;
            bool observe = _observed.Contains(source);
            if (!trial && !observe) continue;
            if (_condition.EventScenario is not { } scenario) return source + ".EventCaptureMissing";
            MorphicGrovePredictor.ValidateAuthority(_model.Detection, _model.Authority, scenario);
            bool grove = kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains;
            int range = trial ? 3 : kind == EventResultConditionKind.WhisperingHollowInitialBasicTransform ? 19 : 0;
            var stream = new Stream(Beta109WorldRng.DeriveEventLocalSeed(0, 0, grove, entry), range,
                trial ? (int)TrialCaseTarget.Nondescript + 1 : 0, []);
            if (observe)
            {
                if (ScopedTransformationPools.Event(kind, scenario) is not { } pools) return source + ".EventTargetsOrOrderedPoolsUnknown";
                foreach (var pool in pools)
                    stream.Blocks.Add(new(source, pool.Select(c => new Card(c.CardKey, c.Rarity == "Rare")).ToArray(), 1));
                _events.Add(kind);
            }
            if (trial) _streams.Insert(0, stream);
            else _streams.Add(stream);
        }
        return null;
    }

    internal IEnumerable<(ulong Offset, int Count, Func<int, bool> Accept)> RequiredFirst()
    {
        // Count all contributing draws across streams. A row that fills
        // them constrains each contributing first draw, never a skipped prefix.
        foreach (var row in _requirements)
        {
            bool Includes(Block b) => b.Source is { } key && row.Sources.Contains(key);
            int total = _streams.SelectMany(s => s.Blocks).Where(Includes).Sum(b => b.Count);
            if (total == 0) continue;
            bool allTargets = row.TargetMultiset.Count == total, allRare = row.MinimumRareCount == total;
            bool restRare = row.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRemainingRare;
            if (!allTargets && !allRare && !restRare) continue;
            foreach (var stream in _streams)
            {
                if (stream.PrefixRange != 0 || stream.Blocks.Count == 0 || !Includes(stream.Blocks[0])) continue;
                var pool = stream.Blocks[0].Pool;
                yield return (stream.Offset, pool.Length, i => {
                    bool target = row.TargetMultiset.Contains(pool[i].Key), rare = pool[i].Rare != false;
                    return (!allTargets || target) && (!allRare || rare) && (!restRare || target || rare);
                });
            }
        }
    }

    internal bool Matches(ulong root)
    {
        if (_condition.TrialNondescript &&
            Beta111TrialTinkerProjector.TrialCase(root, 0) != (int)TrialCaseTarget.Nondescript) return false;
        if (_requirements.Length == 0) return true; // The independent Trial case was the only GPU predicate.
        var outputs = new List<TransformationAggregateValidator.Output>();
        var rng = new Beta110FastRng(unchecked(root + _openingStream));
        foreach (var pool in _openingPools)
        {
            var key = pool[rng.NextInt(pool.Length)];
            outputs.Add(new(key, _openingRarity?.GetValueOrDefault(key), _openingSource!));
        }
        if (_ancient is not null)
            foreach (var card in _ancient.Project(Beta111Profile.Instance, root, 0, RngSemanticProfileId.Modern113,
                _openingDraws, _condition.AncientOpportunityCount, _condition.AncientSource == TransformationAncientSource.Astrolabe))
                outputs.Add(new(card.CardKey, card.Rarity == EffectCardRarity.Rare, _ancientSource));
        foreach (var kind in _events)
        {
            var cards = TransformationAggregateValidator.ProjectEvent(root, kind, _condition.EventScenario!) ??
                throw new InvalidOperationException("ScopedTransformJoint.EventPoolUnknown");
            if (cards.Count == 0) return false;
            string source = "E." + EventResultTransformSemantics.Entry(kind);
            outputs.AddRange(cards.Select(c => new TransformationAggregateValidator.Output(c?.CardKey,
                c is null ? null : c.Rarity == "Rare", source)));
        }
        return TransformationAggregateValidator.EvaluateOutputs(_condition, outputs) switch
        {
            SearchDisposition.Match => true, SearchDisposition.NoMatch => false,
            _ => throw new InvalidOperationException("ScopedTransformJoint.IncompleteCapturedOutcome")
        };
    }
}
