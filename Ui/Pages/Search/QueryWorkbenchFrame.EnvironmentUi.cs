using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private readonly OrdinarySearchData? _ordinarySearchData;
    private bool OrdinarySearchUnavailable => !CompatibleSearch && _ordinarySearchData is null;
    private bool CompatibleSearch => _persistence.SearchEnvironment == SeedSearchEnvironment.Compatible;
    private bool ShowsLobbyControl => CompatibleSearch || (_multiplayer && _entryLobby is { } lobby && !LobbyUnlockReadout.IsSingleplayer(lobby));
    private bool ShowsUnlockStatus => CompatibleSearch && (_multiplayer || _soloLobbyUnlocks is not null);
    private bool _environmentChanging;
    private readonly Dictionary<SeedSearchEnvironment, bool> _lobbyFollowByEnvironment = [];

    private ModelKey[] SearchEnvironmentCharacters() => CompatibleSearch
        ? RuntimeCharacterCatalogCapture.Capture().EffectiveCharacters.ToArray()
        : (_ordinarySearchData?.Characters ?? BaseGameModelKeys.Characters.All).ToArray();

    private ModelKey NewSeatCharacter() => _characters.Contains(BaseGameModelKeys.Characters.Ironclad)
        ? BaseGameModelKeys.Characters.Ironclad : _characters.FirstOrDefault();

    private void BeforeSearchEnvironmentChange(SeedSearchEnvironment previous, SeedSearchEnvironment selected)
    {
        if (_restored && !OrdinarySearchUnavailable) SaveEnvironmentDraft(previous);
        _lobbyFollowByEnvironment[previous] = _followLobby;
        _environmentChanging = true;
    }

    private void OnSearchEnvironmentChanged(SeedSearchEnvironment selected)
    {
        if (_environmentChanging)
        {
            _environmentChanging = false;
            _characters = SearchEnvironmentCharacters();
            if (_restored)
            {
                var previous = CompatibleSearch ? SeedSearchEnvironment.Ordinary : SeedSearchEnvironment.Compatible;
                var restore = ParkEditors();
                if (!_loadFailed && (previous != SeedSearchEnvironment.Ordinary || _ordinarySearchData is not null))
                    _parkedEditors[previous] = restore;
                _editorParty = null;
                InvalidateEnvironmentProbabilityPreview();
                if (!OrdinarySearchUnavailable) RestoreEnvironmentDraft(selected);
                _firstActive = _firstOther = null;
            }
            _showRunConfiguration = false;
            _lobbyInputs = null;
            _lobbyLocalSeat = -1;
            _lobbyReadIssue = null;
            _followLobby = (_entryLobbyScreen is not null || _entryLobby is not null) &&
                _lobbyFollowByEnvironment.GetValueOrDefault(selected, true);
        }

        if (_followLobby && !_persistence.Runtime.Receiving)
        {
            SyncSearchLobby();
            if (_lobbyInputs is not null) return;
        }
        Refresh(_language, _text);
    }
}
