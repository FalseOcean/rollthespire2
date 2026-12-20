using RolltheSpire2.Ui.Workspace;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Persistence;

// Authored opening premises and separately recorded selections cross the bookmark
// boundary. An authored premise is not a Match witness.
internal static class SeedLibraryContextCapture
{
    internal static SearchQuery OpeningPremise(SearchQuery query) => SearchQuery.Empty with
    {
        OpeningRoute = query.OpeningRoute,
        OpeningRouteRelicRequirement = query.OpeningRouteRelicRequirement,
        StructuredOpeningEffects = query.StructuredOpeningEffects
    };

    internal static SeedLibraryContext ForSearch(WorkbenchSearchDraft draft, ModRuntimeSnapshot runtime)
    {
        var ordinary = SeedSearchEnvironmentInputs.Ordinary(draft.Environment, runtime);
        var players = draft.Mode == WorldGameMode.Multiplayer
            ? draft.Players.Select(p => new SeedLibraryPlayer(p.Slot, p.Character, ordinary?.FullUnlocks() ?? LobbyUnlockReadout.Copy(p.RequireUnlocks()),
                ordinary is null ? p.UnlockSource : "AssumedFullyUnlocked", draft.Query.Players[p.Slot].AncientPremises,
                OpeningPremise(draft.Query.Players[p.Slot].Conditions), null)).ToArray()
            : [new SeedLibraryPlayer(0, draft.Character, ordinary?.FullUnlocks() ?? (draft.SoloLobbyUnlocks is { } slot
                    ? LobbyUnlockReadout.Copy(slot)
                    : (draft.UseFullUnlocks ? UnlockState.all : SaveManager.Instance.GenerateUnlockStateFromProgress()).ToSerializable()),
                ordinary is not null ? "AssumedFullyUnlocked" : draft.SoloLobbyUnlocks is not null ? "CapturedLobbySlot" : draft.UseFullUnlocks ? "AssumedFullyUnlocked" : "CapturedLocalProfile", draft.AncientPremises, OpeningPremise(draft.Query), null)];
        return new(runtime.Detection.NormalizedVersion, runtime.Profile.ProfileId, draft.Mode, draft.Ascension, players)
        {
            SearchEnvironment = draft.Environment,
            CustomRun = draft.Query.CustomRun is { } config ? config with { Modifiers = config.Modifiers.ToArray() } : null
        };
    }

    internal static SeedLibraryContext WithWitness(SeedLibraryContext context, SearchCandidate candidate, string? selectedRoute = null)
    {
        if (candidate.IsUnverified) return context;
        if (context.Mode == WorldGameMode.Multiplayer)
        {
            // A confirmed global/model disposition need not have requested party
            // observations. Preserve authored context when there is no witness to add.
            if (candidate.Party is not { } party) return context;
            if (party.Players.Count != context.Players.Count || party.Ascension != context.Ascension || party.Version != context.GameVersion ||
                party.Players.Where((p, i) => p.Slot != context.Players[i].Slot || p.Character != context.Players[i].Character ||
                    p.UnlockSource != context.Players[i].UnlockSource).Any())
                throw new InvalidOperationException("SeedLibrary.PartyWitnessMismatch");
            return context with { Players = context.Players.Select(p =>
            {
                var transaction = party.Transactions.FirstOrDefault(t => t.Slot == p.Slot);
                return p with { Selection = transaction is null ? null : new(
                    party.Players[p.Slot].Offers.ToList().IndexOf(transaction.Option) + 1, transaction.OpeningRouteId,
                    p.OpeningPremise.OpeningRoute is not null) };
            }).ToArray() };
        }
        return context with { Players = [context.Players[0] with { Selection =
            SoloSelection(selectedRoute ?? SearchResultProjection.SelectedOpening(candidate)?.OpeningRouteId ?? "") }] };
    }

    internal static SeedLibraryOpeningSelection? SoloSelection(string route)
    {
        int? choice = null;
        const string prefix = "choice.";
        if (route.StartsWith(prefix, StringComparison.Ordinal))
        {
            int end = route.IndexOf('.', prefix.Length);
            if (end > prefix.Length && int.TryParse(route[prefix.Length..end], out int parsed))
            { choice = parsed; route = route[(end + 1)..]; }
        }
        return choice.HasValue || route.Length > 0 ? new(choice, route, true) : null;
    }
}
