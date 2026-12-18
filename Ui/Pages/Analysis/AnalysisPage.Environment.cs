using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    internal SeedSearchEnvironment EnvironmentMode { get; private set; } = SeedSearchEnvironment.Compatible;
    internal OrdinarySearchData? OrdinaryData { get; private set; }
    internal bool UsesOrdinaryEnvironment => EnvironmentMode == SeedSearchEnvironment.Ordinary;
    internal bool HasVisibleSeed => _requestBar.HasValidVisibleSeed;
    internal OptionButton EnvironmentPicker => _requestBar.EnvironmentPicker;

    internal void SetEnvironment(SeedSearchEnvironment mode, OrdinarySearchData? data, IReadOnlyList<ModelKey> characters)
    {
        ClosePartyConfiguration();
        EnvironmentMode = mode;
        OrdinaryData = data;
        _partyCharacters = characters.ToArray();
        _requestBar.SetCharacters(_partyCharacters, _contentNames);
        RefreshEnvironmentPicker();
    }

    private void RefreshEnvironmentPicker()
    {
        if (_uiText is null) return;
        EnvironmentPicker.AccessibilityName = Text("predictor.environment");
        SeedSearchEnvironmentControls.Refresh(EnvironmentPicker, EnvironmentMode,
            _liveRunPremises is not null || EnvironmentPicker.Disabled, _uiText);
        if (_liveRunPremises is not null)
            EnvironmentPicker.SetItemText(EnvironmentPicker.Selected, Text("predictor.environment.live"));
    }

    internal void InvalidateEnvironment(string? liveSeed)
    {
        ResetMaps();
        ClearResultNavigation();
        ShowLibraryReceipt("");
        ForgetAnalysisResult();
        _searchGoals = _pendingGoals = default;
        _selectedNeowRelicKey = default;
        _unknownJuzuOverride = null;
        // A temporary live view uses the team's actual bracelet. On return,
        // the same seed can still use the player's manual offline assumption.
        if (_offlineJuzuPreviewSeed != liveSeed) _offlineJuzuPreviewSeed = null;
        _routeRuntime = null;
        _routeAnalysisKey = _routeRuntimeKey = "";
        _routeBook = null;
        _routeSaveNotices.Clear();
        PartyChest = null;
        SetUnlockState(null);
        ShowEmpty();
    }
}
