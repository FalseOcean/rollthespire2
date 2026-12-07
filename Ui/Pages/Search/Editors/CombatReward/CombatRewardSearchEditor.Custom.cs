using Godot;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class CombatRewardSearchEditor
{
    internal Func<CustomRunSearchConfig?> PlayConfig { get; set; } = () => null;
    private ModelKey[] _extraCards = [], _rewardRelics = [];

    private void BindCustomPools(EditorRefreshContext? context)
    {
        _extraCards = []; _rewardRelics = [];
        if (PlayConfig() is not { } config || context == null) return;
        var effects = CustomCharacterCardPoolCapture.Bind(context.Authority, config,
            () => UnlockState.FromSerializable(context.Unlocks)).EffectAuthority;
        if (effects == null) return;
        _extraCards = (effects.OtherCharacterPools ?? []).Concat(effects.CustomCharacterCardPools ?? [])
            .Where(p => config.Modifiers.Any(m => m.Id == "CHARACTER_CARDS" && m.Character == p.CharacterKey.Entry))
            .SelectMany(p => p.Cards).Where(c => c.IsUnlockedInCapturedPool && c.EligibleForPostCombatRewardByPoolMembership &&
                c.Rarity is EffectCardRarity.Common or EffectCardRarity.Uncommon or EffectCardRarity.Rare).Select(c => c.CardKey).Distinct().ToArray();
        _rewardRelics = (effects.OrderedRelicBag ?? []).Where(r => r.Rarity is EffectRelicRarity.Common or
            EffectRelicRarity.Uncommon or EffectRelicRarity.Rare).Select(r => r.RelicKey).Where(config.AllowsBagRelic).Distinct().ToArray();
    }

    internal CombatRelicRewardSequence? ExportRelicCondition(int? partySlot = null)
    {
        var draft = partySlot.HasValue ? _partyDrafts.GetValueOrDefault(partySlot.Value) : _draft;
        if (draft == null || !draft.Relics.Any(k => k.HasValue)) return null;
        return new(draft.RelicRange, draft.RelicsUnordered ? CombatRewardSequenceOrderMode.Unordered : CombatRewardSequenceOrderMode.Ordered,
            draft.Relics.Take(draft.RelicRange).ToArray());
    }

    private void RenderRelicRewards(Control content, float width)
    {
        var draft = _draft;
        Text(content, _english ? "Normal battle relics" : "普通战遗物", 16, 0, width - 32, 20);
        RenderRewardControls(content, width, 36, draft.RelicRange, draft.RelicsUnordered, value => {
            draft.RelicRange = Math.Clamp(value, Math.Max(1, Array.FindLastIndex(draft.Relics, k => k.HasValue) + 1), MaximumBattleRange);
            Render();
        }, unordered => { draft.RelicsUnordered = unordered; Render(); }, "CombatRelicSpecificMode");
        int columns = Math.Max(1, (int)((width - 20) / 144));
        for (int index = 0; index < draft.RelicRange; index++)
        {
            int slot = index;
            float x = 16 + (index % columns) * 144, y = 90 + (index / columns) * 108;
            var label = Text(content, _text.Format(draft.RelicsUnordered ? "query.combat.potions.target" : "query.combat.battle",
                index + 1), x, y, WorkspaceResultTile.TileWidth, 17, true);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            void Choose() => _picker.Open(new(_rewardRelics, key => { draft.Relics[slot] = key; Render(); },
                _names, _text, _icons, _ => "Other"));
            if (draft.Relics[index] is { } key)
                content.AddChild(new WorkspaceResultTile(_p, _icons, _names, _text, key, GameContentKind.Relic, Choose,
                    () => { draft.Relics[slot] = null; Render(); }, compact: true) { Position = new(x, y + 26) });
            else
            {
                var add = Button(content, "+", x, y + 26, WorkspaceResultTile.TileWidth, Choose, false, 64);
                add.Disabled = _rewardRelics.Length == 0;
                add.AccessibilityName = _text.Get("picker.any_choose_result");
                add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
            }
        }
        content.CustomMinimumSize = new(width, 98 + ((draft.RelicRange + columns - 1) / columns) * 108);
        if (draft.Slots.Any(k => k.HasValue))
            AddConflict(content, width, _english ? "Vintage replaces the cards required here" : "已填的卡牌目标与上等好货冲突",
                () => Array.Clear(draft.Slots));
    }

    private void AddConflict(Control content, float width, string message, Action remove)
    {
        float top = content.CustomMinimumSize.Y;
        Text(content, message, 16, top + 5, width - 160, 16, true);
        Button(content, _english ? "Clear targets" : "清除这些目标", width - 134, top, 128, () => { remove(); Render(); }, false);
        content.CustomMinimumSize = new(width, top + 46);
    }
}
