using Godot;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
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

    private RuntimeContextAuthoritySnapshot? BindCustomPools(
        EditorRefreshContext? context, CustomRunSearchConfig? config)
    {
        if (config == null || context == null) return context?.Authority;
        var authority = CustomCharacterCardPoolCapture.Bind(context.Authority, config,
            () => UnlockState.FromSerializable(context.Unlocks));
        _draft.RewardRelics = (authority.EffectAuthority?.OrderedRelicBag ?? []).Where(r =>
            r.Rarity is EffectRelicRarity.Common or EffectRelicRarity.Uncommon or EffectRelicRarity.Rare)
            .Select(r => r.RelicKey).Where(config.AllowsBagRelic).Distinct().ToArray();
        return authority;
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
        RenderRewardControls(content, "editor.normal_battle_relics", 0, draft.RelicRange, draft.RelicsUnordered, value => {
            draft.RelicRange = Math.Clamp(value, Math.Max(1, Array.FindLastIndex(draft.Relics, k => k.HasValue) + 1), MaximumBattleRange);
            Render();
        }, unordered => { draft.RelicsUnordered = unordered; Render(); }, "CombatRelicSpecificMode");
        int columns = Math.Max(3, draft.RelicRange);
        float cellWidth = TargetWidth(width, columns);
        for (int index = 0; index < draft.RelicRange; index++)
        {
            int slot = index;
            float x = 16 + index * (cellWidth + SlotGap), y = SlotTop;
            var label = Text(content, _text.Format(draft.RelicsUnordered ? "query.combat.potions.target" : "query.combat.battle",
                index + 1), x, y, cellWidth, 16, true);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            void Choose() => _picker.Open(new(draft.RewardRelics, key => { draft.Relics[slot] = key; Render(); },
                _names, _text, _icons, _ => "Other"));
            if (draft.Relics[index] is { } key)
                content.AddChild(new WorkspaceResultTile(_p, _icons, _names, _text, key, GameContentKind.Relic, Choose,
                    () => { draft.Relics[slot] = null; Render(); }, compact: true, compactWidth: cellWidth) { Position = new(x, y + 30) });
            else
            {
                var add = Button(content, "+", x, y + 30, cellWidth, Choose, false, 64);
                add.Disabled = draft.RewardRelics.Length == 0;
                add.AccessibilityName = _text.Get("picker.any_choose_result");
                add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
            }
        }
        content.CustomMinimumSize = new(width, SlotTop + 30 + WorkspaceResultTile.CompactHeight + 8);
        if (draft.Slots.Any(k => k.HasValue))
            AddConflict(content, width, _text.Get("editor.vintage.card_conflict"),
                () => Array.Clear(draft.Slots));
    }

    private void AddConflict(Control content, float width, string message, Action remove)
    {
        float top = content.CustomMinimumSize.Y;
        Text(content, message, 16, top + 5, width - 160, 16, true);
        Button(content, _text.Get("editor.clear_targets"), width - 134, top, 128, () => { remove(); Render(); }, false);
        content.CustomMinimumSize = new(width, top + 46);
    }
}
