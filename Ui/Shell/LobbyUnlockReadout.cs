using Godot;
using HarmonyLib;
using System.Text.Json;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Infrastructure.Snapshots;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Modifiers;
using RolltheSpire2.Search.Semantics;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Saves;

namespace RolltheSpire2.Ui.Shell;

/// <summary>UI-only, main-thread lobby reads. Missing progress is never labeled as observed.</summary>
internal static class LobbyUnlockReadout
{
    private static readonly Func<StartRunLobby, bool>? ReadIsCustom = AccessTools.DeclaredPropertyGetter(typeof(StartRunLobby), "IsCustom")
        ?.CreateDelegate<Func<StartRunLobby, bool>>();
    private static readonly GameMode? LegacyCustomMode = Enum.TryParse<GameMode>("Custom", out var custom) ? custom : null;

    private static StartRunLobby? ScreenLobby(Node screen) => screen switch
    {
        NCharacterSelectScreen standard => standard.Lobby,
        NCustomRunScreen custom => custom.Lobby,
        _ => null
    };

    internal static StartRunLobby? ConnectedLobby(Node screen) =>
        ScreenLobby(screen) is { } lobby && IsConnected(lobby) ? lobby : null;

    internal static bool IsSearchLobbyScreen(Node screen) =>
        GodotObject.IsInstanceValid(screen) && screen.IsInsideTree() && !screen.IsQueuedForDeletion() &&
        screen is NCharacterSelectScreen or NCustomRunScreen;

    // Custom runs can themselves use Standard, Dread or Blitz. Route by
    // the native screen, independently of lobby connectivity and unlock reads.
    internal static bool HasLauncher(Node screen) =>
        screen is NCustomRunScreen && IsSearchLobbyScreen(screen);

    internal static StartRunLobby? SearchEntryLobby(Node screen) =>
        IsSearchLobbyScreen(screen) && ScreenLobby(screen) is { } lobby && CanReadSearchLobby(lobby) ? lobby : null;

    internal static StartRunLobbyPlayer[]? ReadSearchPartyPlayers(StartRunLobby lobby, int maximumPlayers)
    {
        // Vanilla generates its ordered run roster from Players. A former member's
        // visual slot can stay vacant or be used by a player appended to the roster.
        var players = lobby.Players.ToArray();
        return players.Length >= 2 && players.Length <= maximumPlayers &&
            players.All(player => player.slotId >= 0) &&
            players.Select(player => player.slotId).Distinct().Count() == players.Length &&
            players.Select(player => player.id).Distinct().Count() == players.Length &&
            players.Any(player => player.id == lobby.NetService.NetId)
            ? players : null;
    }

    internal static bool IsSingleplayer(StartRunLobby lobby) => lobby.NetService is NetSingleplayerGameService;

    // A local solo lobby has no network connection to establish or lose.
    internal static bool CanReadSearchLobby(StartRunLobby lobby) => IsSingleplayer(lobby) || IsConnected(lobby);

    internal static bool IsConnected(StartRunLobby lobby) => lobby.NetService.IsConnected &&
        lobby.NetService.Type is NetGameType.Host or NetGameType.Client;

    public static bool IsCustomMultiplayerLobby(Node screen) => ConnectedLobby(screen) is { } lobby && IsCustom(lobby);

    private static bool IsCustom(StartRunLobby lobby) => ReadIsCustom?.Invoke(lobby) ?? lobby.GameMode == LegacyCustomMode;

    internal static CustomRunSearchConfig? SearchConfiguration(StartRunLobby lobby) => IsCustom(lobby)
        ? new(lobby.GameMode == LegacyCustomMode ? nameof(GameMode.Standard) : lobby.GameMode.ToString(),
            lobby.Modifiers.Select(SearchModifier).ToArray())
        : null;

    internal static CustomRunModifier SearchModifier(ModifierModel modifier) =>
        new(modifier.Id.Entry, modifier is CharacterCards cards ? cards.CharacterModel.Entry : null);

    public static StartRunLobby? Find(Node root)
    {
        if (ConnectedLobby(root) is { } connected) return connected;
        foreach (var child in root.GetChildren())
            if (Find(child) is { } lobby) return lobby;
        return null;
    }

    internal static SerializableUnlockState? ReadLocalProfile(string origin, int slot)
    {
        try { return Copy(SaveManager.Instance.GenerateUnlockStateFromProgress().ToSerializable()); }
        catch (Exception ex)
        {
            Infrastructure.Diagnostics.RuntimeIssueLedger.Current.Record(ex, "PartyLocalProgressUnavailable",
                origin, "ReadLocalProfile", "issues.capture_failed", correlationId: $"partySlot={slot}");
            return null;
        }
    }

    // This seat uses the full pool for this calculation only. Presets and
    // current checks must try the actual lobby again, unlike an explicit
    // full-unlock choice (including a shared preset).
    internal const string AssumedUnreadSlot = "AssumedUnreadLobbySlot";
    internal static bool HasProgress(SerializableUnlockState? state) =>
        state is { UnlockedEpochs: not null, EncountersSeen: not null };

    internal static (SerializableUnlockState Unlocks, string Source) ReadSeatUnlocks(SerializableUnlockState? state) =>
        HasProgress(state) ? (Copy(state!), "CapturedLobbySlot") : (UnlockState.all.ToSerializable(), AssumedUnreadSlot);

    internal static string SlotsWithSource(IEnumerable<string> sources, string expected) =>
        string.Join(", ", sources.Select((source, slot) => source == expected ? $"P{slot + 1}" : null).OfType<string>());

    public static SerializableUnlockState Copy(SerializableUnlockState source)
    {
        // UnlockState.FromSerializable(null) means ALL in vanilla; do not use that fallback for a failed read.
        ArgumentNullException.ThrowIfNull(source);
        if (source.UnlockedEpochs is null || source.EncountersSeen is null)
            throw new InvalidOperationException("Incomplete lobby unlock data");
        var copy = new SerializableUnlockState
        {
            UnlockedEpochs = source.UnlockedEpochs.ToList(),
            EncountersSeen = source.EncountersSeen.ToList(),
            NumberOfRuns = source.NumberOfRuns
        };
        WongoPointCapture.SetDeclared(copy, WongoPointCapture.ReadDeclared(source));
        return copy;
    }

}

// The library and result panels can keep a verdict while their workbench is hidden.
// Inspect the same connected lobby as preset binding only for queries using live seats.
internal sealed class SavedSeedLobbyWatch
{
    private double _remaining;
    private string? _previous;

    internal static bool UsesLiveSeats(WorkbenchSearchDraft draft) =>
        !draft.UseFullUnlocks && draft.Players.Any(p => p.UnlockSource != "AssumedFullyUnlocked");

    internal bool Changed(Node owner, double delta, bool finishing = false)
    {
        _remaining -= delta;
        if (!finishing && _remaining > 0) return false;
        _remaining = .5;
        var lobby = owner.IsInsideTree() ? LobbyUnlockReadout.Find(owner.GetTree().Root) : null;
        // A returning player may occupy the same visual slot at a different run index.
        var current = lobby is null ? "" : JsonSerializer.Serialize(lobby.Players
            .Select(p => new { p.slotId, p.id, Runs = p.unlockState?.NumberOfRuns,
                Epochs = p.unlockState?.UnlockedEpochs?.Order(StringComparer.Ordinal),
                Encounters = p.unlockState?.EncountersSeen?.Select(id => id.ToString()).Order(StringComparer.Ordinal) }));
        bool changed = _previous is not null && _previous != current;
        _previous = current;
        return changed;
    }
}
