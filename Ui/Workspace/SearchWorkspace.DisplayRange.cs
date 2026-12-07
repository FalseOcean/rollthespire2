using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    internal RecordDisplayRange GetDisplayRange(RecordDisplayPage page)
    {
        var range = page switch
        {
            RecordDisplayPage.Results => _preferences.SearchResultsRange,
            RecordDisplayPage.Favorites => _preferences.FavoriteSeedsRange,
            RecordDisplayPage.History => _preferences.SearchHistoryRange,
            _ => throw new ArgumentOutOfRangeException(nameof(page))
        };
        return Enum.IsDefined(range) ? range : RecordDisplayRange.SameRules;
    }

    internal void SetDisplayRange(RecordDisplayPage page, RecordDisplayRange range)
    {
        if (!Enum.IsDefined(range) || GetDisplayRange(page) == range) return;
        switch (page)
        {
            case RecordDisplayPage.Results: _preferences.SearchResultsRange = range; break;
            case RecordDisplayPage.Favorites: _preferences.FavoriteSeedsRange = range; break;
            case RecordDisplayPage.History: _preferences.SearchHistoryRange = range; break;
            default: throw new ArgumentOutOfRangeException(nameof(page));
        }
        MarkPreferencesDirty();
        FlushPreferences();
    }

    internal bool InDisplayRange(RecordDisplayRange range, SearchEnvironmentSignature? recorded, string? version) =>
        RecordDisplayEnvironment.Includes(range, Environment, recorded, version);

    internal string DisplayContentChange(SearchEnvironmentSignature? recorded, string language) =>
        RecordDisplayEnvironment.ChangeLabel(recorded, Environment, language);
}
