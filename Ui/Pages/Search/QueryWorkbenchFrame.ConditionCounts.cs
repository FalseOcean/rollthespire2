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
        var counts = new (string Id, int Count)[]
        {
            ("neow", UsesCustomOpening ? Goals(GoalSeat).Count(g => g.Source != null && CustomRunPredicates.HasOpeningSource(ActiveCustomRun, g))
                : _neowEditor.AuthoredConditionCount()),
            ("ancient", _ancientEditor.AuthoredConditionCount()),
            ("shop", _shopEditor.AuthoredConditionCount()),
            ("combat", _combatEditor.AuthoredConditionCount()),
            ("events", _eventEditor.AuthoredConditionCount()),
            ("boss", _actInformationEditor.BossVariantConditionCount()),
            ("map", _actInformationEditor.MapConditionCount()),
            ("relics", _relicEditor.AuthoredConditionCount()),
            ("transform", _multiplayer ? 0 : _transformationEditor.AuthoredConditionCount()),
            (ResearchIdeasDomain, _fishingRodDrawResearch ? 1 : 0)
        };
        foreach ((string id, int count) in counts)
        {
            if (!_domainCountLabels.TryGetValue(id, out Label? label)) continue;
            bool paused = id == "combat" && ActiveCustomRun?.PausesCombatRewardFilters == true ||
                id == "transform" && !_multiplayer && ActiveCustomRun?.ClearsStarterDeck == true;
            string value = paused ? _text.Get("query.combat.paused") : count > 0 ? count.ToString() : string.Empty;
            if (id is "combat" or "transform") label.OffsetLeft = paused ? -68 : -40;
            if (label.Text != value) label.Text = value;
            label.Visible = value.Length > 0;
            label.Modulate = _domainButtons[id].Disabled ? new Color(1f, 1f, 1f, .5f) : Colors.White;
        }
    }
}
