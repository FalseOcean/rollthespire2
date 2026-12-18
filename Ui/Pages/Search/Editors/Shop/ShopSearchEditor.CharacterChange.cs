using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class ShopSearchEditor
{
    internal IReadOnlyList<ModelKey> RemoveUnavailableSelectionsAfterCharacterChange(Func<ModelKey, bool> known)
    {
        var removed = new List<ModelKey>();
        void Clear(RowDraft row, IReadOnlyList<ModelKey> pool)
        {
            for (int i = 0; i < row.Slots.Length; i++)
                if (row.Slots[i] is { } key && known(key) && !pool.Contains(key, ModelKeyComparer.Instance))
                { row.Slots[i] = null; removed.Add(key); }
        }
        if (_draft.Cards is { AuthorityExact: true } cards)
        { Clear(_draft.Uncommon, cards.UncommonCandidates); Clear(_draft.Rare, cards.RareCandidates); }
        if (_draft.PotionCatalog is { } stock)
        {
            bool Unavailable(ModelKey key)
            {
                if (!known(key) || stock.ContainsKey(key)) return false;
                removed.Add(key);
                return true;
            }
            _draft.SavedPotions.RemoveAll(c => Unavailable(c.TargetPotionKey));
        }
        if (_draft.Relics is { LaneMappingExact: true } relics)
        {
            Clear(_draft.Relic, relics.CandidatesFor(RelicSequenceKind.Shop));
            if (SupportsOrdinaryRelics)
            {
                bool Unavailable(ModelKey key)
                {
                    if (!known(key) || relics.OrdinaryShopCandidates.Contains(key, ModelKeyComparer.Instance))
                        return false;
                    removed.Add(key);
                    return true;
                }
                _draft.OrdinaryShelf.RemoveAll(Unavailable);
                _draft.OtherShopWindows.RemoveAll(c => Unavailable(c.TargetRelicKey));
            }
        }
        return removed;
    }
}
