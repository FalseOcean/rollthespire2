using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class CombatRewardSearchEditor
{
    internal IReadOnlyList<ModelKey> RemoveUnavailableSelectionsAfterCharacterChange(Func<ModelKey, bool> known)
    {
        if (PlayConfig()?.PausesCombatRewardFilters == true || !_draft.CardSupportKnown ||
            _catalog is not { CardSupportProofAvailable: true } catalog) return [];
        var removed = new List<ModelKey>();
        for (int i = 0; i < _draft.Slots.Length; i++)
            if (_draft.Slots[i] is { } key && known(key) && !catalog.CardCandidates.Contains(key, ModelKeyComparer.Instance))
            { _draft.Slots[i] = null; removed.Add(key); }
        return removed;
    }
}
