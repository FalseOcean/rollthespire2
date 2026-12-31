using Godot;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class AnalysisRequestBar
{
    private readonly HBoxContainer _resultNavigation = new() { Name = "SearchSeedNavigation", Visible = false };
    private readonly Label _searchSeedPosition = new()
    {
        Name = "SearchSeedPosition",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        ClipText = true
    };
    private Button _previousSearchSeed = null!;
    private Button _nextSearchSeed = null!;
    private Button _reportMismatch = null!;
    internal event Action? MismatchRequested;

    private Control BuildMismatchEntry(WorkspacePalette palette)
    {
        _reportMismatch = palette.Button("");
        _reportMismatch.Name = "ReportSearchMismatch";
        _reportMismatch.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _reportMismatch.CustomMinimumSize = new(0, 36);
        _reportMismatch.AddThemeFontSizeOverride("font_size", 16);
        _reportMismatch.Visible = false;
        _reportMismatch.Pressed += () => MismatchRequested?.Invoke();
        return _reportMismatch;
    }

    internal void ShowMismatchEntry(bool visible) => _reportMismatch.Visible = visible;
    private (int Index, int Count, Action<int> OpenIndex)? _searchResults;

    private Control BuildResultNavigation(WorkspacePalette palette)
    {
        _resultNavigation.AddThemeConstantOverride("separation", 6);
        Button Arrow(string name, string glyph, int direction)
        {
            var button = palette.CompactButton(glyph, 30, 18);
            button.Name = name;
            button.TooltipText = string.Empty;
            button.CustomMinimumSize = new Vector2(36, 30);
            button.Pressed += () => OpenAdjacentSearchSeed(direction);
            return button;
        }
        _previousSearchSeed = Arrow("PreviousSearchSeed", "‹", -1);
        _nextSearchSeed = Arrow("NextSearchSeed", "›", 1);
        _resultNavigation.AddChild(_previousSearchSeed);
        _resultNavigation.AddChild(_searchSeedPosition);
        _resultNavigation.AddChild(_nextSearchSeed);
        return _resultNavigation;
    }

    internal void SetResultNavigation(int index, int count, Action<int>? openIndex)
    {
        _searchResults = count > 1 && index >= 0 && index < count && openIndex is not null
            ? (index, count, openIndex) : null;
        RefreshResultNavigation();
    }

    private void RefreshResultNavigation()
    {
        _resultNavigation.Visible = _searchResults.HasValue;
        if (_searchResults is not { } results) return;
        _searchSeedPosition.Text = $"{results.Index + 1} / {results.Count}";
        _previousSearchSeed.Disabled = _busy || results.Index == 0;
        _nextSearchSeed.Disabled = _busy || results.Index == results.Count - 1;
    }

    private void OpenAdjacentSearchSeed(int direction)
    {
        if (_busy || _searchResults is not { } results) return;
        int target = results.Index + direction;
        if (target >= 0 && target < results.Count) results.OpenIndex(target);
    }
}
