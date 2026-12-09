using RolltheSpire2.Ui.Shell;
using RolltheSpire2.Ui.Workspace;
using Godot;
using System.Text.Json;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Controls.Pickers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private Control? _presetRoot;
    private SearchPresetSaveTransactionOverlay? _presetSave;
    private SearchConfirmationTransactionOverlay? _presetConfirm;
    private RelicPickerPanel? _presetIconPicker;
    private readonly Dictionary<BaseButton, bool> _presetBlocked = [];
    private SearchPresetSaveIntentKind _presetIntent;
    private SearchPresetDefinition? _presetSource;
    private SearchPresetCapture? _presetCapture;
    private Action? _presetCommit;
    private Button? _presetReturnFocus;
    private bool _closingPresets;
    private SearchPresetDefinition? _historyPreset;
    internal event Action? PresetsRequested;
    internal event Action? PresetsChanged;
    internal event Action<string>? PresetIssueReported;
    private bool TryResolvePreset(string id, out SearchPresetDefinition preset)
    {
        if (_historyPreset is { } h && h.Id == id) { preset = h; return true; }
        return _persistence.Presets.TryGet(id, out preset);
    }
    internal void EditLibraryPreset(SearchPresetDefinition? preset, bool metadata)
    {
        if (HasActiveSearch) throw new InvalidOperationException(_language == "zh" ? "请先停止当前搜索。" : "Stop the current search first.");
        _historyPreset = preset;
        OpenPresetSave(preset is null ? SearchPresetSaveIntentKind.CreateCurrentQuery : metadata
            ? SearchPresetSaveIntentKind.EditMetadata : SearchPresetSaveIntentKind.CreateFromExistingSnapshot, preset?.Id ?? "");
    }
    internal void RefreshPresetEnvironment(SearchPresetDefinition preset)
    {
        if (HasActiveSearch) throw new InvalidOperationException("Stop the current search first.");
        _persistence.EnsureEnvironment(SearchEnvironmentSignatureBuilder.Capture(_runtime, _persistence.SearchEnvironment));
        if (!SearchEnvironmentIdentity.IsComparable(_persistence.Environment) &&
            !RecordDisplayEnvironment.HasAllDomains(_persistence.Environment))
            throw new InvalidOperationException(_language == "zh" ? "当前无法读取运行环境，原预设已保留。" : "The current environment could not be read. The original preset is preserved.");
        _persistence.Presets.UpdateUserEnvironment(preset.Id, _persistence.Environment);
        PresetsChanged?.Invoke();
    }
    internal void LoadQueryHistory(QueryHistoryEntry record, string title)
    {
        if (HasActiveSearch) throw new InvalidOperationException("Stop the current search before applying a preset.");
        // This command reopens the recorded search, including its choice of rules.
        // Historical builds authored searches against the installed game and profile.
        var original = record.Draft.Environment ?? SeedSearchEnvironment.Compatible;
        if (original != _persistence.SearchEnvironment) _persistence.SetSearchEnvironment(original);
        RestorePreset(record.AsPreset(title), render: true, historyId: record.Id);
    }

    internal void SetSearchMode(bool multiplayer, bool render = true)
    {
        if (_persistence.Runtime.Receiving) return;
        MarkSearchContextManual();
        if (multiplayer && (!_partyConfigured || (!_multiplayer && _useFullUnlocks))) UseManualPartyUnlocks();
        _multiplayer = multiplayer;
        _seat = Math.Min(_seat, multiplayer ? _playerCount - 1 : 0);
        if (render) Refresh(_language, _text); else RefreshEditorContexts(false);
    }

    private void AttachPresetOverlays(Control shell)
    {
        _presetRoot = new Control { Name = "WorkbenchPresets", MouseFilter = MouseFilterEnum.Ignore };
        _presetRoot.Theme = RolltheSpire2.Ui.Theme.MainPanelTheme.Create();
        SearchTooltip.AttachScope(_presetRoot, this);
        shell.AddChild(_presetRoot); _presetRoot.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var tooltip = new AnchoredTooltipHost(new RuntimeRelicTooltipResolver(), new RuntimePotionTooltipResolver(), new RuntimeCardTooltipResolver());
        _presetSave = new(_icons, tooltip);
        _presetSave.Theme = RolltheSpire2.Ui.Theme.MainPanelTheme.Create();
        _presetConfirm = new();
        _presetConfirm.Theme = RolltheSpire2.Ui.Theme.MainPanelTheme.Create();
        _presetIconPicker = new(_icons, tooltip);
        _presetIconPicker.Theme = RolltheSpire2.Ui.Theme.MainPanelTheme.Create();
        foreach (var child in new Control[] { _presetSave, _presetConfirm, _presetIconPicker, tooltip })
        { _presetRoot.AddChild(child); child.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); }
        _presetSave.SaveRequested += CommitPresetSave;
        _presetSave.Cancelled += FinishPresetModal;
        _presetConfirm.Confirmed += () =>
        {
            var commit = _presetCommit; _presetCommit = null;
            try { commit?.Invoke(); }
            catch (Exception ex) { if (_presetSave.IsOpen) _presetSave.ShowValidationError(PresetIssue(ex)); else PresetIssueReported?.Invoke(PresetIssue(ex)); }
            FinishPresetModal();
        };
        _presetConfirm.Cancelled += () => { _presetCommit = null; FinishPresetModal(); };
        _presetIconPicker.Closed += () => { if (!_closingPresets) _presetSave.FocusAfterChildPicker(0); };
        _presetSave.VisualIconRequested += slot =>
        {
            var candidates = MegaCrit.Sts2.Core.Models.ModelDb.AllRelics.Select(r => new ModelKey(r.Id.Category, r.Id.Entry)).ToArray();
            _presetIconPicker.Open(new RelicPickerRequest(_language == "zh" ? "选择标记" : "Choose icon", candidates,
                _presetSave.GetVisualIcon(slot), [], new Dictionary<ModelKey, RelicPickerCategory>(), true,
                GameContentKind.Relic, IconVariant.Small, key => _presetSave.SetVisualIcon(slot, key)));
        };
    }

    private void LocalizePresets()
    {
        var text = JsonUiTextProvider.CreatePredictorUi13(_language);
        var names = RuntimeGameContentNameResolver.Create(_language);
        _presetSave!.ApplyLocalization(text, names);
        _presetIconPicker!.ApplyLocalization(text, names);
    }

    private void BeginPresetModal()
    {
        if (_presetBlocked.Count == 0)
        {
            _presetReturnFocus = GetViewport().GuiGetFocusOwner() as Button;
            foreach (var node in FindChildren("*", "BaseButton", true, false))
                if (node is BaseButton button) { _presetBlocked[button] = button.Disabled; button.Disabled = true; }
        }
        ModalChanged?.Invoke(true);
    }

    private void FinishPresetModal()
    {
        if (_closingPresets || _presetSave?.IsOpen == true || _presetConfirm?.IsOpen == true) return;
        foreach (var (button, disabled) in _presetBlocked)
            if (GodotObject.IsInstanceValid(button)) button.Disabled = disabled;
        _presetBlocked.Clear(); ModalChanged?.Invoke(false);
        if (_presetReturnFocus is not null && GodotObject.IsInstanceValid(_presetReturnFocus)) _presetReturnFocus.GrabFocus();
    }

    private void OpenPresets()
    {
        PresetsRequested?.Invoke();
    }

    private void OpenPresetSave(SearchPresetSaveIntentKind intent, string sourceId)
    {
        if (_persistence.Runtime.Receiving || _presetSave is null) return;
        try
        {
            _presetIntent = intent;
            _presetSource = TryResolvePreset(sourceId, out var source) ? source : null;
            _presetCapture = intent == SearchPresetSaveIntentKind.CreateCurrentQuery ? CapturePreset() : null;
            LocalizePresets(); BeginPresetModal();
            _presetSave.OpenCreate(_language == "zh" ? "保存预设" : "Save preset",
                // Editable/save-by-name text stays literal across UI language changes.
                _presetSource?.Title ?? "",
                _presetSource?.Description ?? "", _presetSource?.VisualIcons.Where(i => i.TryGetModelKey(out _))
                    .Select(i => { i.TryGetModelKey(out var key); return key; }).ToArray());
        }
        catch (Exception ex) { ReceiptText(PresetIssue(ex)); PresetIssueReported?.Invoke(PresetIssue(ex)); }
    }

    private void CommitPresetSave()
    {
        string title = _presetSave!.TitleText.Trim(), description = _presetSave.DescriptionText.Trim();
        var icons = _presetSave.SelectedRelicIcons.Select(SearchPresetVisualIconRef.FromRelic).ToArray();
        if (title.Length == 0) return;
        bool duplicate = _persistence.Presets.TryGetUserByName(title, out var sameName);
        if (_presetIntent == SearchPresetSaveIntentKind.EditMetadata && duplicate && sameName.Id != _presetSource?.Id)
        { _presetSave.ShowValidationError(_language == "zh" ? "此名称已被另一预设使用。" : "Another preset already uses this name."); return; }
        void Save()
        {
            var catalog = _persistence.Presets;
            var saved = _presetIntent switch
            {
                SearchPresetSaveIntentKind.EditMetadata => catalog.UpdateUserMetadata(_presetSource!.Id, title, description, icons),
                SearchPresetSaveIntentKind.CreateFromExistingSnapshot => catalog.SaveUserPresetFromExisting(title, description, icons, _presetSource!),
                _ => catalog.SaveUserPreset(title, description, icons, _presetCapture!)
            };
            _persistence.PruneAndFlushQueryHistory();
            _presetSave.CloseCommitted(); FinishPresetModal(); PresetsChanged?.Invoke();
            ReceiptText((_language == "zh" ? "已保存预设：" : "Saved preset: ") + saved.Title);
        }
        if (duplicate && _presetIntent != SearchPresetSaveIntentKind.EditMetadata)
            ConfirmPreset(_language == "zh" ? "更新已有预设" : "Update existing preset", title, Save);
        else try { Save(); } catch (Exception ex) { _presetSave.ShowValidationError(PresetIssue(ex)); }
    }

    private void ConfirmPreset(string title, string name, Action commit)
    {
        _presetCommit = commit;
        _presetConfirm!.Open(title, name, _language == "zh" ? "确认" : "Confirm", _language == "zh" ? "取消" : "Cancel");
    }

    private bool ClosePresetModal()
    {
        if (_presetIconPicker?.IsOpen == true) { _presetIconPicker.Cancel(); return true; }
        if (_presetConfirm?.IsOpen == true) { _presetConfirm.Cancel(); return true; }
        if (_presetSave?.IsOpen == true) { _presetSave.Cancel(); return true; }
        return false;
    }

    private void CloseAllPresetModals()
    {
        _closingPresets = true;
        while (ClosePresetModal()) { }
        _closingPresets = false; FinishPresetModal();
    }

    private void ReceiptText(string text)
    {
        if (_status is not null) _status.Text = text;
        _receiptRemaining = 5;
    }

    private string PresetIssue(Exception ex) => _text.Get("issues.preset_use_failed") + "\n" + Explain(ex, "Preset");

    internal SearchPresetCapture CapturePreset(WorkbenchSearchDraft? authored = null)
    {
        if (_loadFailed) throw new InvalidOperationException("integration.load_shape");
        var draft = (authored ?? CaptureDraft().ForNewSearch()).WithoutCapturedAuthority();
        var time = DateTimeOffset.UtcNow;
        var probability = SearchPresetProbabilitySnapshot.Unavailable(time);
        SearchPresetContentMarker? marker = null;
        var provenance = SearchPresetProvenance.Unknown(_runtime.Detection.NormalizedVersion, time);
        try
        {
            var environment = RuntimeAuthorityEnvironment.Current;
            var ordinary = SeedSearchEnvironmentInputs.Ordinary(draft.Environment, _runtime);
            var authority = ordinary?.RuntimeAuthority ?? environment.Authority;
            var interpretation = ordinary is null ? environment.Interpretation : RuntimeAuthorityInterpreter.Interpret(authority);
            var content = new SearchEnvironmentSignature { GameVersionIdentity = authority.GameVersion };
            SearchEnvironmentSignatureBuilder.RecordSemanticContent(content, authority);
            if (content.SemanticDomains.Count > 0 || content.SemanticOverallHash.Length > 0)
                marker = SearchPresetContentMarker.From(content);
            // The environment's unlock coverage describes the local profile,
            // not a whole party. Per-seat unlock snapshots remain in the draft.
            string unlock = draft.UseFullUnlocks ? SearchPresetUnlockKinds.Full : draft.Players.Count > 0 ? SearchPresetUnlockKinds.Unknown : interpretation.VanillaUnlockStatus switch
            {
                VanillaUnlockOverallStatus.Full => SearchPresetUnlockKinds.Full,
                VanillaUnlockOverallStatus.Partial => SearchPresetUnlockKinds.Partial,
                _ => SearchPresetUnlockKinds.Unknown
            };
            provenance = new SearchPresetProvenance(
                string.IsNullOrWhiteSpace(authority.GameVersion) ? _runtime.Detection.DisplayVersion : authority.GameVersion,
                authority.FingerprintSchemaVersion,
                authority.Fingerprint.OverallSemanticHash ?? string.Empty,
                interpretation.EnvironmentStatus.ToString(),
                interpretation.MatchedBaselineGameVersion ?? string.Empty,
                interpretation.ComparisonBaselineGameVersion ?? string.Empty,
                interpretation.EnvironmentReason ?? string.Empty,
                unlock, time);
        }
        catch (Exception ex)
        {
            RuntimeLog.Info("workbenchPresetProvenanceUnavailable=" + ex.Message);
        }
        try
        {
            var compiled = draft.Compile(_runtime, out _);
            if (compiled.Context.Party is null)
                probability = SearchPresetProbabilitySnapshot.From(SearchProbabilityPresentationBuilder.Build(compiled), time);
            else
            {
                // The same whole-table estimator used by the workbench already
                // accounts for shared facts and personal-condition approximations.
                var joint = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(compiled));
                var status = joint.ExactlyImpossible ? SearchProbabilityQuickViewStatus.Impossible
                    : joint.JointlyPriced ? SearchProbabilityQuickViewStatus.Complete
                    : joint.PartiallyPriced ? SearchProbabilityQuickViewStatus.Partial
                    : SearchProbabilityQuickViewStatus.Unavailable;
                probability = new SearchPresetProbabilitySnapshot(status.ToString(),
                    status == SearchProbabilityQuickViewStatus.Impossible ? 0d
                        : status == SearchProbabilityQuickViewStatus.Complete ? joint.Probability : null, time);
            }
        }
        catch (Exception ex)
        {
            // Historical metadata must never prevent saving authored intent.
            RuntimeLog.Info("workbenchPresetProbabilityUnavailable=" + ex.Message);
        }
        return new(draft.Character, draft.Ascension, draft.ToPresetIntent(), RolltheSpire2.Ui.Workspace.SearchQueryProjection.CountConditions(draft.Query),
            probability, provenance, time) { MarkedEnvironment = marker };
    }

    private WorkbenchSearchDraft ResolvePresetDraft(SearchPresetDefinition preset)
    {
        var (content, encounters) = SeedSearchEnvironmentInputs.Catalogs(_persistence.SearchEnvironment, _runtime);
        var resolution = SearchPresetCompatibilityResolver.ResolveWorkbench(preset, content, encounters);
        var draft = resolution.CanLoad ? resolution.Draft! : throw new InvalidOperationException(
            "ui1.preset.intent_unresolved\n" + resolution.Issue + "\n" +
            string.Join("\n", resolution.Unresolved.Select(r => $"{r.Path}: {r.StableIdentity}")));
        return BindPresetEnvironment(NormalizeEditableAncientPremises(draft));
    }

    // The former editable Pandora assumption is now derived from the starting deck.
    // Keep the archived preset and every stored execution request as authored.
    private static WorkbenchSearchDraft NormalizeEditableAncientPremises(WorkbenchSearchDraft draft)
    {
        return draft with
        {
            AncientPremises = draft.AncientPremises with { DarvAllowPandorasBoxRelicSet = true },
            Query = draft.Query with
            {
                Players = draft.Query.Players.Select(player => player with
                {
                    AncientPremises = player.AncientPremises with { DarvAllowPandorasBoxRelicSet = true }
                }).ToArray()
            }
        };
    }

    private WorkbenchSearchDraft BindPresetEnvironment(WorkbenchSearchDraft draft, SeedSearchEnvironment? targetEnvironment = null)
    {
        var selected = targetEnvironment ?? _persistence.SearchEnvironment;
        draft = draft with { Environment = selected, UseFullUnlocks = draft.UseFullUnlocks &&
            (draft.Environment != SeedSearchEnvironment.Ordinary || selected == SeedSearchEnvironment.Ordinary) };
        if (SeedSearchEnvironmentInputs.Ordinary(selected, _runtime) is { } data)
        {
            if (draft.Query.CustomRun is { ChangesRules: true })
                throw new InvalidOperationException("query.environment.requires_compatible");
            return (draft with { UseFullUnlocks = true, SoloLobbyUnlocks = null })
                .BindPresetIntent(_runtime, slot => (data.FullUnlocks(), "AssumedFullyUnlocked")) with
                { Query = draft.Query with { CustomRun = null } };
        }
        if (draft.UseFullUnlocks)
            return draft.BindPresetIntent(_runtime, slot => ManualSeatUnlocks(slot, true));
        if (draft.Players.Count == 0 && SearchLobbyAvailable() && _entryLobby is { } solo && LobbyUnlockReadout.IsSingleplayer(solo))
        {
            if (solo.Players.Count == 1 && solo.Players[0] is { slotId: 0 } local &&
                local.id == solo.NetService.NetId &&
                local.unlockState is { UnlockedEpochs: not null, EncountersSeen: not null } unlocks)
                return draft.BindPresetIntent(_runtime, slot => ManualSeatUnlocks(slot)) with
                    { SoloLobbyUnlocks = LobbyUnlockReadout.Copy(unlocks) };
        }
        var lobby = IsInsideTree() ? LobbyUnlockReadout.Find(GetTree().Root) : null;
        var players = lobby is null ? null : LobbyUnlockReadout.ReadSearchPartyPlayers(lobby, MaximumPreviewPlayers);
        return draft.BindPresetIntent(_runtime, slot => players?.Length == draft.Players.Count
            ? ReadSeatUnlocks(players[slot].unlockState) : ManualSeatUnlocks(slot));
    }

    internal void ApplyPreset(SearchPresetDefinition preset, bool render = true) => RestorePreset(preset, render);

    private WorkbenchSearchDraft RestorePreset(SearchPresetDefinition preset, bool render, string? historyId = null)
    {
        if (_persistence.Runtime.Receiving) throw new InvalidOperationException("Stop the current search before applying a preset.");
        using var observation = _editorInputs.Observe(_runtime);
        var draft = ResolvePresetDraft(preset);
        var expected = _editorInputs.Compile(draft, _runtime);
        bool rebuilt = preset.Workbench?.HasEditorSnapshots == true && !draft.HasEditorSnapshots;
        try { VerifyPresetRestore(draft, expected); }
        catch (InvalidOperationException) when (draft.HasEditorSnapshots)
        {
            // Optional editor state can refer to a retired mode even when every active
            // condition still exists. Prove the current editor can represent that query.
            draft = draft.WithoutEditorSnapshots();
            VerifyPresetRestore(draft, expected);
            rebuilt = true;
        }
        if (_loadFailed)
        {
            _persistence.RecoverWorkbench(draft);
            _loadFailed = false;
            _restoreFailure = _lastIssue = "";
            _persistence.ResolvePresentationFailure("WorkbenchRestore");
        }
        else _persistence.SaveWorkbench(draft);
        _lastSaved = JsonSerializer.Serialize(draft);
        RestoreDraft(draft, render: false);
        _persistence.PreferredHistoryId = historyId;
        if (draft.Players.Any(p => p.UnlockSource == "CapturedLobbySlot"))
        {
            _readLobby = LobbyUnlockReadout.Find(GetTree().Root);
        }
        _showResults = false; _analysisKey = "";
        if (render) Refresh(_language, _text);
        if (rebuilt) ReceiptText(_language == "zh" ? "已按生效条件重建旧预设的编辑页。" : "Rebuilt the preset editor from its active conditions.");
        return draft;
    }

    private void VerifyPresetRestore(WorkbenchSearchDraft draft, CompiledSearch expected)
    {
        // A disposable editor transaction proves the entire roster and grammar can
        // survive current editor legality checks before touching the user's drafts.
        var probe = new QueryWorkbenchFrame(_runtime, _persistence) { _editorInputs = _editorInputs };
        try
        {
            probe.RestoreDraft(draft, render: false, migrateLegacyTransformations: false);
            var restored = probe.CaptureDraft().WithoutCapturedAuthority();
            if (!SamePresetSemantics(expected, _editorInputs.Compile(restored, _runtime)) ||
                draft.AncientEditor is not null && JsonSerializer.Serialize(draft.AncientEditor) != JsonSerializer.Serialize(restored.AncientEditor) ||
                draft.PartyAncientEditor is not null && JsonSerializer.Serialize(draft.PartyAncientEditor) != JsonSerializer.Serialize(restored.PartyAncientEditor) ||
                draft.NeowEditor is not null && JsonSerializer.Serialize(draft.NeowEditor) != JsonSerializer.Serialize(restored.NeowEditor) ||
                !SameEventEditorState(draft.EventEditor, restored.EventEditor, draft.Query) ||
                draft.TransformationEditor is not null && JsonSerializer.Serialize(draft.TransformationEditor) != JsonSerializer.Serialize(restored.TransformationEditor) ||
                !SameCollectionSnapshot(draft.CombatRewardEditor, restored.CombatRewardEditor) ||
                draft.Players.Any(p => p.AncientEditor is not null && JsonSerializer.Serialize(p.AncientEditor) != JsonSerializer.Serialize(restored.Players[p.Slot].AncientEditor) ||
                    p.NeowEditor is not null && JsonSerializer.Serialize(p.NeowEditor) != JsonSerializer.Serialize(restored.Players[p.Slot].NeowEditor) ||
                    !SameEventEditorState(p.EventEditor, restored.Players[p.Slot].EventEditor, draft.Query.Players[p.Slot].Conditions) ||
                    !SameCollectionSnapshot(p.CombatRewardEditor, restored.Players[p.Slot].CombatRewardEditor)))
                throw new InvalidOperationException("integration.load_shape");
        }
        finally { probe._characterIcons.Dispose(); probe.Free(); }
    }

    private static bool SameEventEditorState(EventEditorStateSnapshot? expected, EventEditorStateSnapshot? actual, SearchQuery query)
    {
        if (expected is null) return true;
        // Legacy state could not represent a color present in the semantic query.
        if (expected is { CharacterColor: -1, CharacterColorKey: null } && actual is { CharacterColor: -1, CharacterColorKey: { } color } &&
            query.EventResultConditions.Any(condition => condition.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor &&
                condition.TargetKey == color))
            expected = expected with { CharacterColorKey = color };
        return JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(actual);
    }

    private static bool SameCollectionSnapshot(CombatReward.CombatRewardSearchDraft? expected, CombatReward.CombatRewardSearchDraft? actual)
    {
        if (expected is null) return true;
        if (actual is null || expected.ExclusionBattleCount != actual.ExclusionBattleCount || expected.CollectionMode != actual.CollectionMode) return false;
        var left = expected.ExcludedCollection;
        var right = actual.ExcludedCollection;
        if (left is null || right is null) return left is null && right is null;
        return left.Id == right.Id && left.Name == right.Name && left.Revision == right.Revision && left.UpdatedAtUtc == right.UpdatedAtUtc &&
            left.Cards is not null && right.Cards is not null &&
            new HashSet<ModelKey>(left.Cards, ModelKeyComparer.Instance).SetEquals(right.Cards);
    }

    private static bool SamePresetSemantics(CompiledSearch expected, CompiledSearch actual)
    {
        // Event scenario identity includes capture timestamps. Compare both fresh
        // pool/target contents under the same authority object; keep all predicates,
        // premises and actual context fingerprints. No production fingerprint or
        // pool authority changes, and no runtime pool is written into the preset.
        Core.Prediction.MorphicGroveScenario? Comparable(Core.Prediction.MorphicGroveScenario? value,
            Core.Prediction.MorphicGroveScenario? reference)
        {
            if (value is null || reference is null) return value;
            if (value.Authority.UnlockSnapshotFingerprint != reference.Authority.UnlockSnapshotFingerprint ||
                value.Authority.CatalogFingerprint != reference.Authority.CatalogFingerprint ||
                value.Authority.EffectSnapshotFingerprint != reference.Authority.EffectSnapshotFingerprint ||
                value.Authority.WorldSnapshotFingerprint != reference.Authority.WorldSnapshotFingerprint) return value;
            return new(reference.Authority, value.Premises, value.Targets);
        }
        SearchQuery Bind(SearchQuery value, SearchQuery reference) => value with
        {
            EventResultConditions = value.EventResultConditions.Select(c => c with { MorphicGroveScenario = Comparable(c.MorphicGroveScenario,
                reference.EventResultConditions.FirstOrDefault(r => r.Kind == c.Kind)?.MorphicGroveScenario) }).ToArray(),
            TransformationAggregate = value.TransformationAggregate is { } t ? t with
                { EventScenario = Comparable(t.EventScenario, reference.TransformationAggregate?.EventScenario) } : null,
            Players = value.Players.Select(p => p with { Conditions = Bind(p.Conditions,
                reference.Players.FirstOrDefault(r => r.Slot == p.Slot)?.Conditions ?? SearchQuery.Empty) }).ToArray()
        };
        return expected.SemanticFingerprint == SearchCompiler.Compile(Bind(actual.Query, expected.Query), actual.Context).SemanticFingerprint;
    }

}
