using System.Runtime.CompilerServices;
using System.Text.Json;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal static partial class ProductionExactSearchEvaluator
{
    private sealed record CustomEvaluationParts(SearchModel? Other, bool NeedsOpening, SearchQueryEvaluation? Admission = null);
    private static readonly ConditionalWeakTable<SearchModel, CustomEvaluationParts> CustomParts = new();

    private static ProductionExactSearchResult EvaluateCustomRun(SearchModel model, TrustedRootHashInput input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var parts = CustomParts.GetValue(model, PrepareCustomParts);
        if (parts.Admission is { } admission) return new(null, null, model.Authority, admission, admission.FailureCode);
        var other = parts.Other == null
            ? new ProductionExactSearchResult(null, null, model.Authority, SearchQueryEvaluation.Match(), "")
            : Evaluate(parts.Other, input, token);
        if (!parts.NeedsOpening || other.Evaluation.Disposition == SearchDisposition.NoMatch) return other;
        var opening = CustomOpeningSearch.Evaluate(model, input, token);
        var result = CombineIndependentEvaluations(other.Evaluation, opening);
        return other with { Evaluation = result, FailureCode = result.FailureCode };
    }

    private static CustomEvaluationParts PrepareCustomParts(SearchModel model)
    {
        var original = model.CompiledSearch.NormalizedQuery;
        if (CustomRunPredicates.Unsupported(original.CustomRun) is { } unsupported)
            return new(null, false, SearchQueryEvaluation.Unsupported(unsupported));
        if (CustomRunPredicates.Conflict(model.CompiledSearch) is { } conflict)
            return new(null, false, SearchQueryEvaluation.NoMatch(conflict));
        bool replacesOpening = original.CustomRun?.Modifiers.Length > 0;
        bool needsOpening = false;
        SearchQuery Other(SearchQuery q)
        {
            needsOpening |= q.CustomOpeningCardGoals is { Length: > 0 } || q.CombatRelicRewards != null ||
                replacesOpening && q.HasCombatRewardConstraints;
            var rest = q with { CustomRun = null, CustomOpeningCardGoals = null, CombatRelicRewards = null };
            if (!replacesOpening) return rest;
            return rest with { AllowAnyCombatRewardOpening = false, CombatCardRewards = null, CombatPotionRewards = null,
                CombatCardExclusion = null, LegacyCombatRewardConstraints = [], NeowOfferWhitelist = null,
                LegacyNeow = LegacyNeowSemanticConstraints.Empty };
        }
        var remaining = Other(original) with { Players = original.Players.Select(p => p with {
            Conditions = Other(p.Conditions), Offers = replacesOpening ? ModelKeySetFilter.Empty : p.Offers }).ToArray() };
        string empty = JsonSerializer.Serialize(SearchQuery.Empty);
        if (JsonSerializer.Serialize(remaining with { Players = [] }) == empty &&
            remaining.Players.All(p => p.Offers.IsEmpty && p.SelectedOption == null && p.Results.Count == 0 &&
                JsonSerializer.Serialize(p.Conditions) == empty))
            return new(null, needsOpening);
        var compiled = SearchCompiler.Compile(remaining, model.CompiledSearch.Context);
        return new(SearchPreparationCompiler.ForPlayer(model, compiled), needsOpening);
    }
}
