using RolltheSpire2.Presentation.Localization;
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
        string language = UiLanguages.Preference(preferences.LanguageOverride);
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
    private PredictorContextsDocument _predictorContext;
    private bool _preferencesDirty;
    internal bool PreferencesSaveFailed => _preferencesDirty && _documentFailures.ContainsKey("user_preferences.json");
    private bool _predictorContextDirty;
    private double _preferencesDirtyAge;
    private double _predictorContextDirtyAge;
    public PredictorContextDocument PredictorContext => _predictorContext;
    internal PredictorContextDocument? PredictorFor(SeedSearchEnvironment environment) =>
        environment == SeedSearchEnvironment.Ordinary ? _predictorContext.Ordinary : _predictorContext;

    private PredictorContextDocument EditablePredictor(SeedSearchEnvironment environment) =>
        environment == SeedSearchEnvironment.Ordinary
            ? _predictorContext.Ordinary ??= new PredictorContextDocument()
            : _predictorContext;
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

    internal const int DefaultSearchTarget = 30;
    internal int EffectiveSearchTarget => ProfessionalInterface ? _preferences.ProfessionalSearchTarget : DefaultSearchTarget;
    internal IReadOnlyList<string>? EffectiveFamilyOrder(IReadOnlyList<string>? saved) => ProfessionalInterface ? saved : null;

    internal void SetProfessionalSearchTarget(int count)
    {
        int next = Math.Clamp(count, 1, 1000);
        if (_preferences.ProfessionalSearchTarget == next) return;
        _preferences.ProfessionalSearchTarget = next;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal SearchSeedRange EffectiveSeedRange => ProfessionalInterface && _preferences.SeedRange == SearchSeedRange.Extended
        ? SearchSeedRange.Extended : SearchSeedRange.Natural;

    internal bool AllowMappedCandidates => string.IsNullOrEmpty(_cursor.PendingOriginChangeId);

    internal void SetShowBlockedSeeds(bool enabled)
    {
        _preferences.ShowBlockedSeeds = enabled;
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetSeedRange(SearchSeedRange value)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        _preferences.SeedRange = value;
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
        _preferences.LanguageOverride = UiLanguages.Preference(language);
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
        string preferredRewardRouteGroupId,
        SeedSearchEnvironment environment = SeedSearchEnvironment.Compatible)
    {
        var context = EditablePredictor(environment);
        context.Seed = seed?.Trim() ?? string.Empty;
        context.CharacterKey = characterKey.Serialized;
        context.Ascension = Math.Clamp(ascension, SeedPredictionInputLimits.MinimumAscension, SeedPredictionInputLimits.MaximumAscension);
        context.PlayersCount = Math.Clamp(playersCount, SeedPredictionInputLimits.MinimumPlayers, SeedPredictionInputLimits.MaximumPlayers);
        context.PlayerSlotIndex = Math.Clamp(playerSlotIndex, 0, Math.Max(0, context.PlayersCount - 1));
        // Last-known Predictor display context only. A subsequent analysis still
        // captures fresh immutable Runtime Authority before prediction.
        context.AllCharacterCardPoolsUnlocked = allCharacterCardPoolsUnlocked;
        context.TezcataraHasBasicStrike = conditions.TezcataraHasBasicStrike;
        context.NonupeipeSwiftEnchantableAtLeast4 = conditions.NonupeipeSwiftEnchantableAtLeast4;
        context.TanxInstinctEnchantableAtLeast3 = conditions.TanxInstinctEnchantableAtLeast3;
        context.PaelGoopyDefendCardsAtLeast3 = conditions.PaelGoopyDefendCardsAtLeast3;
        context.PaelAllowLegionNoEventPet = conditions.PaelAllowLegionNoEventPet;
        context.PaelRemovableCardsAtLeast5 = conditions.PaelRemovableCardsAtLeast5;
        context.OrobasArchaicToothConditionMet = conditions.OrobasArchaicToothConditionMet;
        context.OrobasTouchOfOrobasConditionMet = conditions.OrobasTouchOfOrobasConditionMet;
        context.DarvAllowPandorasBoxRelicSet = conditions.DarvAllowPandorasBoxRelicSet;
        context.PreferredOpeningRouteId = preferredOpeningRouteId?.Trim() ?? string.Empty;
        context.PreferredOpeningChoiceSlotIndex = preferredOpeningChoiceSlotIndex ?? -1;
        context.PreferredRewardRouteGroupId = preferredRewardRouteGroupId?.Trim() ?? string.Empty;
        MarkPredictorContextDirty();
    }

    internal void SavePredictorParty(SeedLibraryContext party, string seed, bool active,
        SeedSearchEnvironment environment = SeedSearchEnvironment.Compatible)
    {
        var context = EditablePredictor(environment);
        context.Party = party;
        context.PartySeed = seed;
        context.PartyActive = active;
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
        // Retired global switches must not silently bypass validation or reopen
        // research. Result documents and saved conditions retain their own evidence.
        _preferences.SkipExactValidation = false;
        _preferences.ShowDeadSeedResearch = false;
        _preferences.UseCompatibleSeedHash = false;
        if (!Enum.IsDefined(_preferences.SeedRange)) _preferences.SeedRange = SearchSeedRange.Natural;
        if (_preferences.ProfessionalSearchTarget is < 1 or > 1000) _preferences.ProfessionalSearchTarget = DefaultSearchTarget;
        _preferences.Appearance = null;
        _preferences.FontChoice = NormalizeFontChoice(_preferences.FontChoice);
        _preferences.SchemaVersion = SchemaVersion;
        _preferences.Language = UiLanguages.Preference(_preferences.Language);
        _preferences.LanguageOverride = UiLanguages.Preference(_preferences.LanguageOverride);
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
        if (!PlayerDataFiles.Exists(path)) return;
        try
        {
            // Retire only this field, preserving all other JSON, including unknown
            // preferences which are not represented by the current typed document.
            var document = System.Text.Json.Nodes.JsonNode.Parse(PlayerDataFiles.ReadAllText(path))?.AsObject()
                ?? throw new InvalidDataException("PersistenceDocumentNull");
            string[] fields = document.Select(field => field.Key)
                .Where(key => key.Equals("Appearance", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (fields.Length == 0) return;
            foreach (string field in fields) document.Remove(field);
            PlayerDataFiles.WriteAllBytes(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(document, _json));
        }
        catch (Exception exception) { RememberDocumentFailure(fileName, exception); }
    }

    private void NormalizePredictorContext()
    {
        NormalizePredictorContext(_predictorContext);
        if (_predictorContext.Ordinary is { } ordinary) NormalizePredictorContext(ordinary);
    }

    private static void NormalizePredictorContext(PredictorContextDocument context)
    {
        context.SchemaVersion = SchemaVersion;
        context.Ascension = Math.Clamp(context.Ascension, SeedPredictionInputLimits.MinimumAscension, SeedPredictionInputLimits.MaximumAscension);
        context.PlayersCount = Math.Clamp(context.PlayersCount, SeedPredictionInputLimits.MinimumPlayers, SeedPredictionInputLimits.MaximumPlayers);
        context.PlayerSlotIndex = Math.Clamp(context.PlayerSlotIndex, 0, Math.Max(0, context.PlayersCount - 1));
        context.Seed ??= string.Empty;
        context.PreferredOpeningRouteId ??= string.Empty;
        if (context.PreferredOpeningChoiceSlotIndex < -1)
            context.PreferredOpeningChoiceSlotIndex = -1;
        context.PreferredRewardRouteGroupId ??= string.Empty;
    }
}
