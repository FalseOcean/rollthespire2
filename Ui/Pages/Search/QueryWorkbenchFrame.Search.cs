using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Tooltips;
using Godot;
using System.Diagnostics;
using System.Text.Json;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private ModRuntimeSnapshot _runtime = null!;
    private SearchWorkspace _persistence = null!;
    internal object? CaptureSearchDiagnostics() => _persistence.Runtime.CaptureDiagnostics();
    internal bool HasActiveSearch => _persistence.Runtime.HasSearchInFlight;
    internal void SyncSearchPreferences()
    {
        if (_seedRange is { } range) range.Select(range.GetItemIndex((int)_persistence.Preferences.SeedRange));
        _analysisKey = "";
        UpdateDraftStatus();
        if (!_persistence.Runtime.Receiving) Refresh(_language, _text);
    }
    private Button? _start;
    private Label? _status;
    private SpinBox? _targetCount;
    private ScrollContainer? _resultSurface;
    private VBoxContainer? _resultRows;
    private string _lastSaved = "", _lastPreferences = "", _lastIssue = "";
    private Dictionary<string, bool>? _savedUiFlags;
    private string _savedUiDomain = "";
    private bool _restored, _showResults;
    private bool _loadFailed;
    private bool SoloFullUnlocks => !CompatibleSearch || _soloDrafts.UseFullUnlocks;
    private string _restoreFailure = "";
    private bool _restoreAdjusted;
    private string? _restoredCaptureStamp;
    private double _receiptRemaining;
    private readonly Dictionary<BaseButton, bool> _runBlocked = [];
    private double _saveTick;
    private bool _checkEditedPreview;
    private Callable? _optionPreviewSelected;

    // A number, selection or accepted text edit may change an authored condition.
    // The GUI handles the input first. All gestures before the next process tick
    // share one draft check, and an unchanged analysis key does no numerical work.
    public override void _Input(InputEvent input)
    {
        bool pointer = input is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right }
            or InputEventScreenTouch;
        if (!pointer && input is not (InputEventKey or InputEventJoypadButton)) return;
        if (input.IsEcho()) return;
        if (!_restored || _showResults || !IsVisibleInTree()) return;
        var viewport = GetViewport();
        var source = pointer ? viewport.GuiGetHoveredControl() : viewport.GuiGetFocusOwner();
        if (source is null || !(IsAncestorOf(source) || _objectPicker.IsAncestorOf(source))) return;
        if (!input.IsPressed()) _checkEditedPreview = true;
        else if (source is OptionButton option)
        {
            // Its popup owns the next pointer/key release. Recheck the draft once the choice is applied.
            var selected = _optionPreviewSelected ??= Callable.From<long>(_ => _checkEditedPreview = true);
            if (!option.IsConnected(OptionButton.SignalName.ItemSelected, selected))
                option.Connect(OptionButton.SignalName.ItemSelected, selected, (uint)GodotObject.ConnectFlags.OneShot);
        }
    }

    // Only replace the destination mode, once its incoming shape is validated.
    private void ReplaceDrafts(WorkbenchSearchDraft draft)
    {
        DiscardClearUndo();
        if (draft.Players.Count == 0)
        {
            _soloDrafts.Replace(1, draft.UseFullUnlocks);
            _soloDrafts.At(0).Import(draft.Query);
        }
        else
        {
            _partyDrafts.Replace(draft.Players.Count, draft.UseFullUnlocks);
            foreach (var player in draft.Query.Players)
                _partyDrafts.At(player.Slot).Import(player.Conditions);
        }
        _manualFamilyOrder = draft.ManualFamilyOrder?.ToArray();
    }

    internal void ApplyRewardOpeningPreference()
    {
        _soloDrafts.UseDefaultOpening();
        _partyDrafts.UseDefaultOpening();
        _renderedEditorDomains.Remove("combat");
        SyncSearchPreferences();
    }

    private bool AcceptsAnyRewardOpening(SearchQuery query, int seat) =>
        query.OpeningRoute is null &&
        (OpeningFor(seat).AllowAnyRewardOpening ?? _persistence.Preferences.AllowAnyCombatRewardOpening);

    private SearchQuery WithRewardOpeningPreference(SearchQuery query, int seat) => query with
    {
        AllowAnyCombatRewardOpening = query.HasCombatRewardConstraints && AcceptsAnyRewardOpening(query, seat)
    };

    // The very first picker has no authored reward yet. Consult the effective
    // seat preference before applying CaptureDraft's empty-query serialization rule.
    private SearchQuery CombatOpeningForPicker(int players, int seat)
    {
        var query = players > 1 ? _neowEditor.ExportPartyConditions(seat) : _neowEditor.ExportQuery();
        if (!AcceptsAnyRewardOpening(query, players > 1 ? seat : -1)) return query;
        return _ancientEditor.NeowOfferConditions(seat) with { AllowAnyCombatRewardOpening = true };
    }

    internal WorkbenchSearchDraft CaptureDraft() => CaptureInputs(editorOnly: false);

    private WorkbenchSearchDraft CaptureInputs(bool editorOnly)
    {
        if (_multiplayer) return CapturePartyDraft(editorOnly) with
        { Environment = _persistence.SearchEnvironment, ManualFamilyOrder = _manualFamilyOrder?.ToArray() };
        SearchQuery q = _neowEditor.ExportQuery();
        q = q with { RelicSequenceConstraints = _relicEditor.BuildConditions(), TreasureRelics = _relicEditor.BuildTreasureCondition(), CombatCardRewards = _combatEditor.ExportCondition(), CombatPotionRewards = _combatEditor.ExportPotionCondition(), CombatCardExclusion = _combatEditor.ExportExclusionCondition() };
        q = _ancientEditor.ExportQuery(q);
        q = _eventEditor.ExportQuery(q);
        q = _actInformationEditor.ExportQuery(q);
        q = _shopEditor.ExportQuery(q);
        string? unfinished = null;
        var aggregate = q.TransformationAggregate;
        try { aggregate = _transformationEditor.ExportCondition(q, _ancientEditor.ExportTransformationResults()); }
        catch (InvalidOperationException ex) when (editorOnly && IsUnfinishedTransformation(ex))
        { unfinished = ex.Message; }
        q = q with
        {
            CustomOpeningCardGoals = ExportGoals(-1), CombatRelicRewards = _combatEditor.ExportRelicCondition(),
            TransformationAggregate = aggregate,
            CustomRun = CurrentCustomRun,
            FishingRodDrawResearch = _fishingRodDrawResearch,
            FishingRodDrawRequirements = _fishingRodDrawRequirements
        };
        return new(_soloCharacter, _soloAscension, WithRewardOpeningPreference(q, -1), _ancientEditor.OptionConditions)
        { UnfinishedTransformation = unfinished, Environment = _persistence.SearchEnvironment, UseFullUnlocks = _persistence.SearchEnvironment == SeedSearchEnvironment.Ordinary ||
              (_soloLobbyUnlocks is null && SoloFullUnlocks),
            SoloLobbyUnlocks = _soloLobbyUnlocks is null ? null : LobbyUnlockReadout.Copy(_soloLobbyUnlocks),
            ManualFamilyOrder = _manualFamilyOrder?.ToArray(), AncientEditor = _ancientEditor.ExportEditorState(), NeowEditor = _neowEditor.ExportEditorState(),
            EventEditor = _eventEditor.ExportEditorState(), TransformationEditor = _transformationEditor.ExportEditorState(),
            CombatRewardEditor = _combatEditor.ExportEditorState(), MapEditor = _actInformationEditor.ExportMapState() };
    }

    internal void RestoreDraft(WorkbenchSearchDraft draft, bool render = true, bool migrateLegacyTransformations = true)
    {
        using var observation = _editorInputs.Observe(_runtime);
        if (draft.Version is not (1 or 2 or 3 or 4)) throw new InvalidOperationException("integration.load_version");
        draft = NormalizeEditableAncientPremises(draft);
        if (draft.Players.Count > 0)
        {
            RestorePartyDraft(draft, render);
            _checkEditedPreview = true;
            return;
        }
        if (draft.RequiresLobbyRead) throw new InvalidOperationException("Party.DraftModeMismatch");
        ValidateRepresentable(draft.Query);
        draft.Query.CustomRun?.Validate();
        MarkSearchContextManual();
        ReplaceDrafts(draft);
        StoreCustomRun(draft.Query.CustomRun, multiplayer: false);
        _soloLobbyUnlocks = draft.SoloLobbyUnlocks is null ? null : LobbyUnlockReadout.Copy(draft.SoloLobbyUnlocks);
        _multiplayer = false; _seat = 0; _soloCharacter = draft.Character; _soloAscension = draft.Ascension;
        _fishingRodDrawResearch = draft.Query.FishingRodDrawResearch;
        _fishingRodDrawRequirements = draft.Query.FishingRodDrawRequirements?.ToArray();
        RenderFishingRodDrawRequirements();
        RefreshEditorContexts(render: false);
        _neowEditor.ImportQuery(draft.Query);
        if (draft.NeowEditor is { } neowState) _neowEditor.ImportEditorState(neowState);
        _relicEditor.ImportQuery(draft.Query);
        _combatEditor.ImportQuery(draft.Query);
        if (draft.CombatRewardEditor is { } combatState) _combatEditor.ImportEditorState(combatState);
        _ancientEditor.ImportQuery(draft.Query, draft.AncientPremises, draft.AncientEditor);
        _eventEditor.ImportQuery(draft.Query);
        if (draft.EventEditor is { } eventState) _eventEditor.ImportEditorState(eventState);
        _actInformationEditor.ImportQuery(draft.Query, draft.MapEditor);
        _shopEditor.ImportQuery(draft.Query);
        _transformationEditor.ImportQuery(draft.Query);
        if (draft.TransformationEditor is { } transformState) _transformationEditor.ImportEditorState(transformState);
        RefreshEditorContexts(render: false);
        // Moving this aggregate back to the opening page changes the query key.
        // A snapshot-free history would then lose its own coverage and replay ledger.
        if (migrateLegacyTransformations && TransformationAggregateCondition.PreviousFixedCompanionIssue(draft.Query) is null)
        {
            _transformationEditor.MigrateLegacyRequirements(draft.Query.TransformationAggregate?.AncientAct ?? 0,
                _ancientEditor.TryRestorePandoraCount, (source, cards) => source.IsAncient
                    ? _ancientEditor.TryRestoreTransformationTargets(source.Id, source.AncientAct, cards)
                    : source.Id.StartsWith("E.", StringComparison.Ordinal)
                        ? _eventEditor.TryRestoreTransformationTargets(source.Id, cards)
                        : _neowEditor.TryRestoreTransformationTargets(source.Id, cards));
            RefreshTransformationContext(render: false);
        }
        if (render) RenderEditorDomain(_selectedDomain);
        _restoreAdjusted=JsonSerializer.Serialize(draft.WithoutCapturedAuthority().Query)!=
            JsonSerializer.Serialize(CaptureInputs(editorOnly: true).WithoutCapturedAuthority().Query);
        _restoredCaptureStamp = _restoreAdjusted ? JsonSerializer.Serialize(CaptureInputs(editorOnly: true).WithoutCapturedAuthority()) : null;
        _checkEditedPreview = true;
    }

    // This UI has a narrower grammar than the backend. Never truncate foreign/older drafts.
    private static void ValidateRepresentable(SearchQuery q, bool allowSharedAncientIdentity = false)
    {
        bool unsupported = !Pages.Search.Editors.ActInformationSearchEditor.CanImportMapConditions(q) ||
            q.CombatCardRewards is { Count: > 6 or < 1 } || q.CombatPotionRewards is { Count: > 6 or < 1 } ||
            q.CombatCardExclusion is { } exclusion && (!exclusion.HasValidShape() || !exclusion.HasValidCardKeys()) ||
            q.CombatPotionRewards is { } potionSequence && (potionSequence.Slots.Count != potionSequence.Count || potionSequence.Slots.Any(p=>!p.IsValid)) ||
            q.CombatCardRewards is { } cardSequence && cardSequence.Slots.Count != cardSequence.Count ||
            q.LegacyCombatRewardConstraints.Count != 0 || q.LegacyWorld.BossFilters.Count != 0 ||
            !Pages.Search.Editors.ActInformationSearchEditor.CanImportBossOrdinals(q) ||
            (!allowSharedAncientIdentity && q.LegacyWorld.AncientIdentityFilters.Count != 0) ||
            (allowSharedAncientIdentity && (q.LegacyWorld.AncientIdentityFilters
                .Any(c => c.Act is not (2 or 3) || c.Keys.Any.Count is < 1 or > 4 || c.Keys.All.Count != 0 || c.Keys.Ban.Count != 0 ||
                    c.Keys.Any.Distinct(ModelKeyComparer.Instance).Count() != c.Keys.Any.Count) ||
                q.LegacyWorld.AncientIdentityFilters.Select(c => c.Act).Distinct().Count() != q.LegacyWorld.AncientIdentityFilters.Count)) ||
            q.LegacyWorld.AncientSeaGlassTargetFilters.Count != 0 || q.MerchantColorlessConditions.Count != 0 ||
            q.AncientBranches.Any(b => b.Act is not (2 or 3) || b.SeaGlassTargetAny.Count > 1) ||
            !Pages.Search.Editors.ActInformationSearchEditor.CanImportVariantBossBranches(q) ||
            q.RelicSequenceConstraints.Any(c => c.Keys.Any.Count > 1) ||
            q.EventSequenceConstraints.Any(c => c.Source is not null || c.Keys.Any.Count > 1) ||
            q.TransformationAggregate is { UsesNeow: true, Opening: TransformationOpening.None };
        unsupported |= q.EncounterQueues is null || q.EncounterQueues.Any(c => c is null || !c.IsValid);
        unsupported |= q.FishingRodDrawRequirements?.Any(row => row is null || row.DrawOrdinal <= 0 || row.PoolSize <= 0) == true;
        unsupported |= q.TreasureRelics is { IsValid: false } || q.FirstActUnknownEventPrefixCount is < 0 or > 3 ||
            q.FirstActUnknownMonsterPrefixCount is < 0 or > 3 ||
            q.AncientBranches.Any(b => !b.IsValid) ||
            q.VariantBossBranches.Any(b => !b.IsValid) ||
            q.EventSequenceConstraints.Any(c => c.Act is < 1 or > 3 || c.RangeValue < 1) ||
            q.StructuredOpeningEffects.Any(c => c.OutputKeys.Count > (c.Kind == NeowStructuredConditionKind.ExactGroupedCapsuleMultiset ? 3 :
                c.SourceRelicKey == BaseGameModelKeys.Relics.ScrollBoxes ? 3 : c.Kind is NeowStructuredConditionKind.ExactUnorderedPair or NeowStructuredConditionKind.IndependentOfferGroupTargets ? 2 : 1)) ||
            q.OpeningRouteRelicRequirement is { RequiredRelicKeys.Count: > 2 } ||
            q.LegacyWorld.AncientOptionFilters.Any(c => c.Act is not (2 or 3) || c.Keys.Any.Count > 0 || c.Keys.Ban.Count > 0 ||
                q.AncientBranches.Count(b => b.Act == c.Act) != 1) ||
            new[] { q.LegacyNeow.NeowRelics.Any.Count, q.LegacyNeow.NeowRelics.All.Count,
                q.LegacyNeow.NeowRelics.Ban.Count, q.NeowOfferWhitelist is null ? 0 : 1 }.Count(count => count > 0) > 1;
        unsupported |= q.EventResultConditions.GroupBy(c=>c.Kind).Any(g=>g.Count()>1 &&
            !EventOpportunitySemantics.IsEventLocalOpportunity(g.Key) && g.Key != EventResultConditionKind.CrystalSphereRewards) ||
            q.EventResultConditions.Any(c=>!Enum.IsDefined(c.Kind));
        unsupported |= q.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.TrialNondescriptInitialBasicsContains) &&
            q.EventResultConditions.Any(c => c.Kind == EventResultConditionKind.TrialCase && c.TrialCase != TrialCaseTarget.Nondescript);
        foreach(var effect in q.StructuredOpeningEffects)
        {
            bool special=effect.SourceRelicKey==BaseGameModelKeys.Relics.ScrollBoxes ||
                effect.SourceRelicKey==BaseGameModelKeys.Relics.Kaleidoscope ||
                effect.SourceRelicKey==BaseGameModelKeys.Relics.NeowsBones &&
                (effect.Scope==NeowStructuredEffectScope.FinalCurse || effect.Kind==NeowStructuredConditionKind.ExactGroupedCapsuleMultiset);
            if(!special && !Pages.Search.Neow.NeowEffectCardRegistry.Get(effect.SourceRelicKey).Components.Any(c=>
                c.Scope==effect.Scope && c.OutputKind==effect.OutputKind && c.ConditionKind==effect.Kind)) unsupported=true;
        }
        unsupported |= q.MerchantRelicConditions is null || q.MerchantRelicConditions.Any(c => c is null || c.FirstMerchant < 1 ||
            c.LastMerchant > 5 || c.LastMerchant < c.FirstMerchant);
        unsupported |= q.MerchantPotionConditions?.Any(c => c is null || c.FirstMerchant < 1 || c.LastMerchant > 5 ||
            c.LastMerchant < c.FirstMerchant || !c.TargetPotionKey.IsValid || c.TargetPotionKey.Category != "POTION") == true;
        var horizons=q.MerchantColorlessSequenceConditions.Select(c=>c.Count).Concat(q.RelicShopSequenceConditions.Select(c=>c.Count)).Distinct().ToArray();
        unsupported |= horizons.Any(n=>n is <1 or >5) || q.RelicShopSequenceConditions.Count>1 ||
            q.MerchantColorlessSequenceConditions.GroupBy(c=>c.Slot).Any(g=>g.Count()>1);
        if (q.TransformationAggregate is { } t)
        {
            var sourceCounts = t.SourceCapacities(PandoraRewardOpening.ForDraft(q));
            long capacity = sourceCounts.Values.Sum(count => (long)count);
            unsupported |= !Enum.IsDefined(t.Opening) || !Enum.IsDefined(t.Predicate) || !Enum.IsDefined(t.PickupOrder) ||
                !Enum.IsDefined(t.AncientSource) || t.TargetMultiset is null || t.ResultRequirements is null ||
                t.TargetMultiset.Count > capacity || t.MinimumRareCount > capacity;
            unsupported |= t.ResultRequirements?.Any(group => group is null || !Enum.IsDefined(group.Predicate) ||
                group.Sources is not { Count: > 0 } || group.TargetMultiset is null ||
                group.Sources.Any(id => id is null || !sourceCounts.ContainsKey(id))) == true;
            if (t.UsesAncient)
            {
                var option = new ModelKey("RELIC", t.AncientSource == TransformationAncientSource.Astrolabe ? "ASTROLABE" : "PANDORAS_BOX");
                unsupported |= t.AncientAct is not (2 or 3) || !q.AncientBranches.Any(branch => branch.Act == t.AncientAct &&
                    branch.AncientKey.Entry == "DARV" && (branch.OptionAny.Contains(option) || q.LegacyWorld.AncientOptionFilters
                        .Any(filter => filter.Act == branch.Act && filter.Keys.All.Contains(option))));
            }
            unsupported |= t.UsesNeow && q.OpeningRoute is null;
            bool Queued(string id) => q.EventSequenceConstraints.Any(c=>c.Keys.Any.Concat(c.Keys.All).Any(k=>k.Entry==id));
            unsupported |= t.MorphicGrove && !Queued("MORPHIC_GROVE") || t.AromaOfChaos && !Queued("AROMA_OF_CHAOS") || t.WhisperingHollow && !Queued("WHISPERING_HOLLOW") || t.Symbiote && !Queued("SYMBIOTE") || t.TrialNondescript && !Queued("TRIAL");
        }
        // The legacy Neow filter still carries authored menu relations.
        var n = q.LegacyNeow;
        unsupported |= n.RequireNeowsBones || !n.BonesRelics.IsEmpty || n.RequiredBonesCombination.Count > 0 ||
            n.RequireSmallCapsule || n.RequireLargeCapsule || !n.CapsuleContainedRelics.IsEmpty || n.RequireWhetstone || n.RequireWarPaint ||
            n.RequiredFinalCurse.HasValue || n.BannedFinalCurses.Count > 0 || n.RequiredBonesAcquisitionOrder.Count > 0 || n.EffectOutputConditions.Count > 0 || n.Preset != NeowSearchPreset.None;
        if (unsupported) throw new InvalidOperationException("integration.load_shape");
    }

    private Dictionary<string, bool> CaptureUiPreferences() => new()
    {
        ["n.guide"]=_neowEditor.GuideOpen,["c.guide"]=_combatEditor.GuideOpen,["r.guide"]=_relicEditor.GuideOpen,
        ["a.guide"]=_ancientEditor.GuideOpen,["e.guide"]=_eventEditor.GuideOpen,["t.guide"]=_transformationEditor.GuideOpen,
        ["t.party.guide"] = _partyTransformations.GuideOpen,
        ["s.guide"]=_shopEditor.GuideOpen,["r.advanced"]=_relicEditor.AdvancedOpen,
        ["e.advanced"]=_eventEditor.AdvancedOpen,["m.advanced"]=_actInformationEditor.AdvancedOpen
    };
    private void RestoreUiPreferences()
    {
        var f = _persistence.Preferences.WorkbenchFlags;
        _neowEditor.GuideOpen=f.GetValueOrDefault("n.guide"); _combatEditor.GuideOpen=f.GetValueOrDefault("c.guide");
        _relicEditor.GuideOpen=f.GetValueOrDefault("r.guide"); _ancientEditor.GuideOpen=f.GetValueOrDefault("a.guide");
        _eventEditor.GuideOpen=f.GetValueOrDefault("e.guide"); _transformationEditor.GuideOpen=f.GetValueOrDefault("t.guide");
        _partyTransformations.GuideOpen = f.GetValueOrDefault("t.party.guide");
        _shopEditor.GuideOpen=f.GetValueOrDefault("s.guide"); _relicEditor.AdvancedOpen=f.GetValueOrDefault("r.advanced");
        // Ancient mode is restored with the query/editor state, not a display preference.
        _eventEditor.AdvancedOpen=f.GetValueOrDefault("e.advanced");
        _actInformationEditor.AdvancedOpen=f.GetValueOrDefault("m.advanced");
        string page = _persistence.Preferences.WorkbenchPage;
        if (page == "act") page = "map"; // Older Workbench preference used one combined entry.
        if (_domainButtons.ContainsKey(page) || page == ResearchDomain && ResearchVisible) _selectedDomain=page;
    }

    private void BuildProductionDock()
    {
        BuildSearchSidebar();
        // A display-mode switch can reuse the quote frozen for this result.
        // PollProbabilityPreview keys it by batch and language.
        if (!_showResults) _analysisKey = "";
        var statusScroll = new ScrollContainer { Name = "SearchStatus", Position = new(CenterLeft + 8, DockTop + 6),
            Size = new(CenterWidth - 16, DockHeight - 6), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(statusScroll);
        var statusRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        statusScroll.AddChild(statusRow);
        _status=_p.Label("",15,true); _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.AutowrapMode=TextServer.AutowrapMode.WordSmart; statusRow.AddChild(_status);
        Button StatusButton(string key)
        {
            var button = _p.CompactButton(_text.Get(key), 24, 14);
            button.ClipText = false;
            button.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            float textWidth = button.GetThemeFont("font").GetStringSize(button.Text, fontSize: 14).X;
            button.CustomMinimumSize = new(Mathf.Ceil(textWidth) + 20, 24);
            button.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            return button;
        }
        _retrySearchSave = StatusButton("issues.retry_save");
        _retrySearchSave.Name = "RetrySearchSave";
        _retrySearchSave.Visible = false;
        _retrySearchSave.Pressed += () =>
        {
            _persistence.FlushWorkspace();
            PresentSearchStatus(_persistence.Runtime.Snapshot.Progress);
        };
        statusRow.AddChild(_retrySearchSave);
        if (_loadFailed)
        {
            if (_restoreFailure == "integration.draft_read_unavailable")
            {
                var retry = StatusButton("integration.retry_draft_read");
                retry.Name = "RetryWorkbenchRead";
                retry.Pressed += () =>
                {
                    RestoreEnvironmentDraft(_persistence.SearchEnvironment);
                    Refresh(_language, _text);
                };
                statusRow.AddChild(retry);
            }
            else
            {
                var recover = StatusButton("integration.recover_draft");
                recover.Name = "RecoverWorkbenchDraft";
                UiTooltip.Set(recover, _text.Get("integration.recover_draft_hint"));
                recover.Pressed += RecoverDraft;
                statusRow.AddChild(recover);
            }
        }
        BuildRuntimeSurface();
        if (_showResults)
        {
            TryAuxiliary(PollProbabilityPreview, "ResultEstimate");
            RenderResults();
        }
        UpdateDraftStatus();
        if (_loadFailed && _status is not null) _status.Text=Explain(new InvalidOperationException(_restoreFailure.Length == 0 ? "integration.load_shape" : _restoreFailure));
        else if (_restoreAdjusted) Receipt("integration.revalidated");
        LockForRun(_persistence.Runtime.Receiving);
    }

    private string Explain(Exception ex, string stage = "QueryAdmission")
    {
        // Restore already recorded the cause. Polling the disabled start button
        // cannot discover another save or admission failure.
        if (_loadFailed && ex.Message == _restoreFailure && ex.Message.StartsWith("integration.", StringComparison.Ordinal))
            return _text.Get(ex.Message);
        if (ex.Message.StartsWith("query.environment.", StringComparison.Ordinal)) return _text.Get(ex.Message);
        if (DreadSearchText.Issue(_text, ex.Message) is { } dreadIssue) return dreadIssue;
        if (ex.Message is "query.custom.paused_only" or "query.combat.paused_only" or "query.custom.legacy_combined_paused") return _text.Get(ex.Message);
        if (ex.Message.StartsWith("CustomRun.UnsupportedMode:", StringComparison.Ordinal) ||
            ex.Message.StartsWith("CustomRun.UnsupportedModifier:", StringComparison.Ordinal))
            return _text.Get("query.context.custom_unsupported");
        // An unfinished local transformation condition is actionable editor
        // state. It must still block export, but is not a system/save failure.
        if (IsUnfinishedTransformation(ex) && ex.Data["TransformationSeat"] is int seat)
            return $"P{seat + 1} · " + _text.Get(ex.Message);
        if (!IsUnfinishedTransformation(ex)) _persistence.RecordPresentationFailure(ex, stage);
        if (ex.Message.StartsWith("Party.UnlocksUnread:", StringComparison.Ordinal))
            return _text.Format("query.context.slot_unlocks_needed", ex.Message["Party.UnlocksUnread:".Length..]);
        if (ex.Message == "Party.LobbyChangedReadUnlocksAgain") return _text.Get("query.context.roster_changed");
        if (ex.Message == "Party.LobbySizeMismatch") return _text.Get("query.context.roster_size_mismatch");
        if (ex.Message.StartsWith(RolltheSpire2.Compatibility.ProfileSeedGenerator.UnavailableCode, StringComparison.Ordinal))
            return SeedProfileUnavailableMessage();
        if (TransformationContinuationIssueKey(ex.Message) is { } continuationKey) return _text.Get(continuationKey);
        if (ex.Message.StartsWith("ui1.preset.intent_unresolved\n", StringComparison.Ordinal))
            return _text.Get("ui1.preset.intent_unresolved");
        if (ex.Message == MerchantRelicCondition.UnsupportedCode)
            return _text.Get("query.shop.ordinary.version");
        if (ex.Message == FishingRodDrawResearch.UnsupportedCode)
            return _text.Get("query.ideas.fishing_rod.version");
        if (ex.Message.StartsWith("GpuFloat64UnavailableWithExactSkipped", StringComparison.Ordinal) ||
            ex.Message.StartsWith("GpuInt64UnavailableWithExactSkipped", StringComparison.Ordinal))
            return _text.Get("integration.gpu_numeric_requires_exact");
        if (ex.Message.StartsWith("GpuFloat64PhysicalSelectionUnavailable", StringComparison.Ordinal))
            return _text.Get("integration.gpu_numeric_trial_unavailable");
        if (ex.Message is "FamilyGpuInitializationRetryRequired" or "FamilyGpuInitializationBusy")
            return RolltheSpire2.Presentation.Localization.JsonUiTextProvider.Create(_language).Get(
                ex.Message == "FamilyGpuInitializationBusy" ? "ui1.devices.creating" : "ui1.devices.creation_failed_help");
        return ex.Message.StartsWith("integration.",StringComparison.Ordinal) || ex.Message is
            "query.transform.ancient.exclusive" or "query.transform.pandora.automatic_unavailable"
            ? _text.Get(ex.Message) : _text.Get(stage switch
            {
                "DraftCapture" => "issues.draft_save_failed",
                "Preset" => "issues.library_failed.detail",
                _ => "integration.rejected"
            });
    }
    private static bool IsUnfinishedTransformation(Exception exception) =>
        exception is InvalidOperationException { Message: "integration.transform.capacity" or "query.transform.pandora.automatic_unavailable" };
    private static bool LegacyCaptureFailureFrom(string detail, string outerOperation) =>
        detail.Contains("\n   at RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame.CaptureDraft(", StringComparison.Ordinal) &&
        detail.TrimEnd().Split('\n').Last().Contains(
            " at RolltheSpire2.Ui.Pages.Search.QueryWorkbenchFrame." + outerOperation + "()", StringComparison.Ordinal);
    private string SeedProfileUnavailableMessage() => _runtime.Detection.IsExact
        ? _text.Format("integration.seed_profile_unavailable", _runtime.Detection.DisplayVersion)
        : _text.Get("integration.game_version_unavailable");
    internal static string? TransformationContinuationIssueKey(string issue) =>
        issue.Contains("NeowDependentRelicContinuationNotSupported", StringComparison.Ordinal) ? "integration.transform.relic_continuation_conflict" :
        issue.Contains("NeowDependentCombatRewardContinuationNotSupported", StringComparison.Ordinal) ? "integration.transform.combat_continuation_conflict" :
        issue.Contains("NeowDependentRewardRelicContinuationNotSupportedInV1", StringComparison.Ordinal) ? "integration.transform.continuation_conflict" : null;
    private void SaveDraft()
    {
        if (_loadFailed || OrdinarySearchUnavailable) return;
        string stage = "DraftCapture";
        try
        {
            // Unavailable catalogs must not replace the saved intent on panel closure.
            _ = RolltheSpire2.Compatibility.ProfileSeedGenerator.CreateProbeSeed(_runtime.Profile);
            var draft = CaptureInputs(editorOnly: true).WithoutCapturedAuthority();
            stage = "DraftSave";
            string serialized = JsonSerializer.Serialize(draft);
            if (_restoredCaptureStamp == serialized || _lastSaved == serialized) return;
            _checkEditedPreview = true;
            _persistence.SaveWorkbench(draft); _lastSaved = serialized;
            _loadFailed=false;
            TryAuxiliary(UpdateResultNavigation, "ResultNavigation");
        }
        catch (Exception ex) when (IsUnfinishedTransformation(ex))
        { if (_status is not null) _status.Text = Explain(ex); }
        catch(Exception ex) { AuxiliaryFailure(ex, stage); }
    }
    private void RecoverDraft()
    {
        if (!_loadFailed || _persistence.Runtime.Receiving) return;
        try
        {
            var character = _characters.Contains(BaseGameModelKeys.Characters.Silent)
                ? BaseGameModelKeys.Characters.Silent : NewSeatCharacter();
            var fresh = new WorkbenchSearchDraft(character, 0, SearchQuery.Empty,
                RolltheSpire2.Core.World.AncientOptionConditionProfile.BroadDefault);
            _persistence.RecoverWorkbench(fresh);
            RestoreDraft(fresh, render: false);
            _loadFailed = false; _restoreFailure = ""; _lastIssue = ""; _analysisKey = "";
            _lastSaved = JsonSerializer.Serialize(fresh.WithoutCapturedAuthority());
            Refresh(_language, _text);
            Receipt("integration.recovered_draft");
        }
        catch (Exception ex) { if (_status is not null) _status.Text = Explain(ex); }
    }
    private string UpdateDraftProbability(WorkbenchSearchDraft draft)
    {
        string serialized = JsonSerializer.Serialize(draft);
        UpdateProbabilityPanel(draft.ForNewSearch(), serialized);
        return serialized;
    }

    private void UpdateDraftStatus() => RefreshDraftStatus(saveDraft: true);

    private void RefreshDraftStatus(bool saveDraft)
    {
        if (!IsVisibleInTree() || _persistence.Runtime.Receiving) return;
        if (OrdinarySearchUnavailable)
        {
            if (_start is not null) _start.Disabled = true;
            if (_status is not null) _status.Text = _text.Get("query.environment.ordinary_data_unavailable");
            return;
        }
        WorkbenchSearchDraft draft;
        try
        {
            // An unreadable saved request is not a failed optional save. The
            // fallback editor must not silently stand in for its unknown intent.
            if (_loadFailed) throw new InvalidOperationException(_restoreFailure.Length == 0 ? "integration.load_shape" : _restoreFailure);
            _ = RolltheSpire2.Compatibility.ProfileSeedGenerator.CreateProbeSeed(_runtime.Profile);
            draft = CaptureDraft().WithoutCapturedAuthority();
            if (_editorContextIssue.Length > 0) throw new InvalidOperationException(_editorContextIssue);
        }
        catch (Exception exception)
        {
            InvalidateProbabilityPreview();
            if (!_showResults && (_executionOrderPending || _executionOrderIssue != exception.Message))
                PresentExecutionOrderFailure(exception.Message);
            if (saveDraft && IsUnfinishedTransformation(exception)) SaveDraft();
            _lastIssue = exception.Message;
            if (_start is not null) _start.Disabled = true;
            if (_status is not null) _status.Text = Explain(exception, "DraftCapture");
            return;
        }
        if (!saveDraft)
        {
            // Input and completion only refresh the estimate. Persistence, failure
            // recovery and navigation still use the normal workbench refresh.
            try { UpdateDraftProbability(draft); }
            catch (Exception ex)
            {
                InvalidateProbabilityPreview();
                if (!_showResults) PresentExecutionOrderFailure(ex.Message);
                AuxiliaryFailure(ex, "DraftPresentation");
            }
            return;
        }
        bool recoveredCapture = _persistence.ResolvePresentationFailure("DraftCapture", _ => true);
        // Older versions recorded this read-only capture under QueryAdmission.
        // Its original outer call site proves which operation has recovered;
        // a genuine compile/start failure must await a successful Search start.
        recoveredCapture |= _persistence.ResolvePresentationFailure("QueryAdmission", detail =>
            LegacyCaptureFailureFrom(detail, "UpdateDraftStatus"));
        recoveredCapture |= _persistence.ResolvePresentationFailure("DraftSave", detail =>
            LegacyCaptureFailureFrom(detail, "SaveDraft"));
        if (_start is not null) _start.Disabled = _presetBlocked.Count > 0 || _persistence.Runtime.HasSearchInFlight;
        TryAuxiliary(() =>
        {
            string serialized = UpdateDraftProbability(draft);
            if (serialized != _lastSaved && !_loadFailed && serialized != _restoredCaptureStamp)
            {
                _restoredCaptureStamp = null;
                TryAuxiliary(() => { _persistence.SaveWorkbench(draft); _lastSaved = serialized; }, "DraftSave");
                TryAuxiliary(UpdateResultNavigation, "ResultNavigation");
            }
        }, "DraftPresentation");
        if (_receiptRemaining <= 0 && (recoveredCapture || _persistence.UnsavedSearchMessageKey is not null ||
            _persistence.Workspace.AuxiliaryIssues.Count > 0 || _lastIssue.Length > 0 ||
            (_displayedAuxiliaryStatus is not null && _status?.Text == _displayedAuxiliaryStatus)))
            PresentSearchStatus(null);
        _lastIssue = "";
    }

    private WorkbenchSearchDraft CaptureExecutionDraft()
    {
        if (_loadFailed) throw new InvalidOperationException(_restoreFailure.Length == 0 ? "integration.load_shape" : _restoreFailure);
        if (_followLobby) SyncSearchLobby();
        if (_editorContextIssue.Length > 0) throw new InvalidOperationException(_editorContextIssue);
        return CaptureDraft();
    }

    private async void StartSearch()
    {
        if (OrdinarySearchUnavailable || _presetBlocked.Count > 0 || _persistence.Runtime.HasSearchInFlight) return;
        long requestedAt = Stopwatch.GetTimestamp();
        using var startupLog = RuntimeLog.SearchScope(Guid.NewGuid().ToString("N"));
        try
        {
            string attempt = Guid.NewGuid().ToString("N");
            _persistence.Feedback.Write("Search", attempt, "StartPressed", new { LogSessionId = RuntimeLog.SessionId, _followLobby });
            WorkbenchSearchDraft submitted;
            try { submitted = CaptureExecutionDraft(); }
            catch (Exception error)
            {
                _persistence.Feedback.Write("Search", attempt, "CaptureDraft", new { Error = error.ToString() }, outcome: "Failed");
                throw;
            }
            var pending = _persistence.Runtime.StartAsync(submitted, _runtime, _persistence.EffectiveSearchTarget, _persistence.SearchWorkers,
                IsInsideTree() ? GetTree() : null, requestedAt, attempt);
            if (!pending.IsCompleted) TryAuxiliary(() => LockForRun(true), "StartControls");
            var feasibility = await pending;
            if (!GodotObject.IsInstanceValid(this)) return;
            if (feasibility.IsImpossible)
            {
                ReceiptText(RolltheSpire2.Presentation.Ui1.SearchImpossibilityPresentation.Format(feasibility.Proof,
                    RolltheSpire2.Presentation.Localization.JsonUiTextProvider.Create(_language)));
                return;
            }
        }
        catch (OperationCanceledException)
        {
            if (GodotObject.IsInstanceValid(this)) TryAuxiliary(() => LockForRun(false), "CancelStartControls");
            return;
        }
        catch (Exception exception)
        {
            if (GodotObject.IsInstanceValid(this))
            {
                TryAuxiliary(() => LockForRun(false), "StartFailureControls");
                if (_status is not null) _status.Text = Explain(exception);
            }
            return;
        }
        _restoredCaptureStamp = null;
        InvalidateProbabilityPreview();
        _observedResultBatchId = _persistence.Workspace.ResultBatchId;
        _observedResultsRevision = _persistence.ResultsRevision;
        _resultPage = 0;
        _showResults = true;
        TryAuxiliary(() => ObserveWorkspaceRuntime(_persistence.Runtime.Snapshot), "StartProgress");
        TryAuxiliary(() => LockForRun(true), "StartControls");
        TryAuxiliary(RenderResults, "StartResults");
    }

    private void LockForRun(bool running)
    {
        if (running && _showRunConfiguration)
        {
            _showRunConfiguration = false;
            RefreshRunConfiguration();
        }
        if (running && _sidebarSettingsEntry is { ButtonPressed: true }) _sidebarSettingsEntry.ButtonPressed = false;
        if (_idleSearchSettings is not null) _idleSearchSettings.Visible = !running;
        if (_currentDomain is not null) _currentDomain.Visible = !_showResults;
        if (!running)
        {
            foreach(var (button,disabled) in _runBlocked) if(GodotObject.IsInstanceValid(button)) button.Disabled=disabled;
            _runBlocked.Clear();
        }
        else
        {
            foreach(var child in FindChildren("*", "BaseButton", true, false))
                if(child is BaseButton button && button != _sidebarSettingsEntry && button != _start && button != _savedResultsEntry && button != _retrySearchSave &&
                    !(_runtimeSurface?.IsAncestorOf(button) ?? false) && !(_familyRows?.IsAncestorOf(button) ?? false))
                { _runBlocked.TryAdd(button,button.Disabled); button.Disabled=true; }
        }
        if(_targetCount is not null) _targetCount.Editable=!running;
        if (_seedRange is not null) _seedRange.Disabled = running;
        if(_start is not null) { if(running) _start.Disabled=false; _start.Text=_text.Get(running?"integration.stop":"query.action.start"); }
        if(_runtimeSurface is not null) _runtimeSurface.Visible=_showResults;
        UpdateEditorVisibility();
        UpdateResearchNavigation();
        UpdateResultNavigation();
    }

    private void UpdateResultNavigation()
    {
        UpdateConditionActions();
        if (_savedResultsEntry is not null && GodotObject.IsInstanceValid(_savedResultsEntry))
        {
            int count = _showResults ? _visibleResultCount : ResultCount;
            if (!_showResults && !_persistence.Runtime.Receiving)
            {
                try { count = ResultGroups(CaptureDraft().ForNewSearch()).Sum(group => group.Rows.Count); }
                catch { count = 0; }
            }
            _savedResultsEntry.Text = _text.Format("workflow.results.view_last", count);
            UiTooltip.Set(_savedResultsEntry, _text.Get("workflow.results.saved_hint"));
        }
        if (_familyHeading is not null && GodotObject.IsInstanceValid(_familyHeading))
            _familyHeading.Text = _text.Get("workflow.current_conditions");
    }

    internal void ShowLastResults()
    {
        if (!_persistence.Runtime.Receiving)
        {
            try
            {
                _persistence.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(_runtime, _persistence.SearchEnvironment));
                _persistence.ActivateQueryResults(CaptureDraft().ForNewSearch());
            }
            catch (Exception ex) { ReceiptText(Explain(ex)); return; }
        }
        ShowCurrentSessionResults();
    }

    internal void ShowCurrentSessionResults()
    {
        SyncSavedResults();
        _resultPage = 0;
        _showResults = true;
        if (!_probabilityPending && (_persistence.ResultBatch?.Start is null || _runEta is null)) _analysisKey = "";
        RenderResults();
        LockForRun(_persistence.Runtime.Receiving);
        UpdateRuntimeVisibility();
    }
    private void RenderResults()
    {
        if(_resultRows is null) return;
        if (_start is not null && !_persistence.Runtime.Receiving)
            _start.Disabled = OrdinarySearchUnavailable || _presetBlocked.Count > 0 || _persistence.Runtime.HasManualCandidateValidation;
        foreach (var child in _resultRows.GetChildren())
        {
            _resultRows.RemoveChild(child); child.QueueFree();
        }
        var header = new HBoxContainer { Name = "ResultHeader" };
        header.AddThemeConstantOverride("separation", 12);
        _resultRows.AddChild(header);
        var groups = ResultGroups();
        _visibleResultCount = groups.Sum(group => group.Rows.Count);
        var activeRows = groups.FirstOrDefault(group => group.Active)?.Rows ?? [];
        bool multipleGroups = groups.Any(group => !group.Active);
        string counts = ResultCounts(activeRows, _persistence.ActiveHistory, _persistence.Workspace.ResultsSkipExactValidation);
        if (multipleGroups)
        {
            string previous = _text.Format("workbench.result_records_shown", _visibleResultCount - activeRows.Count);
            counts = activeRows.Count > 0 || _persistence.Runtime.Receiving ? counts + "　·　" + previous : previous;
        }
        var title = _p.Label(counts, 22);
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        if(!_persistence.Runtime.Receiving)
        {
            var back=_p.Button(_text.Get("integration.edit"));
            back.CustomMinimumSize = new Vector2(136, 34);
            back.AddThemeFontSizeOverride("font_size", 15);
            back.Pressed+=()=> { _showResults=false; Refresh(_language,_text); };
            header.AddChild(back);
        }
        if (_persistence.DisplayResults.Count > SearchWorkspace.ResultsPerQuery)
        {
            var retained = _p.Label(_text.Format("workflow.result_history_limit", SearchWorkspace.ResultsPerQuery), 15, true);
            retained.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _resultRows.AddChild(new RolltheSpire2.Ui.Components.WorkbenchHint(_persistence,
                "workflow.result_history_limit", retained, _text));
        }
        void AddWarning(string key)
        {
            var warning = _p.Label(_text.Get(key), 16, true);
            warning.AutowrapMode = TextServer.AutowrapMode.WordSmart; _resultRows.AddChild(warning);
        }
        if (activeRows.Any(result => result.ReplayEstimate?.Disposition == SearchDisposition.NoMatch))
            AddWarning("workflow.replay_non_hit_sample");
        if (_persistence.DisplaysPreviousRngRules) AddWarning("workflow.rng_history_warning");
        else if (_persistence.DisplaysPreviousTreasureRules) AddWarning("workflow.treasure_history_warning");
        if (groups.Any(group => group.Rows.Any(row => _persistence.IsHistoricalTrialMatch(row, group.History))))
            AddWarning("workflow.trial_history_warning");
        if (activeRows.Any(r => r.IsUnfiltered)) AddWarning("workflow.unfiltered_warning");
        if (activeRows.Any(r => !r.IsUnfiltered && r.EffectiveValidationDisposition == SearchDisposition.NotEvaluatedByPolicy))
            AddWarning("workflow.candidates_warning");
        RenderPendingCandidates(_resultRows);
        if (_visibleResultCount == 0 || _persistence.Runtime.Receiving && activeRows.Count == 0)
        {
            var empty = _p.Label(_persistence.Runtime.Receiving ? _text.Get("workflow.results.waiting") :
                _text.Get("workbench.results.empty_range"), 17, true);
            empty.AutowrapMode = TextServer.AutowrapMode.WordSmart; _resultRows.AddChild(empty);
        }
        RenderResultGroups(groups);
        if(_runtimeSurface is not null) _runtimeSurface.Visible=_showResults;
        UpdateRuntimeStats();
        UpdateResultNavigation();
    }
    private long _observedRunRevision = -1;
    private bool _observedReceiving;
    private void ObserveWorkspaceRuntime(SearchWorkspaceRuntimeSnapshot snapshot)
    {
        if (_observedRunRevision != snapshot.RunRevision || !ReferenceEquals(_runEta, snapshot.Eta))
        {
            _observedRunRevision = snapshot.RunRevision;
            if (snapshot.Eta is { } eta && snapshot.Progress is { } initial) BeginRuntimeProgress(eta, initial);
        }
        if (snapshot.Progress is { } progress) ObserveRuntimeProgress(progress);
        if (_observedReceiving != snapshot.Receiving)
        { _observedReceiving = snapshot.Receiving; LockForRun(snapshot.Receiving); }
    }
    private void PollProduction(double delta)
    {
        // Work is already received/checkpointed by the shared owner. This page
        // reads only metadata and renders; its lifetime never owns execution.
        if (!IsVisibleInTree()) return;
        var snapshot = _persistence.Runtime.Snapshot;
        // The final result can arrive a frame before the search finishes.
        bool resultControlsChanged = _showResults && _observedReceiving != snapshot.Receiving;
        TryAuxiliary(() => ObserveWorkspaceRuntime(snapshot), "ProgressPresentation");
        if (snapshot.Receiving || _showResults)
        {
            TryAuxiliary(UpdateRuntimeStats, "RuntimeStats");
            if (_receiptRemaining <= 0)
                TryAuxiliary(() => PresentSearchStatus(snapshot.Progress), "RunStatus");
        }
        if (resultControlsChanged || _observedResultsRevision != _persistence.ResultsRevision)
            TryAuxiliary(() =>
            {
                SyncSavedResults();
                if (_showResults) RenderResults();
                _observedResultsRevision = _persistence.ResultsRevision;
            }, "ResultPresentation");
        TryAuxiliary(PollCandidateValidation, "ManualValidationPresentation");
        if (_receiptRemaining > 0)
        {
            _receiptRemaining -= delta;
            if (_receiptRemaining <= 0 && string.IsNullOrEmpty(_lastIssue))
                TryAuxiliary(() => PresentSearchStatus(_lastProgress), "ReceiptPresentation");
        }
        _saveTick += delta;
        if (!_restored) return;
        bool edited = _checkEditedPreview;
        _checkEditedPreview = false;
        if (_saveTick < .75)
        {
            bool editable = !snapshot.Receiving && !_showResults;
            bool completed = _probabilityPending && _probabilityPreview.HasCompletion;
            if ((editable && edited) || (completed && (editable || _showResults && _runEta is not null &&
                _persistence.ResultBatch?.Start is not null)))
                TryAuxiliary(RefreshDuePreview, "WorkbenchRefresh");
            return;
        }
        _saveTick = 0;
        TryAuxiliary(() =>
        {
            if (!snapshot.Receiving && !_showResults) UpdateDraftStatus();
            PollProbabilityPreview();
            var flags = CaptureUiPreferences();
            if (_savedUiDomain != _selectedDomain || _savedUiFlags is null ||
                flags.Count != _savedUiFlags.Count || flags.Any(pair => !_savedUiFlags.TryGetValue(pair.Key, out bool value) || value != pair.Value))
            {
                _persistence.SaveWorkbenchPreferences(flags, _selectedDomain);
                _savedUiFlags = flags; _savedUiDomain = _selectedDomain;
                _lastPreferences = JsonSerializer.Serialize(flags) + _selectedDomain;
            }
            if (_showResults && _receiptRemaining <= 0) PresentSearchStatus(_lastProgress);
        }, "WorkbenchRefresh");
    }
    private void RefreshDuePreview()
    {
        // The editor can change while a worker runs. Submit its current request
        // before TryTake decides whether the completed result is still current.
        if (!_showResults) RefreshDraftStatus(saveDraft: false);
        PollProbabilityPreview();
    }

    internal void CloseSearch()
    {
        SuspendProbabilityPreview();
        TryAuxiliary(CloseAllPresetModals, "ClosePresetPresentation");
        if (!_persistence.Runtime.Receiving && !_loadFailed) SaveDraft();
        _checkEditedPreview = false;
        _persistence.Runtime.Close(IsInsideTree() ? GetTree() : null);
    }

    private void Receipt(string key)
    { if(_status is not null) _status.Text=_text.Get(key); _receiptRemaining=5; }
}
