using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Search.Semantics;
using Godot;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private void UpdateDomainCounts()
    {
        UpdateResearchNavigation();
        UpdateResearchIdeasToggle();
        if (_domainCountLabels.Count == 0) return;
        ShowCount("neow", UsesCustomOpening
            ? Goals(GoalSeat).Count(g => g.Source != null && CustomRunPredicates.HasOpeningSource(ActiveCustomRun, g))
            : _neowEditor.AuthoredConditionCount());
        ShowCount("ancient", _ancientEditor.AuthoredConditionCount());
        ShowCount("shop", _shopEditor.AuthoredConditionCount());
        ShowCount("combat", _combatEditor.AuthoredConditionCount(), ActiveCustomRun?.PausesCombatRewardFilters == true);
        ShowCount("events", _eventEditor.AuthoredConditionCount());
        ShowCount("boss", _actInformationEditor.BossVariantConditionCount());
        ShowCount("map", _actInformationEditor.MapConditionCount());
        ShowCount("relics", _relicEditor.AuthoredConditionCount());
        ShowCount("transform", _multiplayer
            ? _partyTransformations.PartyConditionCount(_seat, _ancientEditor.DeclaredTransformationSourceIds())
            : _transformationEditor.AuthoredConditionCount(), ActiveCustomRun?.ClearsStarterDeck == true);
        ShowCount(ResearchIdeasDomain, _fishingRodDrawResearch ? 1 : 0);

        void ShowCount(string id, int count, bool paused = false)
        {
            if (!_domainCountLabels.TryGetValue(id, out Label? label)) return;
            if (!paused && count == 0 && !label.Visible) return;
            string value = paused ? _text.Get("query.combat.paused") : count > 0 ? count.ToString() : string.Empty;
            if (id is "combat" or "transform") label.OffsetLeft = paused ? -68 : -40;
            if (label.Text != value) label.Text = value;
            label.Visible = value.Length > 0;
            label.Modulate = _domainButtons[id].Disabled ? new Color(1f, 1f, 1f, .5f) : Colors.White;
        }
    }
}
