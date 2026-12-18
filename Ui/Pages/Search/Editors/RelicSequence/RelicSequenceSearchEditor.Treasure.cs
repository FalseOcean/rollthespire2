using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Search.Editors;

internal sealed partial class RelicSequenceSearchEditor
{
    internal TreasureRelicSearchCondition? BuildTreasureCondition()
    {
        if (_draft.TreasureStart == 1 && _draft.TreasureCount == 1 &&
            _draft.TreasureOrder == TreasureRelicOrderMode.Ordered && !_draft.TreasureSlots.Any(k => k.HasValue)) return null;
        return new(_draft.TreasureStart, _draft.TreasureCount, _draft.TreasureOrder, _draft.TreasureSlots.ToArray());
    }

    internal TreasureRelicSearchCondition? BuildPartyTreasureCondition(int slot)
    {
        if (!_partyDrafts.TryGetValue(slot, out var draft)) return null;
        var active = _draft;
        try { _draft = draft; return BuildTreasureCondition(); }
        finally { _draft = active; }
    }

    internal TreasureRelicSearchCondition? SharedChest => TreasureRelicSearchCondition.SharedRow(_partyChest.TreasureSlots);

    internal void ImportSharedChest(TreasureRelicSearchCondition? condition)
    {
        Array.Clear(_partyChest.TreasureSlots);
        if (condition is not null)
            for (int i = 0; i < condition.Count; i++) _partyChest.TreasureSlots[i] = condition.Slots[i];
        _partyTreasurePage = condition is { IsEmpty: false } || !_partyDrafts.Values.Any(d => d.Conditions.Count > 0);
    }

    private void RenderPartyChest(Control content, float width, float top)
    {
        bool available = _partyChest.Catalog is { CatalogAvailable: true };
        const float stride = WorkspaceResultTile.TileWidth + 12;
        int columns = Math.Max(1, (int)((width - 32 + 12) / stride));
        int filled = SharedChest?.Count ?? 0;
        // Keep all authored goals visible when the party shrinks. The player
        // can restore a seat or remove a goal without losing the others.
        int cells = filled < Math.Min(_partySize, _partyChest.TreasureSlots.Length) ? filled + 1 : filled;
        for (int i = 0; i < cells; i++)
            AddTreasureSlot(content, i, 16 + i % columns * stride,
                top + i / columns * (WorkspaceResultTile.CompactHeight + 12), active: !Vintage && available);
        float y = top + ((cells + columns - 1) / columns) * (WorkspaceResultTile.CompactHeight + 12) + 6;
        var messages = TreasureMessages(content, width, y);
        if (filled > _partySize) AddTreasureMessage(messages, _text.Get("query.treasure.party.capacity"));
        if (Vintage || !available)
            AddTreasureMessage(messages, _text.Get(Vintage ? "query.treasure.party.vintage" : "query.relic.context.catalog_unavailable"));
        AddTreasureMessage(messages, _text.Get("query.treasure.party.premise")).Name = "TreasurePremise";
    }

    // The font and available width can settle after a tab or language change.
    // Let the actual wrapped lines size the scroll extent and place any warnings.
    private static VBoxContainer TreasureMessages(Control content, float width, float top)
    {
        var messages = new VBoxContainer { Position = new(16, top), Size = new(width - 32, 0) };
        messages.AddThemeConstantOverride("separation", 8);
        content.AddChild(messages);
        void FitMessages() => content.CustomMinimumSize = new(width, top + messages.Size.Y + 12);
        messages.Resized += FitMessages;
        FitMessages();
        return messages;
    }

    private Label AddTreasureMessage(VBoxContainer messages, string value)
    {
        var label = _p.Label(value, 15, secondary: true);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        messages.AddChild(label);
        return label;
    }

    internal void ShowTreasurePage(bool show = true)
    {
        if (TreasurePage == show) return;
        TreasurePage = show;
        Render();
    }

    // Only the saved format uses relative positions. A legacy one-chest draft can
    // hold a dormant second target. Never activate it implicitly on an order change.
    private static int StoredSlot(SeatDraft draft, int chest) =>
        draft.TreasureStart == 2 ? 1 - chest : chest;

    private static void ExpandChests(SeatDraft draft, bool restore)
    {
        if (draft.TreasureCount == 2) return;
        if (!restore) draft.TreasureSlots[1] = null;
        if (draft.TreasureStart == 2) Array.Reverse(draft.TreasureSlots);
        draft.TreasureStart = 1;
        draft.TreasureCount = 2;
        draft.TreasureOrder = TreasureRelicOrderMode.Ordered;
    }

    private void RenderTreasure(Control content, float width, float top)
    {
        bool any = _draft.TreasureCount == 2 && _draft.TreasureOrder == TreasureRelicOrderMode.Unordered;
        bool retained = _draft.TreasureCount == 1 && _draft.TreasureSlots[1].HasValue;
        const float inset = 16, stride = WorkspaceResultTile.TileWidth + 16;
        for (int chest = 0; chest < 2; chest++)
        {
            float x = inset + chest * stride;
            var label = Text(content, _text.Format(any ? "query.treasure.target" : "query.treasure.encounter", chest + 1),
                x, top, WorkspaceResultTile.TileWidth, 16);
            label.Name = "TreasureChestOrdinal" + (chest + 1);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            AddTreasureSlot(content, chest, x, top + 32, active: true);
        }
        float y = top + 32 + WorkspaceResultTile.CompactHeight + 16;
        var mode = Button(content, (any ? "✓  " : "○  ") + _text.Get("query.treasure.any_order"),
            inset, y, stride * 2 - 16, () =>
            {
                ExpandChests(_draft, restore: false);
                _draft.TreasureOrder = any ? TreasureRelicOrderMode.Ordered : TreasureRelicOrderMode.Unordered;
                Render();
            }, any, 36);
        mode.Name = "TreasureOrderMode";
        mode.AddThemeFontSizeOverride("font_size", 16);
        mode.ToggleMode = true;
        mode.ButtonPressed = any;
        if (retained)
        {
            var restore = Button(content, _text.Get("query.treasure.restore"), inset + stride * 2, y, 240,
                () => { ExpandChests(_draft, restore: true); Render(); }, false, 36);
            restore.Name = "TreasureRestore";
            restore.AddThemeFontSizeOverride("font_size", 16);
        }
        y += 48;
        var messages = TreasureMessages(content, width, y);
        AddTreasureMessage(messages, _text.Get(any ? "query.treasure.order.any_caption" : "query.treasure.order.specific_caption"));
        if (HasDuplicateTreasureTargets(_draft))
        {
            var duplicate = AddTreasureMessage(messages, _text.Get("query.treasure.duplicate_targets"));
            duplicate.Name = "TreasureDuplicateTargets";
            duplicate.AddThemeColorOverride("font_color", _p.Error);
        }
        AddTreasureMessage(messages, _text.Get("query.treasure.premise")).Name = "TreasurePremise";
        if (!string.IsNullOrWhiteSpace(_draft.Problem)) AddTreasureMessage(messages, _draft.Problem);
    }

    private void AddTreasureSlot(Control parent, int slot, float x, float y, bool active)
    {
        var draft = _party ? _partyChest : _draft;
        int stored = _party ? slot : StoredSlot(draft, slot);
        if ((!_party && stored >= draft.TreasureCount) || !draft.TreasureSlots[stored].HasValue)
        {
            var add = Button(parent, _text.Get("query.treasure.add_target"), x, y, WorkspaceResultTile.TileWidth,
                () => OpenTreasurePicker(slot), false, WorkspaceResultTile.CompactHeight);
            add.Name = "TreasureChooseTarget" + (slot + 1);
            add.AccessibilityName = _text.Get("picker.any_choose_result");
            add.AddThemeFontSizeOverride("font_size", 15);
            add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
            add.Disabled = !active || draft.Catalog is null || !draft.Catalog.CatalogAvailable;
            return;
        }
        var tile = new WorkspaceResultTile(_p, _icons, _names, _text, draft.TreasureSlots[stored], GameContentKind.Relic,
            () => OpenTreasurePicker(slot), () =>
            {
                draft.TreasureSlots[stored] = null;
                if (draft == _partyChest)
                {
                    Array.Copy(draft.TreasureSlots, slot + 1, draft.TreasureSlots, slot, draft.TreasureSlots.Length - slot - 1);
                    draft.TreasureSlots[^1] = null;
                }
                Render();
            },
            isRequested: active, compact: true, compactWidth: WorkspaceResultTile.TileWidth)
        { Name = "TreasureTargetSlot" + (slot + 1), Position = new(x, y) };
        var choose = tile.GetChild<Button>(0);
        choose.Name = "TreasureChooseTarget" + (slot + 1);
        choose.Disabled = !active || draft.Catalog is null || !draft.Catalog.CatalogAvailable;
        tile.FindChildren("*", "Button", true, false).OfType<Button>().Single(button => button.Text == "×")
            .Name = "TreasureClearTarget" + (slot + 1);
        parent.AddChild(tile);
    }

    private void OpenTreasurePicker(int slot)
    {
        SeatDraft draft = _party ? _partyChest : _draft;
        if (draft.Catalog is null || !draft.Catalog.CatalogAvailable || _party && Vintage) return;
        ModelKey[] candidates = new[] { RelicSequenceKind.Common, RelicSequenceKind.Uncommon, RelicSequenceKind.Rare }
            .SelectMany(draft.Catalog.CandidatesFor).Where(AllowsBagRelic).Distinct(ModelKeyComparer.Instance)
            .Where(key => (!_party || PartyFirstChest.Allowed(key, _allowsCandy)) && !TreasureTargetUsedElsewhere(draft, slot, key)).ToArray();
        _picker.Open(new(candidates, key =>
        {
            // Recheck on acceptance in case the draft changed while the picker was open.
            if (TreasureTargetUsedElsewhere(draft, slot, key)) return;
            if (draft != _partyChest && StoredSlot(draft, slot) >= draft.TreasureCount)
                ExpandChests(draft, restore: false);
            draft.TreasureSlots[draft == _partyChest ? slot : StoredSlot(draft, slot)] = key;
            Render();
        }, _names, _text, _icons,
            key => draft.Catalog.Categories.GetValueOrDefault(key).ToString()));
    }

    private bool TreasureTargetUsedElsewhere(SeatDraft draft, int slot, ModelKey key) =>
        draft.TreasureSlots.Take(draft == _partyChest ? draft.TreasureSlots.Length : draft.TreasureCount)
            .Where((_, index) => index != (draft == _partyChest ? slot : StoredSlot(draft, slot))).Any(other => other is { } value && ModelKeyComparer.Instance.Equals(value, key));

    private static bool HasDuplicateTreasureTargets(SeatDraft draft) => draft.TreasureSlots.Take(draft.TreasureCount)
        .Where(key => key.HasValue).Select(key => key!.Value).GroupBy(key => key, ModelKeyComparer.Instance).Any(group => group.Count() > 1);
}
