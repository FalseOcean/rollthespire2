using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    private StartRunLobby? _entryLobby;
    private Node? _entryLobbyScreen;
    private bool _soloLobbyDisconnected;
    private SerializableUnlockState? _soloLobbyUnlocks;
    private bool _followLobby;
    private int _lobbyBinding;
    private string? _lobbyInputs;
    private int _lobbyLocalSeat = -1;
    private string? _lobbyReadIssue;
    private CustomRunSearchConfig? _soloCustomRun;
    private CustomRunSearchConfig? _partyCustomRun;

    internal CustomRunSearchConfig? CurrentCustomRun => CopyCustomRun(ActiveCustomRun);
    private CustomRunSearchConfig? ActiveCustomRun => CompatibleSearch ? (_multiplayer ? _partyCustomRun : _soloCustomRun) : null;

    private static CustomRunSearchConfig? CopyCustomRun(CustomRunSearchConfig? config) =>
        config is null ? null : config with { Modifiers = config.Modifiers.ToArray() };

    private void StoreCustomRun(CustomRunSearchConfig? config, bool multiplayer)
    {
        if (multiplayer) _partyCustomRun = CopyCustomRun(config);
        else _soloCustomRun = CopyCustomRun(config);
    }

    internal void BindSearchLobby(StartRunLobby? lobby, Node? source = null)
    {
        // This binding is made once per top-level open, including a return to the same lobby.
        bool hadCustomContext = ActiveCustomRun is not null || _soloLobbyUnlocks is not null;
        _lobbyBinding++;
        _lobbyFollowByEnvironment.Clear();
        _entryLobbyScreen = source;
        SetEntryLobby(lobby);
        _followLobby = source is not null || lobby is not null;
        if (!CompatibleSearch || (_followLobby && (lobby is null || !lobby.Modifiers.Any())))
            _showRunConfiguration = false;
        _lobbyInputs = null;
        _lobbyLocalSeat = -1;
        _lobbyReadIssue = null;
        _readLobby = null;
        _soloLobbyUnlocks = null;
        _soloCustomRun = _partyCustomRun = null;
        if (_followLobby && !_persistence.Runtime.Receiving)
        {
            SyncSearchLobby();
            if (_lobbyInputs is not null) return;
        }
        if (hadCustomContext) Refresh(_language, _text);
        else RefreshRunConfiguration();
    }

    private void SetEntryLobby(StartRunLobby? lobby)
    {
        if (ReferenceEquals(_entryLobby, lobby)) return;
        UnsubscribeSoloLobby();
        _entryLobby = lobby;
        _soloLobbyDisconnected = false;
        if (lobby is not null && LobbyUnlockReadout.IsSingleplayer(lobby))
            lobby.NetService.Disconnected += OnSoloLobbyDisconnected;
    }

    private void RefreshEntryLobby()
    {
        if (_entryLobbyScreen is not { } screen || LobbyUnlockReadout.SearchEntryLobby(screen) is not { } lobby ||
            ReferenceEquals(_entryLobby, lobby)) return;
        SetEntryLobby(lobby);
        _lobbyInputs = null;
        _lobbyLocalSeat = -1;
        _readLobby = null;
    }

    private void OnSoloLobbyDisconnected(NetErrorInfo _) => _soloLobbyDisconnected = true;

    private void UnsubscribeSoloLobby()
    {
        if (_entryLobby is { } lobby && LobbyUnlockReadout.IsSingleplayer(lobby))
            lobby.NetService.Disconnected -= OnSoloLobbyDisconnected;
    }

    private bool SearchLobbyAvailable() =>
        !_soloLobbyDisconnected && _entryLobby is { } lobby && LobbyUnlockReadout.CanReadSearchLobby(lobby) &&
        (_entryLobbyScreen is null || ReferenceEquals(LobbyUnlockReadout.SearchEntryLobby(_entryLobbyScreen), lobby));

    private void MarkSearchContextManual()
    {
        _followLobby = false;
        _lobbyInputs = null;
    }

    private void PollSearchLobby(double delta)
    {
        if ((_entryLobbyScreen is null && _entryLobby is null) || _persistence.Runtime.Receiving) return;
        _rosterPoll -= delta;
        if (_rosterPoll > 0) return;
        _rosterPoll = .5;
        if (_followLobby) SyncSearchLobby();
        else if (_readSearchLobbyButton is not null || _ordinaryReadLobbyButton is not null)
        {
            RefreshEntryLobby();
            bool unavailable = !SearchLobbyAvailable();
            if (_readSearchLobbyButton is not null) _readSearchLobbyButton.Disabled = unavailable;
            if (_ordinaryReadLobbyButton is not null) _ordinaryReadLobbyButton.Disabled = unavailable;
        }
    }

    private void ReadSearchLobbyAgain()
    {
        RefreshEntryLobby();
        if (!SearchLobbyAvailable() || (!CompatibleSearch && LobbyUnlockReadout.IsSingleplayer(_entryLobby!))) return;
        _followLobby = true;
        _lobbyInputs = null;
        ReceiptText(SyncSearchLobby());
    }

    private string SyncSearchLobby()
    {
        if (OrdinarySearchUnavailable) return string.Empty;
        RefreshEntryLobby();
        if (_entryLobby is not { } lobby || !SearchLobbyAvailable())
            return SetLobbyReadIssue(_entryLobby is null && _entryLobbyScreen is { } screen &&
                LobbyUnlockReadout.IsSearchLobbyScreen(screen)
                ? "query.context.lobby_waiting" : "query.context.lobby_not_found");
        try
        {
            bool solo = LobbyUnlockReadout.IsSingleplayer(lobby);
            if (solo && !CompatibleSearch) return string.Empty;
            bool fullUnlocks = !CompatibleSearch || _partyDrafts.UseFullUnlocks;
            var players = solo ? lobby.Players.ToArray() : LobbyUnlockReadout.ReadSearchPartyPlayers(lobby, MaximumPreviewPlayers);
            if (players is null) return SetLobbyReadIssue("query.context.lobby_slots_unavailable");
            if (solo)
            {
                if (players.Length != 1 || players[0].slotId != 0 || players[0].id != lobby.NetService.NetId)
                    return SetLobbyReadIssue("query.context.solo_lobby_unavailable");
                if (players[0].unlockState?.UnlockedEpochs is null || players[0].unlockState.EncountersSeen is null)
                    return SetLobbyReadIssue("query.context.lobby_read_failed");
            }
            var characters = players.Select(p => new ModelKey(BaseGameModelKeys.Categories.Character, p.character.Id.Entry)).ToArray();
            if (characters.Any(character => !_characters.Contains(character)))
                return SetLobbyReadIssue(CompatibleSearch ? "query.context.lobby_character_unavailable" :
                    "settings.search_environment.vanilla_characters");
            var custom = CompatibleSearch ? LobbyUnlockReadout.SearchConfiguration(lobby) : null;
            int ascension = CompatibleSearch && lobby.GameMode.ToString() == "Dread" ? DreadSearchRules.Ascension : lobby.Ascension;
            string inputs = JsonSerializer.Serialize(new
            {
                Ascension = ascension,
                CustomRun = custom,
                FullUnlocks = !solo && fullUnlocks,
                LocalPlayer = lobby.NetService.NetId,
                Players = players.Select(p => new { p.slotId, p.id, Character = p.character.Id.Entry,
                    Unlocks = !solo && fullUnlocks ? null : p.unlockState })
            });
            if (inputs != _lobbyInputs)
            {
                // A new lobby roster can have identical characters and unlocks.
                DiscardClearUndo();
                if (solo)
                {
                    _soloCharacter = characters[0];
                    _soloAscension = ascension;
                    _soloLobbyUnlocks = LobbyUnlockReadout.Copy(players[0].unlockState);
                    StoreCustomRun(custom, multiplayer: false);
                    _multiplayer = false;
                    _seat = 0;
                }
                else
                {
                    ApplyPartyLobby(lobby, players, characters, custom, ascension, fullUnlocks);
                }
                string? previousIssue = _lobbyReadIssue;
                _lobbyReadIssue = null;
                try { Refresh(_language, _text); }
                catch { _lobbyReadIssue = previousIssue; throw; }
                _lobbyInputs = inputs;
            }
            if (solo) return _text.Get("query.context.solo_lobby_read_success");
            if (!CompatibleSearch) return _text.Format("query.context.lobby_read_success", players.Length);
            if (fullUnlocks) return _text.Get("query.context.assumed_full");
            var assumed = LobbyUnlockReadout.SlotsWithSource(_partyUnlockSources.Take(players.Length), LobbyUnlockReadout.AssumedUnreadSlot);
            return assumed.Length == 0 ? _text.Format("query.context.lobby_read_success", players.Length)
                : _text.Format("query.context.lobby_partial", assumed);
        }
        catch (Exception ex)
        {
            if (_lobbyReadIssue != "query.context.lobby_read_failed")
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex,
                    "PartyLobbyReadFailed", nameof(QueryWorkbenchFrame), "LobbyRead", "issues.capture_failed");
            return SetLobbyReadIssue("query.context.lobby_read_failed");
        }
    }

    private void ApplyPartyLobby(StartRunLobby lobby, StartRunLobbyPlayer[] players, ModelKey[] characters,
        CustomRunSearchConfig? custom, int ascension, bool fullUnlocks)
    {
        int localSeat = Array.FindIndex(players, p => p.id == lobby.NetService.NetId);
        bool selectLocalSeat = _lobbyInputs is null || _seat == _lobbyLocalSeat;
        var progress = players.Select((player, slot) => fullUnlocks ? ManualSearchSeatUnlocks(slot) :
            LobbyUnlockReadout.ReadSeatUnlocks(player.unlockState)).ToArray();
        _readLobby = lobby;
        _multiplayer = true;
        _partyConfigured = true;
        ResizeParty(players.Length);
        if (localSeat >= 0 && selectLocalSeat) _seat = localSeat;
        _lobbyLocalSeat = localSeat;
        _partyAscension = ascension;
        StoreCustomRun(custom, multiplayer: true);
        for (int slot = 0; slot < players.Length; slot++)
        {
            _seatCharacters[slot] = characters[slot];
            (_lobbyUnlocks[slot], _partyUnlockSources[slot]) = progress[slot];
        }
    }

    private string SetLobbyReadIssue(string key)
    {
        if (_lobbyReadIssue != key)
        {
            _lobbyReadIssue = key;
            _lobbyInputs = null;
            RefreshRunConfiguration();
            ReceiptText(_text.Get(key));
        }
        return _text.Get(key);
    }

    partial void RefreshCustomConditionControls();
}
