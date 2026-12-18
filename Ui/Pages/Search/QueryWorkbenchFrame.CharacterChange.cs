using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private void ChangeCharacter(ModelKey character)
    {
        if (character == (_multiplayer ? _seatCharacters[_seat] : _soloCharacter)) return;
        MarkSearchContextManual();
        RefreshRunConfiguration();
        if (_multiplayer) _seatCharacters[_seat] = character;
        else _soloCharacter = character;
        UpdateSeatReadLabels();
        // Explicit user edit only. Restore, catalog refresh and seat navigation
        // retain authored choices and never acquire deletion authority.
        if (!RefreshEditorContexts(render: false))
        {
            UpdateDraftStatus();
            return;
        }
        // Use the same positive identities as preset restore, never the live
        // installation's model lists when editing a versioned ordinary snapshot.
        var content = CompatibleSearch ? RuntimeAuthorityEnvironment.Current.Authority
            : _ordinarySearchData?.RuntimeAuthority;
        Func<ModelKey, bool> known = content is null
            ? static _ => false : SearchPresetCompatibilityResolver.KnownContent(content);
        var removed = new List<ModelKey>();
        removed.AddRange(_neowEditor.RemoveUnavailableSelectionsAfterCharacterChange(known));
        removed.AddRange(_combatEditor.RemoveUnavailableSelectionsAfterCharacterChange(known));
        removed.AddRange(_relicEditor.RemoveUnavailableSelectionsAfterCharacterChange(known));
        removed.AddRange(_shopEditor.RemoveUnavailableSelectionsAfterCharacterChange(known));
        removed.AddRange(_ancientEditor.RemoveUnavailableSelectionsAfterCharacterChange(known));
        if (!_multiplayer && _neowEditor.TryCharacterChangeTransformationCandidates(0, out var candidates))
            removed.AddRange(_transformationEditor.RemoveUnavailableNeowTargetsAfterCharacterChange(candidates, known));
        RefreshEditorContexts();
        UpdateDraftStatus();
        if (removed.Count > 0)
        {
            var names = RuntimeGameContentNameResolver.Create(_language);
            string Describe(ModelKey key) => names.Resolve(key, key.Category switch
            {
                "CARD" => GameContentKind.Card, "POTION" => GameContentKind.Potion,
                "CHARACTER" => GameContentKind.Character, _ => GameContentKind.Relic
            });
            ReceiptText(_text.Format("query.context.character_removed", string.Join(" · ",
                removed.Distinct(ModelKeyComparer.Instance).Select(Describe))));
        }
    }
}
