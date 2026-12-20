using RolltheSpire2.Ui.Settings;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    internal event Action? HintsChanged;

    internal bool ShowsHint(string key) => !_preferences.HideWorkbenchHints &&
        _preferences.DismissedWorkbenchHints?.Contains(key) != true;

    internal void DismissHint(string key)
    {
        if ((_preferences.DismissedWorkbenchHints ??= []).Add(key)) SaveHints();
    }

    internal void ShowHints(bool show, bool restore = false)
    {
        _preferences.HideWorkbenchHints = !show;
        if (restore) _preferences.DismissedWorkbenchHints = null;
        SaveHints();
    }

    private void SaveHints()
    {
        MarkPreferencesDirty();
        FlushPreferences();
        HintsChanged?.Invoke();
    }

    private void InitializeFeaturePreferences() => InRunFeaturePreferences.Initialize(_directory, _preferences);
    internal void SyncFeaturePreferences() => InitializeFeaturePreferences();

    internal void SetOperationTier(OperationTier tier, bool multiplayer = false)
    {
        InitializeFeaturePreferences();
        InRunFeaturePreferences.SetTier(_directory, tier, multiplayer);
        InitializeFeaturePreferences();
        MarkPreferencesDirty();
        FlushPreferences();
    }

    public void SetOperationPredictionEnabled(bool enabled)
    {
        InitializeFeaturePreferences();
        _preferences.OperationPredictionEnabled = enabled;
        InRunFeaturePreferences.SetOperation(_directory, enabled);
        MarkPreferencesDirty(); FlushPreferences();
    }

    public void SetMapPredictionEnabled(bool enabled)
    {
        InitializeFeaturePreferences();
        _preferences.MapPredictionEnabled = enabled;
        InRunFeaturePreferences.SetMap(_directory, enabled);
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetAllOperationPredictionModes(OperationPredictionMode mode)
    {
        InitializeFeaturePreferences();
        InRunFeaturePreferences.SetAllOperationModes(_directory, mode);
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetOperationPredictionMode(string id, OperationPredictionMode mode)
    {
        InitializeFeaturePreferences();
        InRunFeaturePreferences.SetOperationMode(_directory, id, mode);
        MarkPreferencesDirty(); FlushPreferences();
    }

    internal void SetOperationPredictionMode(OperationPredictionCategory category, OperationPredictionMode mode)
    {
        InitializeFeaturePreferences();
        InRunFeaturePreferences.SetOperationMode(_directory, category, mode);
        MarkPreferencesDirty(); FlushPreferences();
    }
}
