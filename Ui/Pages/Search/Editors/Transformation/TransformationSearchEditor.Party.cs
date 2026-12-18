using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class TransformationSearchEditor
{
    // Party searches currently have one personal Darv stream per seat. No
    // opening or event outputs can be added to the group in this mode.
    internal Func<int, TransformationSearchSource, int?>? PartyAutomaticCount { get; init; }
    private bool PartyAncientsOnly => PartyAutomaticCount is not null;

    internal bool HasPartyTakeover(int seat) =>
        _drafts.TryGetValue(seat, out var state) && state.TakenOver.Count > 0;

    internal TransformationEditorStateSnapshot? ExportPartyState(int seat)
    {
        if (!_drafts.TryGetValue(seat, out var state)) return null;
        if (state is { TakenOver.Count: 0, Cards.Count: 0, CardsRareCount: 0, RareCount: 1, Objective: 0 }) return null;
        return ExportEditorState(state);
    }

    internal void ImportPartyState(int seat, TransformationAggregateCondition? condition,
        TransformationEditorStateSnapshot? saved)
    {
        if (condition is { IsAncientOnly: false }) throw new InvalidOperationException("integration.load_shape");
        var state = new SeatDraft();
        if (saved is not null)
        {
            ImportEditorState(state, saved);
        }
        else if (condition is not null && (condition.Predicate != TransformationAggregatePredicate.ContainsMultiset ||
            condition.ResultRequirements.Any(r => r.Predicate != TransformationAggregatePredicate.ContainsMultiset)))
        {
            // A portable share has no editor state. Named cards can be
            // restored on the gift itself. Rarity requires a takeover.
            ImportCondition(state, condition);
            state.PandoraCountOverride = null; // the source page owns its quantity
            state.SingleCombination = true;
        }

        if (state.AdditionalGroups.Count > 0 || state.PandoraCountOverride.HasValue ||
            state.TakenOver.Any(id => !TransformationSearchSource.IsAncientId(id)) ||
            state.KnownSources.Values.Any(source => TransformationSearchSource.AncientSourceId(source.Identity) != source.Id ||
                source.AncientAct is not (2 or 3)) ||
            state.Cards.Any(key => !key.IsValid || key.Category != "CARD"))
            throw new InvalidOperationException("integration.load_shape");
        _drafts[seat] = state;
        if (_seat == seat) _draft = state;
    }

    internal int PartyConditionCount(int seat, IEnumerable<string> declared) =>
        _drafts.TryGetValue(seat, out var state) && HasResultTarget(state) &&
        state.TakenOver.Overlaps(declared) ? 1 : 0;

    internal TransformationAggregateCondition? ExportPartyCondition(int seat, SearchQuery query,
        IReadOnlyList<AncientTransformationResult> local, AncientSearchEditor gifts,
        Func<TransformationSearchSource, int?> automaticCount, PandoraRewardOpening opening)
    {
        if (!_drafts.TryGetValue(seat, out var state) || state.TakenOver.Count == 0)
            return PartyAncientCondition(query, local, automaticCount, opening);
        var active = gifts.DeclaredTransformationSourceIds().Where(state.TakenOver.Contains).ToArray();
        if (active.Length == 0) return PartyAncientCondition(query, local, automaticCount, opening);
        return ComposeCondition(query, local, automaticCount, [(state, active)], gifts.TransformationSources().ToArray(),
            null, state.ExplicitRequirements, opening);
    }
}
