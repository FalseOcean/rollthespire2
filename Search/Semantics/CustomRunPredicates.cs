using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

internal static class CustomRunPredicates
{
    internal static bool GivesCards(string id) => id is "DRAFT" or "SEALED_DECK" or "ALL_STAR" or "SPECIALIZED" or "INSANITY";
    internal static bool HasOpeningSource(CustomRunSearchConfig? config, CustomOpeningCardGoal goal) =>
        config?.Modifiers.Any(m => goal.Source is null ? GivesCards(m.Id) : m.Id == goal.Source) == true;
    internal static bool Active(SearchQuery q) => q.CustomRun != null || HasCustomTargets(q) ||
        q.Players.Any(p => HasCustomTargets(p.Conditions));
    // An unmodified Standard or Dread lobby still owns its projected world and saved identity.
    // Ordinary filters can operate on that world without simulating a modifier.
    internal static bool RequiresCustomFilters(SearchQuery q) =>
        q.CustomRun is { Modifiers.Length: > 0 } ||
        HasCustomTargets(q) || q.Players.Any(p => HasCustomTargets(p.Conditions));
    private static bool HasCustomTargets(SearchQuery q) => q.CustomOpeningCardGoals is { Length: > 0 } || q.CombatRelicRewards != null;

    // The same ordered modifier hooks run in Standard and Dread. Admission
    // of a complete query also checks the Dread setup for every seat.
    internal static string? Unsupported(CustomRunSearchConfig? config)
    {
        if (config is null) return null;
        if (!string.Equals(config.BaseMode, "Standard", StringComparison.OrdinalIgnoreCase) && !DreadSearchRules.IsDread(config))
            return "CustomRun.UnsupportedMode:" + config.BaseMode;
        return config.Modifiers.FirstOrDefault(m => !PredictorSeedState.KnownModifier(m.Id)) is { } unknown
            ? "CustomRun.UnsupportedModifier:" + unknown.Id : null;
    }

    internal static SearchQueryEvaluation? Admission(CompiledSearch compiled)
    {
        var config = compiled.NormalizedQuery.CustomRun;
        if (DreadSearchRules.IsDread(config)) return DreadSearchRules.Check(compiled);
        return Unsupported(config) is { } issue ? SearchQueryEvaluation.Unsupported(issue) : null;
    }

    internal static void Validate(SearchQuery q)
    {
        foreach (var goal in q.CustomOpeningCardGoals ?? [])
            if (goal == null || goal.Source != null && !GivesCards(goal.Source) ||
                goal.CandidatesOnly && goal.Source is not ("DRAFT" or "SEALED_DECK") || goal.Cards == null ||
                goal.MinimumRare < 0 || goal.Cards.Length == 0 && goal.MinimumRare == 0 ||
                goal.Cards.Any(c => c == null || !c.Card.IsValid || c.Card.Category != "CARD" || c.Minimum <= 0) ||
                goal.Cards.Select(c => c.Card).Distinct().Count() != goal.Cards.Length)
                throw new ArgumentException("CustomRun.InvalidOpeningGoal");
        if (q.CombatRelicRewards is { } r && (r.Count is < 1 or > 6 || !Enum.IsDefined(r.OrderMode) ||
            r.Slots == null || r.Slots.Length != r.Count || !r.Slots.Any(k => k.HasValue) ||
            r.Slots.Any(k => k is { } key && (!key.IsValid || key.Category != "RELIC"))))
            throw new ArgumentException("CustomRun.InvalidCombatRelics");
    }

    internal static string? Conflict(CompiledSearch compiled)
    {
        var q = compiled.NormalizedQuery;
        var config = q.CustomRun;
        if (!Active(q) || Unsupported(config) != null) return null;
        bool replacesNeow = config?.ReplacesNeow == true;
        foreach (var seat in q.Players.Select(p => p.Conditions).Prepend(q))
        {
            if (config != null && RequiresRemovedBagRelic(seat, config)) return "CustomRun.RemovedBagRelic";
            if (config?.ClearsStarterDeck == true && (seat.AncientBranches.GroupBy(b => b.Act).Any(group => group.All(b =>
                b.AncientKey.Entry == "DARV" && b.OptionAny.Count > 0 && b.OptionAny.All(k => k.Entry == "PANDORAS_BOX"))) ||
                seat.TransformationAggregate is { UsesAncient: true, AncientSource: TransformationAncientSource.PandorasBox }))
                return "CustomRun.DarvPandoraUnavailable";
            if (seat.CustomOpeningCardGoals?.Any(g => !HasOpeningSource(config, g)) == true)
                return "CustomRun.OpeningSourceUnavailable";
            if (seat.CombatRelicRewards != null && config?.Has("VINTAGE") != true)
                return "CustomRun.CombatRelicsRequireVintage";
            if (config?.Has("VINTAGE") == true && (seat.CombatCardRewards is { IsEmpty: false } ||
                seat.CombatCardExclusion is { IsEmpty: false, Mode: CombatCardCollectionMode.AnyOffered }))
                return "CustomRun.VintageReplacesCards";
            if (replacesNeow && (seat.OpeningRoute != null || seat.OpeningRouteRelicRequirement != null ||
                seat.StructuredOpeningEffects.Count > 0 || seat.LegacyNeow.NeowRelics.Any.Count > 0 ||
                seat.LegacyNeow.NeowRelics.All.Count > 0 || seat.TransformationAggregate?.UsesNeow == true ||
                TransformationAggregateCondition.HasLegacyNeow(seat.LegacyNeow with { NeowRelics = ModelKeySetFilter.Empty })))
                return "CustomRun.OrdinaryOpeningUnavailable";
        }
        if (replacesNeow && q.Players.Any(p => p.SelectedOption != null || p.Results.Count > 0 || p.Offers.Any.Count > 0 || p.Offers.All.Count > 0))
            return "CustomRun.OrdinaryOpeningUnavailable";
        return null;
    }

    private static bool RequiresRemovedBagRelic(SearchQuery q, CustomRunSearchConfig config)
    {
        bool Removed(ModelKey key) => !config.AllowsBagRelic(key);
        bool ContainsRemoved(IEnumerable<ModelKey?> slots) => slots.OfType<ModelKey>().Any(Removed);
        return q.MerchantRelicConditions.Any(c => Removed(c.TargetRelicKey)) ||
            q.RelicShopSequenceConditions.Any(c => ContainsRemoved(c.Slots.Take(c.Count))) ||
            q.TreasureRelics is { } treasure && ContainsRemoved(treasure.Slots.Take(treasure.Count)) ||
            q.CombatRelicRewards is { } combat && ContainsRemoved(combat.Slots.Take(combat.Count)) ||
            q.RelicSequenceConstraints.Any(c => c.Keys.All.Any(Removed) || c.Keys.Any.Count > 0 && c.Keys.Any.All(Removed));
    }
}
