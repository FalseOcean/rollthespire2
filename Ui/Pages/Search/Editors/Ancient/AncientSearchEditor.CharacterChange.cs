using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class AncientSearchEditor
{
    internal IReadOnlyList<ModelKey> RemoveUnavailableSelectionsAfterCharacterChange(Func<ModelKey, bool> known)
    {
        if (_draft.Catalog is not { CharacterTargetAuthorityExact: true } catalog) return [];
        var removed = new List<ModelKey>();
        foreach (AncientDraft row in _draft.Modes.SelectMany(mode => mode.Acts.Values).SelectMany(rows => rows))
            if (row.SeaGlassTarget is { } target && known(target) && !catalog.SeaGlassTargetCharacters.Contains(target, ModelKeyComparer.Instance))
            { row.SeaGlassTarget = null; removed.Add(target); }
        return removed;
    }
}
