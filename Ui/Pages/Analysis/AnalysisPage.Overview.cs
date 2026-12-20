using Godot;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Search.Event;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private readonly EventThumbnailProvider _eventThumbnails = new();
    private readonly EncounterPortraitProvider _encounterPortraits = new();

    private string WorldIssueText(string? issue, string fallback)
    {
        string key = issue?.Split(':', 2)[0] switch
        {
            "AnalysisDomainFailed" => "predictor.analysis.domain_failed",
            "UnknownWorldGenerationHookOrModifier" or "UnsupportedModdedWorldGeneration" => "predictor.world.rules_unknown",
            "MissingActSelectionAuthority" or "MissingSelectedActs" or "MissingActSelectionReplayInputs" or
                "MissingActsByIndexOrder" or "MissingDiscoveredActs" or "ActSelectionGroupIncomplete" => "predictor.world.act_unknown",
            "MissingUnlockedSharedAncientCatalog" or "MissingSharedAncientReferenceIdentity" or
                "MissingUnlockedAncientPool" => "predictor.world.ancient_pool_unknown",
            "MissingRelicInitialization" or "MissingSharedRelicPoolOrder" or "MissingCharacterRelicPoolOrder" or
                "MissingPriorUpFront" => "predictor.world.start_rng_unknown",
            "EncounterDiscoveryContextMissing" => "predictor.encounter_context_missing",
            "MissingEventEpochAuthority" or "MissingEventEpochMembership" => "predictor.world.event_unlock_unknown",
            "UnknownGeneratedRoomEventFilter" => "predictor.world.event_filter_unknown",
            "MissingOpeningAncientCursorAuthority" => "predictor.world.event_start_unknown",
            "MissingActEventSequenceAuthority" or "MissingEventCatalog" or "MissingSharedEventCatalog" or
                "MissingActEventCatalogOrder" or "EventEligibleOrderAlignmentMismatch" or
                "SharedEventCatalogAlignmentMismatch" => "predictor.world.event_order_unknown",
            _ => fallback
        };
        return Text(key);
    }

    private string? SharedRoomIssue => LastFacts?.World?.RoomGenerationIssueCode;

    private ModelKey OverviewActKey(int act) =>
        SeenMap(act) is { } observed && ModelKey.TryParseExact(observed.Act, out var liveAct) ? liveAct :
        LastFacts?.World?.SelectedActs.ElementAtOrDefault(act - 1) is { IsValid: true } selected ? selected :
        _viewModel?.EncounterSequences.FirstOrDefault(a => a.Act == act)?.ActKey ??
        _viewModel?.EventPoolSequenceDomain.Items.FirstOrDefault(a => a.Act == act)?.ActKey ?? ProjectActKey(act);

    // The act_selection stream precedes room generation. Missing later
    // room inputs need not erase a known earlier map.
    private ModelKey ProjectActKey(int act)
    {
        if (LastRequest?.Authority.WorldAuthority?.Beta109Generation is not { } generation ||
            LastFacts?.CanonicalSeed is not { Length: > 0 } seed) return default;
        ulong root = LastRequest.TrustedRootHashInput?.RootHash ?? XxHash64.HashUtf8(seed, 0UL);
        return Beta109WorldSnapshotProjector.TryGetSelectedAct(generation, root, seed, act, out var key)
            ? key : default;
    }

    private void RenderActTab(int index)
    {
        var button = _wbTabs[index]; WClear(button); button.Text = "";
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 5); button.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.OffsetLeft = 9; row.OffsetRight = -9;
        string title = Text(PageKeys[index]);
        if (index < 3 && _wbHasResult && OverviewActKey(index + 1) is { IsValid: true } actKey)
            title += " · " + _contentNames!.Resolve(actKey, GameContentKind.Act);
        var caption = _palette.Label(title, 16);
        caption.ClipText = true;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        caption.SizeFlagsHorizontal = SizeFlags.Fill;
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(caption);
        // Keep the title and previews together; only trim a title when the
        // complete group would exceed its existing full-width tab target.
        void FitCaption()
        {
            if (!IsInstanceValid(button) || button.IsQueuedForDeletion() || !IsInstanceValid(caption) ||
                !IsInstanceValid(row) || row.GetParent() != button) return;
            float textWidth = Mathf.Ceil(caption.GetThemeFont("font").GetStringSize(title,
                fontSize: caption.GetThemeFontSize("font_size")).X);
            float previewWidth = (row.GetChildCount() - 1) * 25;
            float available = Math.Max(0, row.Size.X - previewWidth);
            caption.CustomMinimumSize = new Vector2(Math.Min(textWidth, available), 0);
            UiTooltip.Set(button, textWidth > available ? title : string.Empty);
        }
        row.Resized += FitCaption;
        caption.ThemeChanged += FitCaption;
        Callable.From(FitCaption).CallDeferred();
        button.AccessibilityName = title;
        void Icon(ModelKey key, GameContentKind kind, IconVariant variant)
        {
            row.AddChild(new TextureRect { Texture = _icons.Resolve(key, kind, variant).Texture,
                CustomMinimumSize = new Vector2(20, 20), SizeFlagsVertical = SizeFlags.ShrinkCenter,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore });
        }
        if (!_wbHasResult || _viewModel is null) return;
        if (index == 3)
        {
            foreach (var entry in _viewModel.RelicSequenceDomain.Items.FirstOrDefault(l => l.Kind == RelicSequenceKind.Shop)?.Entries.OrderBy(e => e.Position).Take(3) ?? [])
                Icon(entry.RelicDisplay.ModelKey, GameContentKind.Relic, IconVariant.Small);
            return;
        }
        if (index == 0 && !HasCustomCombatRewards)
            foreach (var choice in _viewModel.NeowChoices.OrderBy(c => c.SlotIndex)) Icon(choice.RelicKey, GameContentKind.Relic, IconVariant.Small);
        else if (index > 0)
        {
            var ancient = _viewModel.AncientDomain.Items.FirstOrDefault(a => a.Act == index + 1);
            if (ancient?.AncientDisplay.ModelKey is { IsValid: true } key) Icon(key, GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon);
        }
        foreach (var boss in _viewModel.BossDomain.Items.Where(b => b.Act == index + 1).OrderBy(b => b.Ordinal))
            Icon(boss.BossDisplay.ModelKey, GameContentKind.Encounter, IconVariant.WorldCompendiumBossIcon);
    }

    private readonly HashSet<(int Act, bool Elite)> _expandedEncounters = [];

    private Button QueueTile(Control art, int ordinal, string name)
    {
        var tile = _palette.Button("");
        tile.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        tile.CustomMinimumSize = new Vector2(0, 53);
        tile.AccessibilityName = $"{ordinal}. {name}";
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 7);
        tile.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.OffsetLeft = 6; row.OffsetRight = -6;
        art.MouseFilter = MouseFilterEnum.Ignore;
        art.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(art);
        var column = WColumn();
        column.MouseFilter = MouseFilterEnum.Ignore;
        column.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        column.AddThemeConstantOverride("separation", 0);
        row.AddChild(column);
        foreach (var label in new[] { _palette.Label(ordinal.ToString("D2"), 12, secondary: true), _palette.Label(name, 15) })
        {
            label.MouseFilter = MouseFilterEnum.Ignore;
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            column.AddChild(label);
        }
        return tile;
    }

    private Control WQueueTile(ModelKey encounter, bool elite, int ordinal, string name)
    {
        var artwork = new TextureRect { Texture = VerticalMapView.ResolveRoomIcon(elite ? MapPointType.Elite : MapPointType.Monster),
            CustomMinimumSize = new Vector2(52, 42), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        var tile = QueueTile(artwork, ordinal, name);
        tile.Name = "Encounter" + ordinal;
        UiTooltip.BindPreview(tile, tile.AccessibilityName);
        tile.Ready += async () =>
        {
            var texture = await _encounterPortraits.Get(encounter);
            if (texture is not null && IsInstanceValid(artwork) && artwork.IsInsideTree()) artwork.Texture = texture;
        };
        return tile;
    }

    private Button WEventTile(EventPoolSequenceEntryViewModel entry)
    {
        var artwork = new EventThumbnailView(_eventThumbnails.Resolve(entry.EventDisplay.ModelKey),
            new Vector2(41, 41), EventThumbnailPresentation.PickerSquareCrop);
        var tile = QueueTile(artwork, entry.Ordinal, entry.EventDisplay.DisplayName);
        UiTooltip.BindPreview(tile, entry.EventDisplay.DisplayName, () => EventPreview(entry));
        return tile;
    }

    private VBoxContainer? _combatSurface;
    private Control? _eliteQueueSurface, _normalQueueSurface;

    private void UpdateCombatQueueVisibility(int act)
    {
        if (_combatSurface is null || !IsInstanceValid(_combatSurface)) return;
        bool visible = !_inspectedEvents[act - 1].IsValid;
        if (IsInstanceValid(_eliteQueueSurface)) _eliteQueueSurface!.Visible = visible;
        if (IsInstanceValid(_normalQueueSurface)) _normalQueueSurface!.Visible = visible;
    }

    private void PopulateCombatDetails(int act)
    {
        if (_combatSurface is null || !IsInstanceValid(_combatSurface) || !_combatSurface.IsInsideTree()) return;
        var body = _combatSurface; WClear(body);
        ShowWorldGoals(body, act);
        var overview = new HBoxContainer { Name = "CombatOverview" };
        overview.AddThemeConstantOverride("separation", 12);
        body.AddChild(overview);
        var bosses = new VBoxContainer { CustomMinimumSize = new(act == 3 ? 315 : 230, 0) };
        bosses.AddThemeConstantOverride("separation", 5);
        overview.AddChild(bosses);
        var actBosses = _viewModel!.BossDomain.Items.Where(b => b.Act == act).OrderBy(b => b.Ordinal).ToArray();
        var bossTitle = WLabel(Text("predictor.boss"), true);
        bossTitle.AutowrapMode = TextServer.AutowrapMode.Off;
        bossTitle.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        bossTitle.CustomMinimumSize = new(0, 38);
        bosses.AddChild(bossTitle);
        // RoomSet.DominionBoss selects the second boss when present.
        // An incomplete final pair must not label its first boss.
        bool expectsSecond = actBosses.Any(b => b.Ordinal == 2) ||
            LastRequest?.Ascension >= 10 && LastFacts?.World?.SelectedActs.Count == act;
        if (actBosses.Length == 0 || expectsSecond && actBosses.All(b => b.Ordinal != 2))
            bosses.AddChild(WNote(WorldIssueText(_viewModel.BossDomain.IssueCode, actBosses.Length == 0
                ? "predictor.world.boss_unknown" : "predictor.world.second_boss_unknown")));
        // Journey has two separate destinations with long encounter names.
        BoxContainer bossIdentities = OverviewActKey(act).Entry == "THINGS_JOURNEY"
            ? new VBoxContainer() : new HBoxContainer();
        bossIdentities.Name = "BossIdentities";
        bossIdentities.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bossIdentities.AddThemeConstantOverride("separation", 6); bosses.AddChild(bossIdentities);
        for (int index = 0; index < actBosses.Length; index++)
        {
            var boss = actBosses[index];
            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 6); bossIdentities.AddChild(row);
            if (actBosses.Length > 1)
            {
                var number = WLabel($"{index + 1}.");
                number.AutowrapMode = TextServer.AutowrapMode.Off;
                number.SizeFlagsHorizontal = SizeFlags.Fill;
                row.AddChild(number);
            }
            bool dominion = HasDreadWorld && boss.Ordinal == (expectsSecond ? 2 : 1) &&
                boss.IdentityPrecision == Core.Prediction.PredictionPrecision.Exact;
            string title = dominion ? _uiText!.Format("predictor.dread.dominion", boss.BossDisplay.DisplayName)
                : boss.BossDisplay.DisplayName;
            row.AddChild(WObject(boss.BossDisplay.ModelKey, GameContentKind.Encounter, title, 38));
        }
        var eliteColumn = WColumn(); eliteColumn.Name = "EliteQueueSection";
        overview.AddChild(new VSeparator());
        overview.AddChild(eliteColumn);
        var normalColumn = WColumn(); normalColumn.Name = "NormalQueueSection"; body.AddChild(normalColumn);
        _eliteQueueSurface = eliteColumn; _normalQueueSurface = normalColumn;
        UpdateCombatQueueVisibility(act);
        if (act == 3 && OverviewActKey(act).Entry == "THINGS_JOURNEY" &&
            LastFacts?.World?.TrainSeed is { } root &&
            LastRequest?.Authority.WorldAuthority?.Beta109Generation?.OrderedActCatalog
                .FirstOrDefault(a => a.ActKey.Entry == "THINGS_JOURNEY")?.Train is { } train)
        {
            var rail = WColumn();
            rail.Name = "JourneyTrainQueues";
            body.AddChild(rail);
            WTitle(rail, "predictor.train.title");
            rail.AddChild(WNote(Text("query.encounter.train_hint")));
            void Line(string key, IEnumerable<ModelKey> keys, GameContentKind kind)
            {
                var names = keys.Select((k,i) => $"{i + 1}. {_contentNames!.Resolve(k, kind)}").ToArray();
                if (names.Length > 0) rail.AddChild(WLabel(Text("query.encounter.kind." + key) + "  " + string.Join("   ", names)));
            }
            Line("TrainEvent", train.EventOrder(root), GameContentKind.Event);
            Line("TrainNormal", train.Encounters(root, false).Take(Math.Max(5, train.Normal.Length)), GameContentKind.Encounter);
            Line("TrainElite", train.Encounters(root, true).Take(Math.Max(5, train.Elite.Length)), GameContentKind.Encounter);
        }
        var sequence = _viewModel.EncounterSequences.FirstOrDefault(a => a.Act == act);
        if (sequence is null || sequence.Normal.Count == 0 && sequence.Elite.Count == 0 &&
            !string.IsNullOrEmpty(sequence.IssueCode))
        {
            WTitle(normalColumn, "predictor.world.encounters");
            normalColumn.AddChild(WNote(WorldIssueText(sequence?.IssueCode ?? SharedRoomIssue, "predictor.world.encounters_unknown")));
            return;
        }
        if (sequence.Precision != RolltheSpire2.Core.Prediction.PredictionPrecision.Exact)
            normalColumn.AddChild(WLabel(Text("predictor.encounter_partial")));
        var header = new HBoxContainer();
        eliteColumn.AddChild(header);
        WTitle(header, "predictor.elite_sequence");
        AddEncounterQueue(eliteColumn, sequence.Elite, act, true, header);
        AddEncounterQueue(normalColumn, sequence.Normal, act, false, header);
    }

    private void AddEncounterQueue(VBoxContainer column, IReadOnlyList<EncounterSequenceEntryViewModel> entries,
        int act, bool elite, HBoxContainer header)
    {
        column.AddThemeConstantOverride("separation", 5);
        if (entries.Count == 0)
        {
            if (!elite) WTitle(column, "predictor.combat_sequence");
            column.AddChild(WNote(Text("predictor.world.queue_empty")));
            return;
        }
        string prefix = elite ? "Elite" : "Normal";
        var expand = WAction("predictor.encounters.show_all");
        expand.Name = prefix + "QueueExpand";
        header.AddChild(expand);
        HSeparator? divider = null;
        if (!elite)
        {
            divider = new HSeparator { Name = "NormalQueueDivider", MouseFilter = MouseFilterEnum.Ignore };
            RolltheSpire2.Ui.Theme.MainPanelTheme.ApplySeparator(divider);
            column.AddChild(divider);
        }
        var tiles = new GridContainer { Name = prefix + "Preview", Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tiles.AddThemeConstantOverride("h_separation", 6);
        tiles.AddThemeConstantOverride("v_separation", 5);
        column.AddChild(tiles);
        var key = (act, elite);
        void Layout()
        {
            int preview = elite ? 3 : 0;
            bool expanded = _expandedEncounters.Contains(key);
            if (divider is not null) divider.Visible = expanded;
            expand.Visible = entries.Count > preview;
            expand.Text = elite ? Text(expanded ? "predictor.collapse" : "predictor.encounters.show_all")
                : Text("predictor.combat_sequence") + (expanded ? " ▴" : " ▾");
            int shown = expanded ? entries.Count : Math.Min(entries.Count, preview);
            tiles.Visible = shown > 0;
            for (int i = tiles.GetChildCount(); i < shown; i++)
            {
                var entry = entries[i];
                tiles.AddChild(WQueueTile(entry.EncounterDisplay.ModelKey, elite, entry.Ordinal, entry.EncounterDisplay.DisplayName));
            }
            for (int i = 0; i < tiles.GetChildCount(); i++) tiles.GetChild<Control>(i).Visible = i < shown;
        }
        expand.Pressed += () => { if (!_expandedEncounters.Remove(key)) _expandedEncounters.Add(key); Layout(); };
        Layout();
    }
}
