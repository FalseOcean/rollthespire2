using Godot;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private readonly Dictionary<int, CustomOpeningCardGoal[]> _openingGoals = [];
    private ScrollContainer? _customOpeningPanel;
    private readonly HashSet<string> _expandedOffers = [];
    private string? _openingViewStamp;
    private int GoalSeat => _multiplayer ? _seat : -1;
    private CustomOpeningCardGoal[] Goals(int seat) => _openingGoals.GetValueOrDefault(seat) ?? [];
    private CustomOpeningCardGoal[]? ExportGoals(int seat) => Goals(seat) is { Length: > 0 } goals ? goals : null;
    private bool UsesCustomOpening => ActiveCustomRun is { Modifiers.Length: > 0 };

    partial void RefreshCustomConditionControls()
    {
        var custom = UsesCustomOpening;
        if (_domainButtons.TryGetValue("neow", out var tab))
            tab.Text = _text.Get(custom ? "query.custom.opening_title" : "query.domain.neow");
        bool opening = !_showResults && _selectedDomain == "neow";
        _neowEditor.Visible = opening && !custom;
        if (_customOpeningPanel != null && (!GodotObject.IsInstanceValid(_customOpeningPanel) || _customOpeningPanel.GetParent() != this))
            _customOpeningPanel = null;
        if (!opening || !custom)
        {
            _customOpeningPanel?.Hide();
            return;
        }
        if (_customOpeningPanel == null)
        {
            _customOpeningPanel = new() { Name = "CustomOpeningGoals", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            PositionDomainEditor(_customOpeningPanel, research: false);
            AddChild(_customOpeningPanel);
            MoveChild(_customOpeningPanel, _neowEditor.GetIndex() + 1);
            _openingViewStamp = null;
        }
        _customOpeningPanel.Show();
        var config = ActiveCustomRun!;
        var goals = Goals(GoalSeat);
        string stamp = System.Text.Json.JsonSerializer.Serialize(new { config, GoalSeat, goals,
            _language, _expandedOffers, CanChangeConditions });
        if (stamp == _openingViewStamp) return;
        _openingViewStamp = stamp;
        foreach (var old in _customOpeningPanel.GetChildren()) { _customOpeningPanel.RemoveChild(old); old.QueueFree(); }
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12);
        _customOpeningPanel.AddChild(body);
        body.AddChild(_p.Label(_text.Get("query.custom.opening_title"), 26, heading: true));
        var sources = config.Modifiers.Select(m => m.Id).Where(CustomRunPredicates.GivesCards)
            .OrderBy(id => id is "SPECIALIZED" or "ALL_STAR" ? 1 : 0).ToArray();
        if (sources.Length == 0)
        {
            body.AddChild(_p.Label(_text.Get("query.custom.opening_no_cards"), 16, secondary: true));
            return;
        }
        if (config.Has("HOARDER")) body.AddChild(_p.Label(_text.Get("query.custom.hoarder_copies"), 16, secondary: true));
        foreach (string source in sources)
        {
            var section = OpeningSection(body);
            section.Name = "OpeningSource_" + source;
            var header = new HFlowContainer();
            header.AddThemeConstantOverride("h_separation", 16);
            section.AddChild(header);
            header.AddChild(_p.Label(SourceName(source), 20, heading: true));
            header.AddChild(_p.Label(_text.Get("query.custom.rule." + source), 16, secondary: true));
            BuildOpeningTargets(section, source, candidates: false);
            if (source is "DRAFT" or "SEALED_DECK")
            {
                bool hasOffers = goals.Any(g => g.Source == source && g.CandidatesOnly);
                if (!hasOffers)
                    GoalButton(section, _text.Get("query.custom.offer_targets"), () =>
                    {
                        if (!_expandedOffers.Remove(source)) _expandedOffers.Add(source);
                        RefreshCustomConditionControls();
                    }, "OpeningOfferToggle");
                if (hasOffers || _expandedOffers.Contains(source))
                    BuildOpeningTargets(section, source, candidates: true);
            }
        }
        if (goals.Any(g => g.Source is null))
            body.AddChild(_p.Label(_text.Get("query.custom.legacy_combined_paused"), 16, secondary: true));
    }

    private void BuildOpeningTargets(VBoxContainer section, string source, bool candidates)
    {
        var matches = Goals(GoalSeat).Where(g => g.Source == source && g.CandidatesOnly == candidates).ToArray();
        if (matches.Length == 0) BuildOpeningTargetRow(section, source, candidates, null);
        else foreach (var goal in matches) BuildOpeningTargetRow(section, source, candidates, goal);
    }

    private void BuildOpeningTargetRow(VBoxContainer section, string source, bool candidates, CustomOpeningCardGoal? previous)
    {
        var goal = previous ?? new(source, candidates, []);
        var group = new VBoxContainer { Name = candidates ? "OfferedTargets" : "TakeTargets" };
        section.AddChild(group);
        var header = new HBoxContainer();
        group.AddChild(header);
        header.AddChild(_p.Label(_text.Get(candidates ? "query.custom.offer_targets" : "query.custom.take_targets"), 16, secondary: true));
        if (goal.MinimumRare > 0)
            GoalMinimum(header, _text.Get("query.custom.saved_rare"), goal.MinimumRare,
                n => ReplaceGoal(previous, goal with { MinimumRare = n }));
        var tiles = new HFlowContainer { Name = "OpeningCardTiles" };
        tiles.AddThemeConstantOverride("h_separation", 8);
        tiles.AddThemeConstantOverride("v_separation", 6);
        group.AddChild(tiles);
        var names = RuntimeGameContentNameResolver.Create(_language);
        // Presets from the numeric editor can have very large minima. Only allocate the displayed tiles.
        const int pageSize = 90;
        long total = goal.Cards.Sum(c => (long)c.Minimum);
        void ShowPage(long page)
        {
            foreach (var old in tiles.GetChildren()) { tiles.RemoveChild(old); old.QueueFree(); }
            long skip = page * pageSize;
            int remaining = pageSize;
            foreach (var card in goal.Cards)
            {
                if (skip >= card.Minimum) { skip -= card.Minimum; continue; }
                int count = (int)Math.Min(remaining, card.Minimum - skip);
                for (int i = 0; i < count; i++)
                {
                    tiles.AddChild(new WorkspaceResultTile(_p, _icons, names, _text, card.Card, GameContentKind.Card,
                        CanChangeConditions ? () => PickOpeningCard(source, key => EditCopy(card.Card, key)) : null,
                        () => EditCopy(card.Card, null), allowClear: CanChangeConditions, compact: true, compactWidth: WorkspaceResultTile.TileWidth));
                }
                skip = 0;
                remaining -= count;
                if (remaining == 0) break;
            }
            if (CanChangeConditions)
            {
                var add = _p.Button(_text.Get("query.custom.opening_add_card"));
                add.Name = "CustomOpeningAddCard";
                add.CustomMinimumSize = new(WorkspaceResultTile.TileWidth, WorkspaceResultTile.CompactHeight);
                add.AddThemeFontSizeOverride("font_size", 15);
                add.AddThemeStyleboxOverride("normal", _p.EmptySlotBox());
                add.Pressed += () => PickOpeningCard(source, key => EditCopy(null, key));
                tiles.AddChild(add);
            }
        }
        if (total > pageSize)
        {
            long pages = (total - 1) / pageSize + 1;
            var pager = new SpinBox { MinValue = 1, MaxValue = pages, Value = 1, Suffix = "/ " + pages,
                AccessibilityName = _text.Get("query.custom.target_page"), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
            group.AddChild(pager);
            pager.ValueChanged += n => ShowPage((long)n - 1);
        }
        ShowPage(0);

        void EditCopy(ModelKey? before, ModelKey? after)
        {
            if (before == after) return;
            var cards = goal.Cards.ToList();
            int insertAt = cards.Count;
            if (after.HasValue && cards.Any(c => c.Card == after && c.Minimum == int.MaxValue)) return;
            if (before.HasValue)
            {
                int index = cards.FindIndex(c => c.Card == before);
                var old = cards[index];
                if (old.Minimum == 1) cards.RemoveAt(index);
                else cards[index] = old with { Minimum = old.Minimum - 1 };
                insertAt = old.Minimum == 1 ? index : index + 1;
            }
            if (after is { } key)
            {
                int index = cards.FindIndex(c => c.Card == key);
                if (index < 0) cards.Insert(insertAt, new(key, 1));
                else cards[index] = cards[index] with { Minimum = cards[index].Minimum + 1 };
            }
            ReplaceGoal(previous, goal with { Cards = cards.ToArray() });
        }
    }

    private VBoxContainer OpeningSection(Control parent)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var background = _p.ContentBox();
        background.ContentMarginTop = background.ContentMarginBottom = 16;
        panel.AddThemeStyleboxOverride("panel", background);
        parent.AddChild(panel);
        var section = new VBoxContainer();
        section.AddThemeConstantOverride("separation", 12);
        panel.AddChild(section);
        return section;
    }

    private string SourceName(string id) => (_language == "zh", id) switch
    {
        (true, "DRAFT") => "选牌", (true, "SEALED_DECK") => "现开套牌", (true, "INSANITY") => "精神错乱",
        (true, "ALL_STAR") => "全明星", (true, "SPECIALIZED") => "专精",
        _ => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant())
    };

    private void GoalButton(Control parent, string label, Action click, string? name = null)
    {
        var button = _p.Button(label, primary: true);
        if (name is not null) button.Name = name;
        button.CustomMinimumSize = new(0, 36);
        button.AddThemeFontSizeOverride("font_size", 16);
        button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin; button.Disabled = !CanChangeConditions;
        button.Pressed += click; parent.AddChild(button);
    }

    private void GoalMinimum(Control parent, string label, int minimum, Action<int> write)
    {
        var row = new HBoxContainer(); parent.AddChild(row);
        row.AddChild(_p.Label(label, 16, true));
        AddGoalQuantity(row, minimum, write);
        GoalButton(row, _language == "zh" ? "移除" : "Remove", () => write(0));
    }

    private void AddGoalQuantity(Control row, int minimum, Action<int> write)
    {
        var spin = new SpinBox { MinValue = 1, MaxValue = Math.Max(999, minimum), Value = minimum,
            Editable = CanChangeConditions, CustomMinimumSize = new(84, 32) };
        row.AddChild(spin);
        spin.ValueChanged += n => write((int)n);
    }

    private void PickOpeningCard(string source, Action<ModelKey> selected)
    {
        using var observation = _editorInputs.Observe(_runtime);
        if (ActiveEditorContext() is not { } seat || CurrentCustomRun is not { } config) return;
        var effects = CustomCharacterCardPoolCapture.Bind(seat.Authority, config, () => UnlockState.FromSerializable(seat.Unlocks)).EffectAuthority;
        if (effects == null) return;
        var cards = new List<NeowEffectCardSnapshot>((source == "ALL_STAR" ? effects.ColorlessRewardPool : effects.CharacterRewardPool) ?? []);
        if (source is "DRAFT" or "SEALED_DECK")
            foreach (var pool in (effects.OtherCharacterPools ?? []).Concat(effects.CustomCharacterCardPools ?? []))
                if (config.Modifiers.Any(m => m.Id == "CHARACTER_CARDS" && m.Character == pool.CharacterKey.Entry)) cards.AddRange(pool.Cards);
        int players = seat.Authority.PlayersCount;
        var available = cards.Where(c => c.IsUnlockedInCapturedPool && c.EligibleForPostCombatRewardByPoolMembership &&
            (players > 1 || !c.IsMultiplayerOnly) && c.Rarity is EffectCardRarity.Common or EffectCardRarity.Uncommon or EffectCardRarity.Rare)
            .DistinctBy(c => c.CardKey).ToArray();
        var keys = available.Select(c => c.CardKey).ToArray();
        var metadata = CardPickerMetadataCapture.FromAuthority(effects, seat.Authority.Character.CharacterKey);
        var cardContext = new CardPickerContext(keys, metadata, true, "custom-opening");
        _objectPicker.Open(new(keys, selected, RuntimeGameContentNameResolver.Create(_language), _text, _icons,
            _ => "Other", cardContext, available.Where(c => c.IsMultiplayerOnly).Select(c => c.CardKey).ToHashSet(ModelKeyComparer.Instance), players));
    }

    private void ReplaceGoal(CustomOpeningCardGoal? old, CustomOpeningCardGoal current)
    {
        var rows = Goals(GoalSeat).ToList();
        int index = old == null ? -1 : rows.IndexOf(old);
        if (index >= 0 && current.Cards.Length == 0 && current.MinimumRare == 0) rows.RemoveAt(index);
        else if (index >= 0) rows[index] = current;
        else rows.Add(current);
        _openingGoals[GoalSeat] = rows.ToArray();
        GoalEdited();
    }

    private void GoalEdited()
    {
        RefreshCustomConditionControls(); UpdateDomainCounts(); UpdateDraftStatus(); SaveDraft();
    }
}
