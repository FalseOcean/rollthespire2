using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class TransformationSearchEditor
{
    // A removed source suspends its takeover draft. Missing observations for a
    // still-declared source must remain visible when building the query.
    private bool IsSourceDeclared(string id) => _declaredSourceIds is null || _declaredSourceIds.Contains(id) ||
        id is not ("N.LeafyPoultice" or "N.NewLeaf" or "N.BonesLeafyNewLeaf" or "N.BonesLeafyOther" or "N.BonesLeafyAnyCompanion" or
            "E.MORPHIC_GROVE" or "E.AROMA_OF_CHAOS" or "E.WHISPERING_HOLLOW" or "E.SYMBIOTE" or "E.TRIAL" or
            TransformationSearchSource.AstrolabeId or TransformationSearchSource.PandoraId);

    private IEnumerable<string> ActiveTakeovers(GroupDraft group) => group.TakenOver.Where(IsSourceDeclared);

    private static bool HasResultTarget(GroupDraft group) => group.Objective == 0 ? group.RareCount > 0 : group.Cards.Count > 0;

    private long ResultCount(GroupDraft group) => _sources.Where(source => group.TakenOver.Contains(source.Id))
        .Sum(source => (long)(SourceCount(source) ?? 0));

    internal Func<int, PandoraRewardOpening>? PandoraOpening { get; set; }

    private bool VariesByOpening(TransformationSearchSource source) =>
        source.Id == TransformationSearchSource.PandoraId && source.PandoraCountOverride is null &&
        _draft.PandoraCountOverride is null && PandoraOpening?.Invoke(_seat).Varies == true;

    private int? SourceCount(TransformationSearchSource source)
    {
        if (source.Id != TransformationSearchSource.PandoraId) return source.ResultCount;
        if ((source.PandoraCountOverride ?? _draft.PandoraCountOverride) is { } manual) return manual;
        return GetAutomaticPandoraCount(source) is { } baseline
            ? (PandoraOpening?.Invoke(_seat) ?? default).Capacity(baseline) : null;
    }

    internal int? GetAutomaticPandoraCount(TransformationSearchSource source)
    {
        if (PartyAutomaticCount is not null) return PartyAutomaticCount(_seat, source);
        int priorEventTransforms = _sources.Where(eventSource => eventSource.EventAct > 0 && eventSource.EventAct < source.AncientAct &&
            (eventSource.HasIndependentResult || IsTakenOver(_seat, eventSource.Id))).Sum(eventSource => eventSource.ResultCount);
        return AutomaticPandoraCount(_startingStrikeDefendCount, _openingRelics, priorEventTransforms);
    }

    internal static int? AutomaticPandoraCount(int? startingStrikeDefendCount, IReadOnlyList<ModelKey> openingRelics,
        int priorEventTransforms)
    {
        if (startingStrikeDefendCount is not { } initial) return null;
        var opening = openingRelics.ToHashSet(ModelKeyComparer.Instance);
        return SearchOpeningTransformations.RemainingStrikeDefendCount(initial - priorEventTransforms,
            opening.Sum(SearchOpeningTransformations.DrawCount), opening.Contains(BaseGameModelKeys.Relics.LargeCapsule));
    }

    internal TransformationAggregateCondition? ExportCondition(SearchQuery query,
        IReadOnlyList<AncientTransformationResult>? ancientResults = null)
    {
        try { return BuildCondition(query, ancientResults); }
        catch (InvalidOperationException e) when (StarterDeckReplaced?.Invoke() == true &&
            (e.Message.StartsWith("TransformationDeclaredSourcesUnavailable:", StringComparison.Ordinal) ||
             e.Message is "query.transform.ancient.exclusive" or "query.transform.pandora.automatic_unavailable" or "integration.transform.capacity"))
        {
            // The disabled editor still exports its authored groups and local targets in the draft snapshots.
            return query.TransformationAggregate;
        }
    }

    private TransformationAggregateCondition? BuildCondition(SearchQuery query, IReadOnlyList<AncientTransformationResult>? ancientResults)
    {
        var groups = Groups.Select(group => (Group: group, Sources: ActiveTakeovers(group).Order(StringComparer.Ordinal).ToArray()))
            .Where(entry => entry.Sources.Length > 0).ToArray();
        bool hasPandora = groups.Any(group => group.Sources.Contains(TransformationSearchSource.PandoraId)) ||
            ancientResults?.Any(result => result.Source.Id == TransformationSearchSource.PandoraId) == true;
        return ComposeCondition(query, ancientResults, GetAutomaticPandoraCount, groups, _sources,
            _draft.PandoraCountOverride, _draft.ExplicitRequirements, hasPandora ? PandoraOpening?.Invoke(_seat) ?? default : default);
    }

    // Local Ancient targets have the same meaning across seats. Only the solo
    // composition editor can take over other sources or retain a legacy override.
    internal static TransformationAggregateCondition? PartyAncientCondition(SearchQuery query,
        IReadOnlyList<AncientTransformationResult> results, Func<TransformationSearchSource, int?> automaticCount,
        PandoraRewardOpening rewardOpening = default) =>
        ComposeCondition(query, results, automaticCount, [], [], null, false, rewardOpening);

    private static TransformationAggregateCondition? ComposeCondition(SearchQuery query,
        IReadOnlyList<AncientTransformationResult>? ancientResults, Func<TransformationSearchSource, int?> automaticCount,
        (GroupDraft Group, string[] Sources)[] groups, IReadOnlyList<TransformationSearchSource> sources,
        int? legacyOverride, bool explicitRequirements, PandoraRewardOpening rewardOpening)
    {
        var active = groups.SelectMany(group => group.Sources).ToHashSet(StringComparer.Ordinal);
        var local = (ancientResults ?? []).Where(result => !active.Contains(result.Source.Id)).ToArray();
        if (groups.Length == 0 && local.Length == 0) return query.TransformationAggregate;
        if (local.Length > 1)
            throw new InvalidOperationException("query.transform.ancient.exclusive");

        string[] missing = active.Where(id => !sources.Any(source => source.Id == id))
            .Concat(local.Where(result => !result.IsAvailable).Select(result => result.Source.Id)).Order(StringComparer.Ordinal).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException("TransformationDeclaredSourcesUnavailable:" + string.Join(",", missing));
        active.UnionWith(local.Select(result => result.Source.Id));
        if (active.Contains(TransformationSearchSource.AstrolabeId) && active.Contains(TransformationSearchSource.PandoraId))
            throw new InvalidOperationException("query.transform.ancient.exclusive");

        var opening = active.Contains("N.LeafyPoultice") ? TransformationOpening.LeafyPoultice :
            active.Contains("N.NewLeaf") ? TransformationOpening.NewLeaf :
            active.Contains("N.BonesLeafyNewLeaf") ? TransformationOpening.BonesLeafyNewLeaf :
            active.Contains("N.BonesLeafyAnyCompanion") ? TransformationOpening.BonesLeafyAnyCompanion :
            active.Contains("N.BonesLeafyOther") ? TransformationOpening.BonesLeafyOther : TransformationOpening.None;
        var order = ResolvePickupOrder(opening, query.OpeningRouteRelicRequirement);
        var companion = opening == TransformationOpening.BonesLeafyOther
            ? query.OpeningRouteRelicRequirement?.RequiredRelicKeys.FirstOrDefault(key => key != BaseGameModelKeys.Relics.LeafyPoultice)
            : null;
        var requirements = groups.Select(group => MakeRequirement(group.Group, group.Sources)).ToList();
        if (local.SingleOrDefault() is { } localResult)
            requirements.Add(new([localResult.Source.Id], TransformationAggregatePredicate.ContainsMultiset, 0, localResult.Cards));
        if (!active.Contains("N.BonesLeafyNewLeaf") && query.TransformationAggregate is
            { Opening: TransformationOpening.BonesLeafyNewLeaf, UsesExtendedRequirements: false,
                UsesEvents: false, Predicate: TransformationAggregatePredicate.ContainsMultiset } originalNeow)
        {
            // N still owns its local joint-three-slot request until the player
            // takes over that source. Both scopes must observe one pickup order.
            opening = originalNeow.Opening;
            order = originalNeow.PickupOrder;
            companion = originalNeow.CompanionRelic;
            requirements.Add(new(originalNeow.SourceCounts().Keys.ToArray(), originalNeow.Predicate,
                originalNeow.MinimumRareCount, originalNeow.TargetMultiset));
        }

        var ancient = local.SingleOrDefault()?.Source ?? sources.FirstOrDefault(source => source.IsAncient && active.Contains(source.Id));
        bool pandora = ancient?.Id == TransformationSearchSource.PandoraId;
        int? automatic = pandora ? automaticCount(ancient!) : null;
        int? countOverride = pandora ? ancient!.PandoraCountOverride ?? legacyOverride : null;
        if (pandora && automatic is null && !countOverride.HasValue)
            throw new InvalidOperationException("query.transform.pandora.automatic_unavailable");

        var first = requirements[0];
        var result = new TransformationAggregateCondition(opening, order, active.Contains("E.MORPHIC_GROVE"),
            active.Contains("E.AROMA_OF_CHAOS"), active.Contains("E.WHISPERING_HOLLOW"), first.Predicate,
            first.MinimumRareCount, first.TargetMultiset)
        {
            CompanionRelic = companion,
            Symbiote = active.Contains("E.SYMBIOTE"),
            TrialNondescript = active.Contains("E.TRIAL"),
            AncientSource = ancient is null ? TransformationAncientSource.None : pandora
                ? TransformationAncientSource.PandorasBox : TransformationAncientSource.Astrolabe,
            AncientAct = ancient?.AncientAct ?? 0,
            PandoraCountOverride = countOverride,
            PandoraAutomaticCount = automatic ?? 0,
            ResultRequirements = explicitRequirements || requirements.Count > 1 || ancient is not null ||
                first.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRareCount ? requirements.ToArray() : []
        };

        var sourceCounts = result.SourceCapacities(rewardOpening);
        foreach (var requirement in requirements)
        {
            long capacity = requirement.Sources.Sum(id => (long)sourceCounts[id]);
            bool rareOnly = requirement.Predicate == TransformationAggregatePredicate.RareCountAtLeast;
            if (rareOnly && requirement.MinimumRareCount < 1 || !rareOnly && requirement.TargetMultiset.Count < 1 ||
                requirement.MinimumRareCount > capacity || requirement.TargetMultiset.Count > capacity)
                throw new InvalidOperationException("integration.transform.capacity");
        }
        return result;
    }

    private static TransformationPickupOrder ResolvePickupOrder(TransformationOpening opening, OpeningRouteRelicRequirement? pair)
    {
        if (opening is not (TransformationOpening.BonesLeafyNewLeaf or TransformationOpening.BonesLeafyOther) ||
            pair is not { OrderMode: BonesRouteOrderMode.ExactOrder, RequiredRelicKeys.Count: 2 })
            return TransformationPickupOrder.Any;
        bool leafyFirst = pair.RequiredRelicKeys[0] == BaseGameModelKeys.Relics.LeafyPoultice;
        return opening == TransformationOpening.BonesLeafyOther
            ? leafyFirst ? TransformationPickupOrder.LeafyThenCompanion : TransformationPickupOrder.CompanionThenLeafy
            : leafyFirst ? TransformationPickupOrder.LeafyThenNewLeaf : TransformationPickupOrder.NewLeafThenLeafy;
    }

    private static TransformationResultRequirement MakeRequirement(GroupDraft group, IReadOnlyList<string> sources) => new(
        sources, group.Objective switch
        {
            0 => TransformationAggregatePredicate.RareCountAtLeast,
            2 => TransformationAggregatePredicate.ContainsMultisetAndRemainingRare,
            _ when group.CardsRareCount > 0 => TransformationAggregatePredicate.ContainsMultisetAndRareCount,
            _ => TransformationAggregatePredicate.ContainsMultiset
        },
        group.Objective == 0 ? group.RareCount : group.Objective == 1 ? group.CardsRareCount : 0,
        group.Objective == 0 ? [] : group.Cards.ToArray());

    internal void ImportQuery(SearchQuery query) => ImportCondition(_draft, query.TransformationAggregate);

    private static void ImportCondition(SeatDraft draft, TransformationAggregateCondition? condition)
    {
        CopyGroup(new GroupDraft(), draft);
        draft.AdditionalGroups.Clear();
        draft.KnownSources.Clear();
        draft.PandoraCountOverride = null;
        draft.ExplicitRequirements = false;
        draft.SingleCombination = condition is null;
        if (condition is not { } transform) return;
        // The original joint-three-slot editor owns its old N-only shape. A T
        // sidecar, when present, can still restore an authored T takeover.
        if (transform is { Opening: TransformationOpening.BonesLeafyNewLeaf, UsesExtendedRequirements: false,
            UsesEvents: false, Predicate: TransformationAggregatePredicate.ContainsMultiset }) return;

        var requirements = transform.ResultRequirements.Count > 0 ? transform.ResultRequirements :
            [new(transform.SourceCounts().Keys.ToArray(), transform.Predicate, transform.MinimumRareCount, transform.TargetMultiset)];
        for (int index = 0; index < requirements.Count; index++)
        {
            TransformationResultRequirement requirement = requirements[index];
            GroupDraft group = index == 0 ? draft : new GroupDraft();
            group.TakenOver.UnionWith(requirement.Sources);
            group.Objective = requirement.Predicate switch
            {
                TransformationAggregatePredicate.RareCountAtLeast => 0,
                TransformationAggregatePredicate.ContainsMultisetAndRemainingRare => 2,
                _ => 1
            };
            group.RareCount = requirement.Predicate == TransformationAggregatePredicate.RareCountAtLeast ? requirement.MinimumRareCount : 0;
            group.CardsRareCount = requirement.Predicate == TransformationAggregatePredicate.ContainsMultisetAndRareCount
                ? requirement.MinimumRareCount : 0;
            group.Cards.AddRange(requirement.TargetMultiset);
            if (index > 0) draft.AdditionalGroups.Add(group);
        }
        draft.PandoraCountOverride = transform.PandoraCountOverride;
        draft.ExplicitRequirements = transform.ResultRequirements.Count > 0;
    }
}
