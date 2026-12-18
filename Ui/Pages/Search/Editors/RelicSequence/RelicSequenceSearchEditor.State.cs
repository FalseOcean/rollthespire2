using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search.Neow;
using RolltheSpire2.Ui.Pages.Search.Relic;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class RelicSequenceSearchEditor
{
    internal bool GuideOpen { get => _guideExpanded; set => _guideExpanded = value; }

    internal bool AdvancedOpen { get => _draft.Builder.Advanced; set => _draft.Builder.Advanced = value; }

    internal bool HasConditions(bool party) => party && SharedChest is not null ||
        (party ? _partyDrafts : _drafts).Values.Any(d => d.Conditions.Count > 0 || d.TreasureSlots.Any(k => k.HasValue));
    internal bool HasPageConditions => TreasurePage
        ? (_party ? SharedChest is not null : _draft.TreasureSlots.Any(key => key.HasValue))
        : _draft.Conditions.Count > 0;

    internal Action ClearConditions(bool party)
    {
        var chest = _partyChest.TreasureSlots;
        if (party) _partyChest.TreasureSlots = new ModelKey?[chest.Length];
        var restore = WorkbenchConditionReset.Swap(party ? _partyDrafts : _drafts, _ => new SeatDraft(),
            replaceActive: (previous, current) => { if (ReferenceEquals(_draft, previous)) _draft = current; });
        return () => { restore(); if (party) _partyChest.TreasureSlots = chest; };
    }

    // A page owns its targets, not the entire seat draft. Keep the chest
    // window, sequence builder and targets on the other tab as authored.
    internal Action ClearPageConditions()
    {
        if (TreasurePage)
        {
            var owner = _party ? _partyChest : _draft;
            var saved = owner.TreasureSlots;
            owner.TreasureSlots = new ModelKey?[saved.Length];
            return () => owner.TreasureSlots = saved;
        }

        var sequence = _draft.Conditions;
        var previous = sequence.ToArray();
        sequence.Clear();
        return () => sequence.AddRange(previous);
    }

    internal int AuthoredConditionCount() => _draft.Conditions.Count + _draft.TreasureSlots.Take(_draft.TreasureCount).Count(k => k.HasValue)
        + (_party ? SharedChest?.Count ?? 0 : 0);
}
