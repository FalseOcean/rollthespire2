using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Pages.Analysis;

// Consume the comparison for the selected seat once, together with the
// prediction it belongs to. A typed or adjacent seed has no inherited goals.
internal readonly record struct AnalysisPageGoals(RewardSearchGoal? Rewards, SearchDisposition Verdict,
    ShopSearchGoals? Shop, AncientTransformGoal? Transform, EventSearchGoals? Events,
    RelicSearchGoals? Relics, UnknownSearchGoal? Unknown, WorldSearchGoals? World, AncientOfferGoals? Offers,
    MapSearchGoals? Map);

internal sealed partial class AnalysisPage
{
    private AnalysisPageGoals _pendingGoals, _searchGoals;

    internal void SetSearchTargets(AnalysisPageGoals goals) => _pendingGoals = goals;

    private void BindSearchGoals()
    {
        var previous = _searchGoals;
        _searchGoals = _pendingGoals;
        _pendingGoals = default;
        if (!ReferenceEquals(previous.Map, _searchGoals.Map)) _mapComparison = null;
        if (!ReferenceEquals(previous.Unknown, _searchGoals.Unknown))
        {
            _unknownJuzuOverride = null;
            _revealUnknownGoal = _searchGoals.Unknown is not null && _wbPage == 0 && _searchGoals.Rewards is null && _searchGoals.Events is null;
        }
        if (!ReferenceEquals(previous.World, _searchGoals.World))
        {
            _revealWorldGoal = _searchGoals.World is { } world && _wbPage + 1 == world.FocusAct &&
                (_wbPage > 0 || _searchGoals.Rewards is null) && _searchGoals.Events is null &&
                _searchGoals.Unknown is null && _searchGoals.Transform is null;
        }
    }
}
