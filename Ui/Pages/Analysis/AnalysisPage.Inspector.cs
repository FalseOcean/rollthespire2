using Godot;
using RolltheSpire2.Ui.Theme;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search.Event;

namespace RolltheSpire2.Ui.Pages.Analysis;

// Predictor-local presentation state.
internal sealed partial class AnalysisPage
{
    private bool _ancientConditionsOpen;
    private VBoxContainer? _ancientSurface;
    private readonly bool[] _allEvents = new bool[3];
    private readonly ModelKey[] _inspectedEvents = new ModelKey[3];
    private string _relicQuery = "";
    private bool _relicNames = true;
    private bool _rewardAssumptionsOpen;

    private WorkbenchHint Teaching(string topic) => new(HintPreferences, topic, WNote(Text(topic)), _uiText!);

    private Label WNote(string text)
    {
        var label = WLabel(text);
        label.AddThemeFontSizeOverride("font_size", 15);
        return label;
    }

    private Button WAction(string key)
    {
        var button = _palette.Button(Text(key));
        button.CustomMinimumSize = new Vector2(0, 34);
        button.AddThemeFontSizeOverride("font_size", 15);
        return button;
    }

    private VBoxContainer WCard(Node parent, string title, bool accented = false, bool compact = false)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var box = accented ? _palette.Box(_palette.ContentSurface, _palette.Selected, 1) : _palette.ContentBox();
        if (compact) MainPanelTheme.SetMargins(box, 12, 5, 12, 5);
        panel.AddThemeStyleboxOverride("panel", box);
        parent.AddChild(panel);
        var column = WColumn(); column.AddThemeConstantOverride("separation", 10);
        panel.AddChild(column);
        if (title.Length > 0) column.AddChild(WLabel(title, true));
        return column;
    }

    internal RolltheSpire2.Ui.Workspace.SearchWorkspace? HintPreferences { get; set; }

    internal Func<int, bool>? HasPartyPickup { get; set; }
    private bool PreviewOnly => HasPartyChest && HasPartyPickup?.Invoke(LastRequest!.PlayerSlotIndex) != true;

    private VBoxContainer ReportSection(string name)
    {
        var section = WCard(_wbCenter, "", compact: true);
        section.Name = name;
        section.AddThemeConstantOverride("separation", 5);
        return section;
    }

    private void RenderOpeningInspector(VBoxContainer choices)
    {
        var choice = _viewModel!.NeowChoices.FirstOrDefault(c => c.RelicKey == _selectedNeowRelicKey);
        var route = _viewModel.NormalCombatRewardDomain.Items.FirstOrDefault(r => r.RouteGroupId == _preferredRewardRouteGroupId);

        AddModelPremise(choices, SeedPredictionDomainSelection.Neow);
        ShowAncientOffers(choices, 1);
        _neowChoiceStrip.Reparent(choices);
        Control? panel = null;
        void BindStrip() => _neowChoiceStrip.Bind(_viewModel.NeowChoices, _selectedNeowRelicKey,
            _preferredOpeningRouteId, Text(Ui1TextKey.MissingIconTooltip),
            !_openingDetailsCollapsed, LastRequest!.PlayersCount > 1, ToggleDetails,
            PreviewOnly ? Text("predictor.opening.preview") : null);
        void ToggleDetails()
        {
            if (panel is null) return;
            _openingDetailsCollapsed = !_openingDetailsCollapsed;
            panel.Visible = !_openingDetailsCollapsed;
            BindStrip();
        }
        BindStrip();
        if (_viewModel.NeowIdentityStatus != SeedDomainEvaluationStatus.Evaluated)
            choices.AddChild(WNote(Text(_viewModel.NeowIdentityIssueCode.StartsWith("AnalysisDomainFailed:", StringComparison.Ordinal)
                ? "predictor.analysis.domain_failed" : _viewModel.NeowIdentityIssueCode == "NonVanillaCatalogUnsupported"
                ? "predictor.neow_offer_rules_unknown" : "predictor.neow_offers_unknown")));
        foreach (string warning in _viewModel.OpeningWarnings) choices.AddChild(WNote(warning));

        if (_viewModel.NeowChoices.Count > 0)
            panel = RenderOpeningIdentity(choices, choice, _preferredOpeningRouteId);
        var rewards = ReportSection("BattleRewardSection");
        var header = RenderRewardHeader(rewards, custom: false, choice?.DisplayName);
        AddModelPremise(rewards, SeedPredictionDomainSelection.NormalCombatRewards);
        if (route is null || route.Battles.Count == 0)
        {
            string reason = _viewModel.NormalCombatRewardDomain.IssueCode switch
            {
                string issue when issue.StartsWith("AnalysisDomainFailed:", StringComparison.Ordinal) => "predictor.analysis.domain_failed",
                string issue when issue.StartsWith("NeowPrerequisite:", StringComparison.Ordinal) => "predictor.rewards_need_neow",
                "MissingSelectedActsForRewardProjection" or "MissingModernStartingActAuthority" or
                    "MissingStable107StartingActAuthority" => "predictor.rewards_need_act",
                _ when choice is not null && NeowChoiceStrip.HasAmbiguousBonesRoutes(choice) &&
                    string.IsNullOrWhiteSpace(_preferredOpeningRouteId) => Ui1TextKey.AnalysisOpeningBonesRoutePrompt,
                _ => "predictor.unavailable"
            };
            rewards.AddChild(WNote(Text(reason)));
            return;
        }
        RenderRewardWindow(header, false, (battles, ordinal) =>
            RenderBattleOutcome(battles, RewardBattle(route, ordinal), ordinal));
    }

    private Control? RenderOpeningIdentity(Node parent, NeowChoiceViewModel? choice, string opening)
    {
        if (choice is null) { parent.AddChild(WNote(Text(Ui1TextKey.AnalysisOpeningSelectRelicPrompt))); return null; }
        if (!NeowPredictedResultPresentationPolicy.HasVisibleResults(choice)) return null;
        var column = WColumn();
        parent.AddChild(column);
        column.AddThemeConstantOverride("separation", 3);
        var binding = choice.OpeningRoutes.FirstOrDefault(r => r.RouteId == opening);
        if (binding is not null && choice.OpeningRoutes.Count > 1 && choice.BonesOutcome is null)
            column.AddChild(WNote(binding.Label));
        var detail = _neowChoiceDetail;
        detail.Reparent(column);
        detail.Bind(choice, opening, Text(Ui1TextKey.MissingIconTooltip),
            route => ApplyOpeningSelection(choice.RelicKey, route), PreviewOnly);
        column.Visible = detail.Visible && !_openingDetailsCollapsed;
        return column;
    }

    private static bool UsesStandardCombatAssumptions(NormalCombatRewardBattleViewModel battle) =>
        battle.Precision == PredictionPrecision.Partial &&
        battle.ConditionalAssumptions.Contains(NormalCombatRewardConditionalAssumption.OpeningRouteContinuationApplied) &&
        battle.ReasonCode is "Beta111DefaultMonsterRewardPipelineSemanticCompatible:opening-route-first-combat"
            or "Beta111DefaultMonsterRewardPipelineSemanticCompatible:consecutive-no-intervening-consumer";

    private string BattlePotionStatus(NormalCombatRewardBattleViewModel battle)
    {
        bool knownGate = battle.Potion.Precision == PredictionPrecision.Exact ||
            battle.Potion.Precision == PredictionPrecision.Partial && UsesStandardCombatAssumptions(battle);
        if (!knownGate) return Text("predictor.design.potion_unknown");
        return Text(battle.Potion.Generated ? "predictor.custom.rewards_known_drop" : "predictor.design.potion_none");
    }

    private DisplayedRewardRow RenderBattleOutcome(Node parent, NormalCombatRewardBattleViewModel? battle, int ordinal,
        IReadOnlyList<PredictorReward>? custom = null, string? customIssue = null, bool unknownPotion = false)
    {
        var block = WColumn(); block.Name = $"Battle{ordinal}Outcome";
        block.AddThemeConstantOverride("separation", 3); parent.AddChild(block);
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 8); block.AddChild(row);
        var summary = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(141, 0), Alignment = BoxContainer.AlignmentMode.End };
        summary.AddThemeConstantOverride("separation", 12);
        var title = WLabel(_uiText!.Format(Ui1TextKey.AnalysisCombatRewardBattleShort, ordinal), true, 16);
        title.SizeFlagsHorizontal = SizeFlags.Fill; title.AutowrapMode = TextServer.AutowrapMode.Off; row.AddChild(title);
        if (battle is null && custom is null) { WEmpty(block); return new(block, null); }
        int? amount = custom?.Sum(reward => reward.GoldAmount) ??
            (battle?.GoldRewards.Count > 0 ? battle.GoldRewards.Sum(g => g.Amount) : (int?)null);
        string gold = amount.HasValue ? _uiText.Format(Ui1TextKey.AnalysisCombatRewardGoldShort, amount) : battle!.GoldLabel;
        var goldLabel = WNote(gold); goldLabel.SizeFlagsHorizontal = SizeFlags.Fill;
        goldLabel.CustomMinimumSize = new Vector2(57, 0);
        goldLabel.HorizontalAlignment = HorizontalAlignment.Right;
        goldLabel.AddThemeColorOverride("font_color", _palette.Color(_palette.Selected));
        goldLabel.Name = "GoldStatus"; goldLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        if (battle is not null && gold != battle.GoldLabel)
        {
            goldLabel.MouseFilter = MouseFilterEnum.Pass;
            UiTooltip.Set(goldLabel, battle.GoldLabel);
        }
        var potion = battle?.Potion.PotionDisplay?.ModelKey ?? custom?.FirstOrDefault(r => r.Kind == PredictorRewardKind.Potion)?.Key;
        if (potion is { } key)
        {
            var icon = new TextureRect { Texture = _icons.Resolve(key, GameContentKind.Potion, IconVariant.Small).Texture,
                CustomMinimumSize = new Vector2(28, 28), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
            icon.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            UiTooltip.BindItem(icon, key, GameContentKind.Potion,
                battle?.Potion.PotionDisplay?.DisplayName ?? _contentNames!.Resolve(key, GameContentKind.Potion));
            summary.AddChild(icon);
        }
        else
        {
            var status = WNote(battle is not null ? BattlePotionStatus(battle) :
                Text(unknownPotion || customIssue == "CustomRun.PotionPoolIncomplete"
                    ? "predictor.custom.rewards_known_drop" : "predictor.design.potion_none"));
            status.Name = "PotionStatus"; status.SizeFlagsHorizontal = SizeFlags.Fill;
            status.HorizontalAlignment = HorizontalAlignment.Center;
            status.AutowrapMode = TextServer.AutowrapMode.Off;
            summary.AddChild(status);
        }
        summary.AddChild(goldLabel);
        if (battle is not null && battle.Precision != PredictionPrecision.Exact && !UsesStandardCombatAssumptions(battle))
            block.AddChild(WNote(_uiText.Format("predictor.design.precision", battle.PrecisionLabel)));
        var rewards = WColumn();
        rewards.AddThemeConstantOverride("separation", 1); row.AddChild(rewards); row.AddChild(summary);
        int groupOrdinal = 0;
        List<ModelKey?[]>? slots = _searchGoals.Rewards is null ? null : [];
        if (custom is not null)
        {
            if (customIssue is not null)
                rewards.AddChild(WNote(Text(customIssue == "CustomRun.PersonalRelicBagUnavailable" ||
                    OpeningConfiguration?.Has("VINTAGE") == true
                    ? "predictor.custom.rewards_partial_relic" : "predictor.design.card_rewards_incomplete")));
            foreach (var reward in custom)
            {
                if (reward.Kind == PredictorRewardKind.Relic) rewards.AddChild(WTile(reward.Key, GameContentKind.Relic));
                if (reward.Kind != PredictorRewardKind.Card) continue;
                if (reward.SearchFixedCardKeys.IsDefault)
                    AddCards(reward.Cards.Select(c => (c.Key, _contentNames!.Resolve(c.Key, GameContentKind.Card), c.UpgradeLevel > 0 ? "+" : "", true)).ToArray());
                else AddCards(reward.SearchFixedCardKeys.Select(k => (k, _contentNames!.Resolve(k, GameContentKind.Card), "", true)).ToArray());
            }
        }
        else if (battle is not null)
        {
            var groups = battle.CardRewards.Count > 0 || !battle.CardRewardsComplete
                ? battle.CardRewards.Select(g => g.Cards) : [battle.Cards];
            if (!battle.CardRewardsComplete)
                rewards.AddChild(WNote(Text(LastRequest?.Authority.EffectAuthority?.RewardCardOptionsUnobserved == true
                    ? "predictor.design.unknown_card_options" : "predictor.design.card_rewards_incomplete")));
            foreach (var cards in groups)
                AddCards(cards.Select(c => (c.CardDisplay.ModelKey, c.CardDisplay.DisplayName, c.DisplaySuffix,
                    c.Precision is not (PredictionPrecision.Unknown or PredictionPrecision.Unsupported))).ToArray());
        }
        if (ordinal > 1 && groupOrdinal > 1)
        {
            // When each battle spans two offers, separate battles instead of splitting the two draws.
            var divider = new ColorRect { CustomMinimumSize = new(0, 1), MouseFilter = MouseFilterEnum.Ignore,
                Color = new Color(_palette.Color(_palette.Line), 0.55f) };
            block.AddChild(divider);
            block.MoveChild(divider, 0);
        }
        return new(rewards, slots);

        void AddCards((ModelKey Key, string Name, string Suffix, bool Known)[] cards)
        {
            slots?.Add(cards.Select(c => c.Known ? c.Key : (ModelKey?)null).ToArray());
            groupOrdinal++;
            // Flow by rendered name width. Keep each choice group and its search slots intact.
            int line = 0;
            foreach (var chunk in cards.Chunk(4))
            {
                var list = new HFlowContainer { Name = $"CardReward{groupOrdinal}" + (line == 0 ? "" : $"Line{line}"),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill };
                list.AddThemeConstantOverride("h_separation", 18);
                list.AddThemeConstantOverride("v_separation", 1);
                rewards.AddChild(list);
                line++;
                foreach (var card in chunk)
                {
                    var item = WCompactIdentity(card.Key, GameContentKind.Card, card.Name + card.Suffix, 29);
                    item.CustomMinimumSize = new Vector2(0, 32);
                    // Reserve each name's intrinsic width first. Share only the spare
                    // width, keeping each icon, caption and hover target together.
                    if (chunk.Length > 1) item.SizeFlagsHorizontal = SizeFlags.Expand | SizeFlags.ShrinkCenter;
                    list.AddChild(item);
                }
            }
        }
    }

    private void RenderAncientInspector(AncientPredictionViewModel ancient, VBoxContainer? existing = null)
    {
        var section = existing ?? ReportSection("AncientSection");
        section.AddThemeConstantOverride("separation", 6);
        if (existing is not null) WClear(section);
        _ancientSurface = section;
        var header = new HBoxContainer(); header.AddThemeConstantOverride("separation", 12); section.AddChild(header);
        var authored = _ancientPremises;
        var keys = AncientOptionConditionProfile.OptionsForAncient(ancient.AncientDisplay.ModelKey)
            .Where(key => authored.ShowArrivalOption(key, LastRequest?.Authority.IsVanilla == true)).ToArray();
        var identity = WObject(ancient.AncientDisplay.ModelKey, GameContentKind.Ancient, ancient.AncientDisplay.DisplayName, 30);
        identity.Name = "AncientIdentity";
        header.AddChild(identity);
        int excluded = keys.Count(k => authored.TryGetOptionEligibility(k, out bool eligible) && !eligible);
        if (keys.Length > 0)
        {
            var scope = WNote(Text(excluded == 0 ? "predictor.overview.default_conditions" : "predictor.overview.custom_conditions"));
            scope.HorizontalAlignment = HorizontalAlignment.Right;
            scope.SizeFlagsHorizontal = SizeFlags.Fill;
            scope.AutowrapMode = TextServer.AutowrapMode.Off;
            header.AddChild(scope);
            var edit = WAction(_ancientConditionsOpen ? "predictor.design.conditions_close" : "predictor.design.conditions");
            edit.Name = "AncientConditionsToggle";
            if (excluded > 0) edit.Text += $" · {excluded}";
            header.AddChild(edit); edit.Pressed += () => { _ancientConditionsOpen = !_ancientConditionsOpen; RenderAncientInspector(ancient, section); };
        }
        string? optionAssumption = LastFacts?.World?.Ancients.FirstOrDefault(item =>
            item.Act == ancient.Act && item.AncientKey == ancient.AncientDisplay.ModelKey)?.OptionReplayAssumption;
        if (ReplayAssumptionPresentation.AnalysisPremises(optionAssumption) is { Length: > 0 } premises)
        {
            var note = WNote(_uiText!.Format("predictor.analysis.assumed.ancient_options",
                ReplayAssumptionPresentation.Describe(_uiText, premises)));
            note.Name = "AssumedAncientOptions";
            section.AddChild(note);
        }
        ShowAncientOffers(section, ancient.Act);
        ShowAncientGoal(section, ancient);
        var offers = new GridContainer { Name = "AncientOffers", Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        offers.AddThemeConstantOverride("h_separation", 8);
        section.AddChild(offers);
        var transformResults = WColumn();
        transformResults.Name = "AncientTransformResults";
        transformResults.Hide();
        foreach (var option in ancient.Options.OrderBy(o => o.Ordinal))
        {
            var tile = WColumn(); tile.AddThemeConstantOverride("separation", 3); offers.AddChild(tile);
            var display = option.OptionDisplay;
            if (display.ModelKey.Entry is "ASTROLABE" or "PANDORAS_BOX")
            {
                var toggle = AncientTransformToggle(ancient.Act, display.ModelKey, display.DisplayName, transformResults);
                toggle.CustomMinimumSize = new(0, 50);
                tile.AddChild(toggle);
            }
            else
            {
                var line = new HBoxContainer { Name = "AncientOfferLine" };
                line.AddThemeConstantOverride("separation", 8);
                tile.AddChild(line);
                var identityRow = WAncientOption(display.ModelKey, display.DisplayName);
                line.AddChild(identityRow);
                if (option.CharacterTargetDisplay is { } target)
                {
                    // Keep the character next to its own relic, not the next offer.
                    var character = WCompactIdentity(target.ModelKey, GameContentKind.Character, target.DisplayName, 24);
                    character.Name = "AncientTarget";
                    var name = identityRow.GetChildren().OfType<Label>().Single();
                    float natural = name.GetThemeFont("font").GetStringSize(name.Text,
                        fontSize: name.GetThemeFontSize("font_size")).X;
                    name.CustomMinimumSize = new(Math.Min(110, Mathf.Ceil(natural) + 3), 0);
                    identityRow.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                    var role = character.GetChildren().OfType<Label>().Single();
                    role.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    role.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    character.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    line.AddChild(character);
                }
            }
            if (ancient.OptionsEvaluationStatus == AncientOptionsEvaluationStatus.EvaluatedPartial &&
                option.OptionPrecision != PredictionPrecision.Exact)
                tile.AddChild(WNote(option.PrecisionLabel));
        }
        if (ancient.Options.Count == 0 || ancient.OptionsEvaluationStatus == AncientOptionsEvaluationStatus.EvaluatedPartial)
        {
            string key = ancient.OptionsEvaluationStatus switch
            {
                AncientOptionsEvaluationStatus.EvaluatedKnownEmpty => "predictor.world.options_empty",
                AncientOptionsEvaluationStatus.EvaluatedPartial => "predictor.world.options_partial",
                AncientOptionsEvaluationStatus.EvaluatedLocked => "predictor.world.options_locked",
                AncientOptionsEvaluationStatus.Unsupported or AncientOptionsEvaluationStatus.NotEvaluatedByPolicy => "predictor.world.options_unsupported",
                _ => "predictor.world.options_unknown"
            };
            section.AddChild(WNote(Text(key)));
        }
        if (ancient.AncientDisplay.ModelKey.Entry == "OROBAS" && !authored.OrobasTouchOfOrobasConditionMet &&
            !authored.OrobasArchaicToothConditionMet && ancient.Options.Count == 2 &&
            ancient.OptionsEvaluationStatus == AncientOptionsEvaluationStatus.EvaluatedNonEmpty)
            offers.AddChild(WNote(Text("predictor.ancient_empty_option")));

        section.AddChild(transformResults);
        if (!_ancientConditionsOpen || keys.Length == 0) return;
        bool canEdit = _ancientPremiseVariants?.HasVariants(ancient.Act, ancient.AncientDisplay.ModelKey) == true;
        section.AddChild(new HSeparator());
        section.AddChild(new WorkbenchHint(HintPreferences, "predictor.design.conditions_hint",
            WNote(Text("predictor.design.conditions_hint")), _uiText!));
        if (!canEdit) section.AddChild(WNote(Text("predictor.unavailable")));
        foreach (var key in keys)
        {
            authored.TryGetOptionEligibility(key, out bool eligible);
            var row = new HBoxContainer(); section.AddChild(row);
            var toggle = new CheckButton { Name = "AncientPremise" + key.Entry, ButtonPressed = eligible, Disabled = !canEdit,
                CustomMinimumSize = new Vector2(48, 40) }; row.AddChild(toggle);
            var description = WColumn(); description.AddThemeConstantOverride("separation", 2); row.AddChild(description);
            description.AddChild(WLabel(_contentNames!.Resolve(key, GameContentKind.Relic)));
            string premise = Text(AncientOptionPremiseTextKey(key)!);
            if (key.Entry == "BEAUTIFUL_BRACELET")
                premise = string.Format(premise, _contentNames.Resolve(new("ENCHANTMENT", "SWIFT"), GameContentKind.Enchantment));
            description.AddChild(WNote(premise));
            toggle.Toggled += value => ApplyAncientPremises(_ancientPremises.WithOptionEligibility(key, value));
        }
        var reset = WAction("predictor.design.conditions_reset"); reset.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        reset.Name = "AncientPremisesReset";
        reset.Disabled = !canEdit;
        section.AddChild(reset);
        reset.Pressed += () =>
        {
            var conditions = _ancientPremises;
            foreach (var key in keys)
                conditions = conditions.WithOptionEligibility(key, true);
            ApplyAncientPremises(conditions);
        };
    }

    private void RenderEventInspector(int act, EventPoolActSequenceViewModel? info)
    {
        const int previewCount = 8;
        var section = ReportSection("EventSection");
        var header = new HBoxContainer(); section.AddChild(header);
        header.AddChild(WLabel(Text("predictor.events"), true));
        if (info?.Authority == Core.Authority.SourceAuthority.ModdedRuntimeBestEffort && LastFacts?.World?.EventSequenceReplayAssumption is { Length: > 0 } eventPremise)
        {
            var note = WNote(_uiText!.Format("predictor.analysis.assumed.events",
                ReplayAssumptionPresentation.Describe(_uiText, eventPremise)));
            note.Name = "AssumedEventOrder";
            section.AddChild(note);
        }
        if (info is null || info.Entries.Count == 0)
        {
            ShowEventGoals(section, act, info, null);
            _inspectedEvents[act - 1] = default;
            string? issue = LastFacts?.World?.EventSequenceIssues.GetValueOrDefault(act);
            if (string.IsNullOrEmpty(issue)) issue = _viewModel!.EventPoolSequenceDomain.IssueCode;
            if (string.IsNullOrEmpty(issue) || issue is "EventPoolSequencePredictionMissing" or "ModernEventPoolSequenceIncomplete")
                issue = SharedRoomIssue;
            section.AddChild(WNote(info is { OpeningAncientCursorOffset: not null } ? Text("predictor.world.events_empty") :
                WorldIssueText(issue, "predictor.world.events_unknown")));
            return;
        }
        var countLabel = WNote(""); header.AddChild(countLabel);
        var expand = WAction("predictor.design.show_all"); expand.Name = "EventQueueExpand";
        expand.Visible = info.Entries.Count > previewCount; header.AddChild(expand);

        var grid = new GridContainer { Name = "EventQueue", Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var details = WColumn();
        var buttons = new List<(ModelKey Key, Button Button)>();
        ShowEventGoals(section, act, info, entry =>
        {
            _inspectedEvents[act - 1] = entry.EventDisplay.ModelKey;
            if (entry.Ordinal > previewCount && !_allEvents[act - 1])
            {
                _allEvents[act - 1] = true;
                Populate();
            }
            else ShowDetails();
            RevealReportRow(details);
        });
        grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 5); section.AddChild(grid);
        details.Name = "EventDetails"; section.AddChild(details);
        void ShowDetails()
        {
            foreach (var item in buttons) _palette.SetActive(item.Button, item.Key == _inspectedEvents[act - 1]);
            WClear(details);
            var selected = info.Entries.FirstOrDefault(e => e.EventDisplay.ModelKey == _inspectedEvents[act - 1]);
            details.Visible = selected is not null;
            if (selected is not null) RenderEventDetails(details, selected);
            UpdateCombatQueueVisibility(act);
        }
        void Populate()
        {
            WClear(grid); buttons.Clear();
            int count = _allEvents[act - 1] ? info.Entries.Count : Math.Min(previewCount, info.Entries.Count);
            countLabel.Text = Text("predictor.overview.order") + $"  {count} / {info.Entries.Count}";
            expand.Text = Text(_allEvents[act - 1] ? "predictor.collapse" : "predictor.design.show_all");
            foreach (var entry in info.Entries.OrderBy(e => e.Ordinal).Take(count))
            {
                var tile = WEventTile(entry);
                buttons.Add((entry.EventDisplay.ModelKey, tile)); grid.AddChild(tile);
                tile.Pressed += () =>
                {
                    UiTooltip.Dismiss(tile);
                    _inspectedEvents[act - 1] = _inspectedEvents[act - 1] == entry.EventDisplay.ModelKey ? default : entry.EventDisplay.ModelKey;
                    ShowDetails();
                };
            }
            if (!buttons.Any(item => item.Key == _inspectedEvents[act - 1])) _inspectedEvents[act - 1] = default;
            ShowDetails();
        }
        expand.Pressed += () => { _allEvents[act - 1] = !_allEvents[act - 1]; Populate(); };
        Populate();
    }

    private void RenderEventDetails(Node parent, EventPoolSequenceEntryViewModel entry)
    {
        var detail = WCard(parent, entry.EventDisplay.DisplayName, true);
        var occurrence = EventEligibilityPresentation.Describe(_uiText!, _viewModel!.ProfileId,
            LastRequest!.Authority.VersionResolution.SemanticProfileId, entry.EventDisplay.ModelKey, _viewModel.PlayersCount);
        if (occurrence is not null)
        {
            var note = WNote(occurrence.Text);
            note.Name = "EventOccurrenceNote";
            detail.AddChild(note);
        }
        var results = BuildEventResultProjection();
        var resultItems = WResponsiveGrid(detail, "EventResultItems", 240, 3);
        bool shown = false;
        void Add(ModelKey key, GameContentKind kind)
        {
            var row = WObject(key, kind, size: 32, iconVariant: kind == GameContentKind.Character
                ? IconVariant.CharacterPortrait : kind == GameContentKind.Card ? IconVariant.CardPickerLarge : IconVariant.Small);
            if (kind == GameContentKind.Character) UiTooltip.Set(row, _contentNames!.Resolve(key, kind));
            resultItems.AddChild(row); shown = true;
        }
        if (results is not null)
        {
            if (entry.EventDisplay.ModelKey.Entry == Beta111EventResultCatalog.TrashHeapEventEntry)
            {
                if (results.TrashGrabPrecision == PredictionPrecision.Exact) Add(results.TrashHeapGrabCard, GameContentKind.Card);
                if (results.TrashDivePrecision == PredictionPrecision.Exact) Add(results.TrashHeapDiveRelic, GameContentKind.Relic);
                if (shown && results.TrashGrabPrecision != PredictionPrecision.Exact)
                    detail.AddChild(WNote(Text("predictor.analysis.trash_grab_unknown")));
                if (shown && results.TrashDivePrecision != PredictionPrecision.Exact)
                    detail.AddChild(WNote(Text("predictor.analysis.trash_dive_unknown")));
            }
            if (entry.EventDisplay.ModelKey.Entry == Beta111EventResultCatalog.FakeMerchantEventEntry && results.FakeMerchantPrecision == PredictionPrecision.Exact)
                foreach (var key in results.FakeMerchantInventory) Add(key, GameContentKind.Relic);
            if (entry.EventDisplay.ModelKey.Entry == Beta111EventResultCatalog.ColorfulPhilosophersEventEntry && results.ColorfulPrecision == PredictionPrecision.Exact)
                foreach (var key in results.ColorfulOfferedColors) Add(key, GameContentKind.Character);
        }
        resultItems.Visible = shown;
        string eventEntry = entry.EventDisplay.ModelKey.Entry;
        bool conditionalShown = !shown && RenderConditionalEventResults(detail, eventEntry);
        bool stableShown = RenderStableEventResults(detail, eventEntry);
        if (shown || conditionalShown || stableShown) detail.AddChild(Teaching("hint.analysis.queue"));
        else
            detail.AddChild(WNote(Text("predictor.design.event_result_unavailable")));
    }

    private void RenderRelicInspector(Node parent)
    {
        ShowRelicTargets(parent, "RelicSearchScope");
        if (RelicLanePremise() is { } premise) parent.AddChild(WNote(premise));
        var toolbar = new HBoxContainer(); toolbar.AddThemeConstantOverride("separation", 10); parent.AddChild(toolbar);
        var search = new LineEdit { Name = "RelicQueueSearch", Text = _relicQuery, PlaceholderText = Text("predictor.design.relic_search"),
            ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 38) };
        search.AddThemeFontSizeOverride("font_size", 17);
        search.AddThemeStyleboxOverride("normal", _palette.Box(_palette.Canvas, _palette.Line, 1));
        search.AddThemeStyleboxOverride("focus", _palette.FocusRing());
        search.AddThemeColorOverride("font_color", _palette.Color(_palette.Text));
        toolbar.AddChild(search);
        var locateHint = WNote(Text("predictor.design.relic_locate"));
        locateHint.VerticalAlignment = VerticalAlignment.Center;
        locateHint.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        locateHint.AutowrapMode = TextServer.AutowrapMode.Off;
        var instruction = new WorkbenchHint(HintPreferences, "predictor.design.relic_locate", locateHint, _uiText!);
        toolbar.AddChild(instruction);
        var mode = WAction(_relicNames ? "predictor.design.icons" : "predictor.design.names");
        mode.Name = "RelicQueueDisplayMode"; toolbar.AddChild(mode);
        var results = new RelicQueueResults(this, search, instruction);
        parent.AddChild(results);
        results.Populate();
        search.TextChanged += value =>
        {
            _relicQuery = value;
            results.Filter(value);
        };
        mode.Pressed += () =>
        {
            _relicNames = !_relicNames;
            mode.Text = Text(_relicNames ? "predictor.design.icons" : "predictor.design.names");
            results.Populate();
        };
    }
}
