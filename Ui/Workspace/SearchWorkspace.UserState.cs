using RolltheSpire2.Infrastructure.Persistence;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Contracts;
using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.DeveloperNotes;
using RolltheSpire2.Ui.Settings;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Workspace;

internal readonly record struct InRunLauncherPreferences(bool ShowPrediction, string LanguageOverride,
    bool ShowConsole, double ConsoleVerticalPercent, double ConsoleScalePercent)
{
    internal static InRunLauncherPreferences Defaults { get; } = From(new());

    internal static InRunLauncherPreferences From(UserPreferencesDocument preferences)
    {
        var (vertical, scale) = NormalizeConsolePlacement(preferences.InRunConsoleVerticalPercent, preferences.InRunConsoleScalePercent);
        string language = preferences.LanguageOverride is "zh" or "en" ? preferences.LanguageOverride : string.Empty;
        return new(preferences.ShowInRunPredictionEntry || preferences.PersistentSearch, language,
            preferences.ShowInRunConsole, vertical, scale);
    }

    internal static (double Vertical, double Scale) NormalizeConsolePlacement(double vertical, double scale) =>
        (double.IsFinite(vertical) ? Math.Clamp(vertical, 10, 90) : 50,
            double.IsFinite(scale) ? Math.Clamp(scale, 75, 125) : 100);
}

internal sealed partial class SearchWorkspace
{
    private const double PreferenceDebounceSeconds = 0.60;
    private UserPreferencesDocument _preferences;
    private PredictorContextDocument _predictorContext;
    private bool _preferencesDirty;
    internal bool PreferencesSaveFailed => _preferencesDirty && _documentFailures.ContainsKey("user_preferences.json");
    private bool _predictorContextDirty;
    private double _preferencesDirtyAge;
    private double _predictorContextDirtyAge;
    public PredictorContextDocument PredictorContext => _predictorContext;
    public void FlushPredictorContext() => FlushDocument(ref _predictorContextDirty, ref _predictorContextDirtyAge, "predictor_context.json", _predictorContext);
    public void FlushPreferences()
    {
        InitializeFeaturePreferences();
        FlushDocument(ref _preferencesDirty, ref _preferencesDirtyAge, "user_preferences.json", _preferences);
    }
    private void MarkPreferencesDirty() { _preferencesDirty = true; _preferencesDirtyAge = 0d; }
    private void MarkPredictorContextDirty() { _predictorContextDirty = true; _predictorContextDirtyAge = 0d; }

    public UserPreferencesDocument Preferences => _preferences;

    internal const Key DefaultMainMenuLauncherShortcut = Key.F7 | (Key)KeyModifierMask.MaskCtrl;

    internal void SetMainMenuLauncherShortcut(Key chord)
    {
        if (_preferences.MainMenuLauncherShortcut == chord) return;
        _preferences.MainMenuLauncherShortcut = chord;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal void SetMainMenuLauncherHidden(bool hidden)
    {
        if (_preferences.MainMenuLauncherHidden == hidden) return;
        _preferences.MainMenuLauncherHidden = hidden;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal void SaveMainMenuLauncherPosition(float x, float y)
    {
        _preferences.MainMenuLauncherX = x;
        _preferences.MainMenuLauncherY = y;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal void SetCrystalSphereOptions(bool? avoidCurse = null, bool? includeDriftwood = null,
        bool? includeEnchantments = null, bool? transparentMask = null)
    {
        InitializeFeaturePreferences();
        InRunFeaturePreferences.SetCrystalSphere(_directory, avoidCurse, includeDriftwood, includeEnchantments, transparentMask);
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal int SearchWorkers => ResolveSearchWorkers(_preferences.SearchWorkerBudget, System.Environment.ProcessorCount);

    internal static int ResolveSearchWorkers(int? savedBudget, int logicalProcessors) =>
        Math.Clamp(savedBudget ?? Math.Max(1, logicalProcessors / 2), 1, 64);

    internal void SetSearchWorkerBudget(int? budget)
    {
        _preferences.SearchWorkerBudget = budget.HasValue ? Math.Clamp(budget.Value, 1, 64) : null;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetGpuRootBatchSize(int size)
    {
        _preferences.GpuRootBatchSize = GpuRootBatchSizes.Normalize(size);
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetCompatibleSeedHash(bool enabled)
    {
        _preferences.UseCompatibleSeedHash = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetLowerSearchFrameRate(bool enabled)
    {
        _preferences.LowerSearchFrameRate = enabled;
        Runtime.RefreshSearchFrameRate();
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetAllowAnyCombatRewardOpening(bool enabled)
    {
        _preferences.AllowAnyCombatRewardOpening = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    public void SetSkipExactValidation(bool enabled)
    {
        _preferences.SkipExactValidation = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetGpuPowerDiagnosticsEnabled(bool enabled)
    {
        _preferences.EnableGpuPowerDiagnostics = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal MapLossyOptions MapLossyPreferences =>
        new MapLossyOptions(_preferences.MapLossyEnabled, _preferences.MapLossyGpuBatchSize).Normalize();

    public void SetMapLossyEnabled(bool enabled)
    {
        _preferences.MapLossyEnabled = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    public void SetMapLossyGpuBatchSize(int size)
    {
        _preferences.MapLossyGpuBatchSize = new MapLossyOptions(GpuBatchSize: size).Normalize().GpuBatchSize;
        MarkPreferencesDirty(); FlushPreferences();
    }

    public void ResetMapLossyPreferences()
    {
        _preferences.MapLossyEnabled = false;
        _preferences.MapLossyGpuBatchSize = MapLossyOptions.DefaultGpuBatchSize;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal string? ReadNotesVersion(string chapterId) => _preferences.ReadNotesVersions.GetValueOrDefault(chapterId);

    public bool NeedsNotesAcknowledgement(DeveloperNotesChapter chapter) => chapter.NeedsAcknowledgement(ReadNotesVersion(chapter.Id));

    public void AcknowledgeNotesChapter(DeveloperNotesChapter chapter)
    {
        if (!NeedsNotesAcknowledgement(chapter) || string.IsNullOrWhiteSpace(chapter.AcknowledgementVersion)) return;
        _preferences.ReadNotesVersions[chapter.Id] = chapter.AcknowledgementVersion;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetPersistentSearch(bool enabled)
    {
        if (_preferences.PersistentSearch == enabled) return;
        _preferences.PersistentSearch = enabled;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    public void SetShowInRunPredictionEntry(bool enabled)
    {
        if (_preferences.ShowInRunPredictionEntry == enabled) return;
        _preferences.ShowInRunPredictionEntry = enabled;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal void SetShowDeadSeedResearch(bool enabled)
    {
        if (_preferences.ShowDeadSeedResearch == enabled) return;
        _preferences.ShowDeadSeedResearch = enabled;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    public void SetInRunConsole(bool enabled, double verticalPercent, double scalePercent)
    {
        _preferences.ShowInRunConsole = enabled;
        (_preferences.InRunConsoleVerticalPercent, _preferences.InRunConsoleScalePercent) =
            InRunLauncherPreferences.NormalizeConsolePlacement(verticalPercent, scalePercent);
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetWorkbenchSearchMode(string mode)
    {
        _preferences.SearchMode = mode == "CPU" ? "CPU" : "Auto";
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SaveWorkbenchPreferences(IReadOnlyDictionary<string, bool> flags, string page)
    {
        _preferences.WorkbenchFlags = new(flags);
        _preferences.WorkbenchPage = page;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal void InitializeWorkbenchCursor() => EnsureCursorInitialized();

    public void SetLanguageOverride(string language)
    {
        InitializeFeaturePreferences();
        _preferences.LanguageOverride = language is "en" or "zh" ? language : string.Empty;
        InRunFeaturePreferences.SetLanguage(_directory, _preferences.LanguageOverride);
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal static string NormalizeFontChoice(string? choice) => choice is "game-serif" or "game-sans" ? choice : "game-serif";

    internal void SetFontChoice(string choice)
    {
        _preferences.FontChoice = NormalizeFontChoice(choice);
        InRunFeaturePreferences.SetFont(_directory, _preferences.FontChoice);
        MarkPreferencesDirty(); FlushPreferences();
    }

    public void SetActInformationIdentityGuideExpanded(bool expanded)
    {
        if (_preferences.ActInformationIdentityGuideExpanded == expanded) return;
        _preferences.ActInformationIdentityGuideExpanded = expanded;
        MarkPreferencesDirty();
        FlushPreferences();
    }

    public void SetActInformationMapGuideExpanded(bool expanded)
    {
        if (_preferences.ActInformationMapGuideExpanded == expanded) return;
        _preferences.ActInformationMapGuideExpanded = expanded;
        _preferences.ActInformationGuideExpanded = expanded;
        MarkPreferencesDirty();
        FlushPreferences();
    }
    public void SetLastPage(string pageKey)
    {
        string normalized = pageKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized) ||
            string.Equals(_preferences.LastPage, normalized, StringComparison.Ordinal))
        {
            return;
        }
        _preferences.LastPage = normalized;
        MarkPreferencesDirty();
    }

    public void SetShowOfficialPresets(bool show)
    {
        if (_preferences.ShowOfficialPresets == show)
            return;
        _preferences.ShowOfficialPresets = show;
        MarkPreferencesDirty();
    }

    public void SavePredictorContext(
        string seed,
        ModelKey characterKey,
        int ascension,
        int playersCount,
        int playerSlotIndex,
        bool? allCharacterCardPoolsUnlocked,
        AncientOptionConditionProfile conditions,
        string preferredOpeningRouteId,
        int? preferredOpeningChoiceSlotIndex,
        string preferredRewardRouteGroupId)
    {
        _predictorContext.Seed = seed?.Trim() ?? string.Empty;
        _predictorContext.CharacterKey = characterKey.Serialized;
        _predictorContext.Ascension = Math.Clamp(ascension, SeedPredictionInputLimits.MinimumAscension, SeedPredictionInputLimits.MaximumAscension);
        _predictorContext.PlayersCount = Math.Clamp(playersCount, SeedPredictionInputLimits.MinimumPlayers, SeedPredictionInputLimits.MaximumPlayers);
        _predictorContext.PlayerSlotIndex = Math.Clamp(playerSlotIndex, 0, Math.Max(0, _predictorContext.PlayersCount - 1));
        // Last-known Predictor display context only. A subsequent analysis still
        // captures fresh immutable Runtime Authority before prediction.
        _predictorContext.AllCharacterCardPoolsUnlocked = allCharacterCardPoolsUnlocked;
        _predictorContext.TezcataraHasBasicStrike = conditions.TezcataraHasBasicStrike;
        _predictorContext.NonupeipeSwiftEnchantableAtLeast4 = conditions.NonupeipeSwiftEnchantableAtLeast4;
        _predictorContext.TanxInstinctEnchantableAtLeast3 = conditions.TanxInstinctEnchantableAtLeast3;
        _predictorContext.PaelGoopyDefendCardsAtLeast3 = conditions.PaelGoopyDefendCardsAtLeast3;
        _predictorContext.PaelAllowLegionNoEventPet = conditions.PaelAllowLegionNoEventPet;
        _predictorContext.PaelRemovableCardsAtLeast5 = conditions.PaelRemovableCardsAtLeast5;
        _predictorContext.OrobasArchaicToothConditionMet = conditions.OrobasArchaicToothConditionMet;
        _predictorContext.OrobasTouchOfOrobasConditionMet = conditions.OrobasTouchOfOrobasConditionMet;
        _predictorContext.DarvAllowPandorasBoxRelicSet = conditions.DarvAllowPandorasBoxRelicSet;
        _predictorContext.PreferredOpeningRouteId = preferredOpeningRouteId?.Trim() ?? string.Empty;
        _predictorContext.PreferredOpeningChoiceSlotIndex = preferredOpeningChoiceSlotIndex ?? -1;
        _predictorContext.PreferredRewardRouteGroupId = preferredRewardRouteGroupId?.Trim() ?? string.Empty;
        MarkPredictorContextDirty();
    }

    internal void SavePredictorParty(SeedLibraryContext party, string seed, bool active)
    {
        _predictorContext.Party = party;
        _predictorContext.PartySeed = seed;
        _predictorContext.PartyActive = active;
        MarkPredictorContextDirty();
    }

    private static RecordDisplayRange MigrateRecordRange(RecordDisplayRange range) =>
        range == RecordDisplayRange.All ? RecordDisplayRange.All : RecordDisplayRange.SameRules;

    private void NormalizePreferences()
    {
        // Older files serialized Current even for players who never touched the selector.
        if (!_preferences.RecordRangesUseRuleDefault)
        {
            _preferences.SearchResultsRange = MigrateRecordRange(_preferences.SearchResultsRange);
            _preferences.FavoriteSeedsRange = MigrateRecordRange(_preferences.FavoriteSeedsRange);
            _preferences.SearchHistoryRange = MigrateRecordRange(_preferences.SearchHistoryRange);
            _preferences.RecordRangesUseRuleDefault = true;
        }
        _preferences.Appearance = null;
        _preferences.FontChoice = NormalizeFontChoice(_preferences.FontChoice);
        _preferences.SchemaVersion = SchemaVersion;
        _preferences.Language = string.Equals(_preferences.Language, "zh", StringComparison.OrdinalIgnoreCase) ? "zh" :
            string.Equals(_preferences.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : string.Empty;
        _preferences.SearchMode = string.Equals(_preferences.SearchMode, "CPU", StringComparison.OrdinalIgnoreCase) ? "CPU" : "Auto";
        _preferences.GpuRootBatchSize = GpuRootBatchSizes.Normalize(_preferences.GpuRootBatchSize);
        _preferences.MapLossyGpuBatchSize = MapLossyPreferences.GpuBatchSize;
        _preferences.WorkbenchFlags ??= new();
        (_preferences.InRunConsoleVerticalPercent, _preferences.InRunConsoleScalePercent) =
            InRunLauncherPreferences.NormalizeConsolePlacement(_preferences.InRunConsoleVerticalPercent, _preferences.InRunConsoleScalePercent);
        _preferences.ReadNotesVersions ??= new();
        // The old global button only acknowledged release notes, not positioning.
        if (!string.IsNullOrWhiteSpace(_preferences.ReadReleaseNotesVersion))
            _preferences.ReadNotesVersions.TryAdd("release", _preferences.ReadReleaseNotesVersion);
        if (_preferences.SearchWorkerBudget is { } budget)
            _preferences.SearchWorkerBudget = ResolveSearchWorkers(budget, System.Environment.ProcessorCount);
        _preferences.LastPage = string.IsNullOrWhiteSpace(_preferences.LastPage)
            ? "Analysis"
            : _preferences.LastPage.Trim();
    }

    private void ClearLegacyAppearance()
    {
        const string fileName = "user_preferences.json";
        if (_unreadableDocuments.Contains(fileName)) return;
        string path = Path.Combine(_directory, fileName);
        if (!File.Exists(path)) return;
        try
        {
            // Retire only this field, preserving all other JSON, including unknown
            // preferences which are not represented by the current typed document.
            var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?.AsObject()
                ?? throw new InvalidDataException("PersistenceDocumentNull");
            string[] fields = document.Select(field => field.Key)
                .Where(key => key.Equals("Appearance", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (fields.Length == 0) return;
            foreach (string field in fields) document.Remove(field);
            AtomicFile.WriteAllBytes(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(document, _json));
        }
        catch (Exception exception) { RememberDocumentFailure(fileName, exception); }
    }

    private void NormalizePredictorContext()
    {
        _predictorContext.SchemaVersion = SchemaVersion;
        _predictorContext.Ascension = Math.Clamp(_predictorContext.Ascension, SeedPredictionInputLimits.MinimumAscension, SeedPredictionInputLimits.MaximumAscension);
        _predictorContext.PlayersCount = Math.Clamp(_predictorContext.PlayersCount, SeedPredictionInputLimits.MinimumPlayers, SeedPredictionInputLimits.MaximumPlayers);
        _predictorContext.PlayerSlotIndex = Math.Clamp(_predictorContext.PlayerSlotIndex, 0, Math.Max(0, _predictorContext.PlayersCount - 1));
        _predictorContext.Seed ??= string.Empty;
        _predictorContext.PreferredOpeningRouteId ??= string.Empty;
        if (_predictorContext.PreferredOpeningChoiceSlotIndex < -1)
            _predictorContext.PreferredOpeningChoiceSlotIndex = -1;
        _predictorContext.PreferredRewardRouteGroupId ??= string.Empty;
    }
}
