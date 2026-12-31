using RolltheSpire2.Compatibility;
using Godot;
using RolltheSpire2.Core.Diagnostics;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Controllers;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Analysis;
using RolltheSpire2.Ui.Tooltips;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class WorkspaceShell
{
    private void CreatePredictor(string? initialSeed = null)
    {
        BuildPredictor(initialSeed);
        AnalyzeInitialSeed(initialSeed);
    }

    private void AnalyzeInitialSeed(string? initialSeed)
    {
        if (_predictor is { UsesOrdinaryEnvironment: true, OrdinaryData: null })
            _predictor.ShowAnalysisFailure("predictor.environment.unavailable");
        else if (initialSeed is not null ||
            (_liveRun == null && ProfileSeedRules.TryCanonicalizePredictionSeed(_runtime.Profile, _predictor!.CurrentDraft.RawSeed, out _, out _)))
            _predictorController!.AnalyzeCurrentDraft();
    }

    // Entering through a result supplies its own seed, roster and unlocks.
    // Keep the manual setup available without first predicting the previous seed.
    private void OpenRecordedPrediction(Action<AnalysisPageController> open, SeedSearchEnvironment? source,
        SearchResultFeedback? feedback = null)
    {
        bool created = _predictor is null;
        if (created)
        {
            BuildPredictor(null, source ?? SeedSearchEnvironment.Compatible);
            _predictor!.Visible = false;
        }
        try { _predictor!.WithResultSource(feedback, () => open(_predictorController!)); }
        catch
        {
            // An unreadable record may fail before the first prediction.
            // Keep the ordinary analysis tab usable in that case.
            if (created && _predictor!.LastRequest is null) AnalyzeInitialSeed(null);
            throw;
        }
        SelectTask(Workspace.Analysis);
        _predictor!.ShowLibraryReceipt(_predictorController!.ReopenedWithoutRequestedOpening ? UnavailableOpeningNotice() : "");
    }

    private void BuildPredictor(string? initialSeed, SeedSearchEnvironment? source = null)
    {
        var icons = new ReflectionGameIconResolver("predictor-workbench");
        var tooltip = AnchoredTooltipHost.CreateDefault();
        AddChild(tooltip); tooltip.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _predictor = new AnalysisPage(_runtime, icons, new NativeCharacterPoolIconProvider(icons),
            BaseGameModelKeys.Characters.All, tooltip);
        UiTooltip.AttachScope(_predictor, tooltip, this);
        _content.AddChild(_predictor); _predictor.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _predictor.CopySeedRequested += seed =>
        {
            DisplayServer.ClipboardSet(seed);
            var source = _predictor.FeedbackSource;
            Ui.Workspace.SearchResultFeedback.SeedCopied(seed, "Analysis", _persistence?.Feedback, source?.Row, source?.HistoryId);
        };
        _predictor.MismatchRequested += OpenMismatchFeedback;
        _predictor.FavoriteSeedRequested += FavoriteCurrentPrediction;
        var persistence = _persistence!;
        var mode = source ?? (_liveRun is null ? persistence.SearchEnvironment : SeedSearchEnvironment.Compatible);
        _predictorController = new AnalysisPageController(_predictor, _runtime,
            new NullRuntimePredictionDiagnosticSink(), persistence, (_, _, _) => { }, mode);
        var prior = persistence.PredictorFor(mode);
        var saved = prior ?? persistence.PredictorContext;
        var character = ModelKey.TryParseExact(saved.CharacterKey, out var key) && key.IsValid ? key : BaseGameModelKeys.Characters.Silent;
        _predictor.SetUnlockState(prior?.AllCharacterCardPoolsUnlocked);
        _predictor.SetPredictorContext(character, saved.Ascension, 1, 0,
            saved.AncientOptionConditions, prior?.PreferredOpeningRouteId ?? "",
            prior?.PreferredOpeningChoiceSlotIndex >= 0 ? prior.PreferredOpeningChoiceSlotIndex : null,
            prior?.PreferredRewardRouteGroupId ?? "", notify: false);
        _predictor.SetSeedText(initialSeed ?? saved.Seed ?? "", commit: true);
        _predictor.ApplyLocalization(JsonUiTextProvider.CreatePredictorUi13(_languageCode), RuntimeGameContentNameResolver.Create(_languageCode));
        if (_liveRun is null) _predictorController.RestorePartyConfiguration(saved, initialSeed is null);
    }
}
