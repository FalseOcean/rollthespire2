using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Controllers;

internal sealed partial class AnalysisPageController
{
    private SearchQuery _searchOpeningQuery = SearchQuery.Empty;
    private bool _searchOpeningPending;
    private string _searchOpeningSeed = "";
    private SeedLibraryResultProvenance? _resultOrigin;
    private SeedQueryAssociation? _resultAssociation;
    private SeedLibraryEntry? _recheckedFavorite;

    internal void ImportSearchOpening(SearchCandidate candidate, WorkbenchSearchDraft? draft, SeedLibraryContext? context,
        SeedQueryAssociation? association = null)
    {
        if (candidate.Authority.PlayersCount == 1)
            _librarySoloCustomRun = context?.CustomRun ?? draft?.Query.CustomRun;
        _searchOpeningSeed = candidate.Seed;
        _searchOpeningQuery = draft?.Query ?? SearchQuery.Empty;
        _searchOpeningPending = candidate.IsUnverified;
        if (context is { Players.Count: 1 })
        {
            _librarySoloUnlocks = LobbyUnlockReadout.Copy(context.Players[0].Unlocks);
            _librarySoloUnlockSource = context.Players[0].UnlockSource;
            _librarySoloPremise = context.Players[0].OpeningPremise;
            _soloExplicitOpening = !candidate.IsUnverified && SeedLibraryContextCapture.WithWitness(context, candidate).Players[0].Selection?.Explicit == true;
        }
        else if (draft is { Mode: Core.World.Snapshots.WorldGameMode.Singleplayer })
        {
            _librarySoloPremise = SeedLibraryContextCapture.OpeningPremise(draft.Query);
            if (draft.SoloLobbyUnlocks is { } lobby)
            {
                _librarySoloUnlocks = LobbyUnlockReadout.Copy(lobby);
                _librarySoloUnlockSource = "CapturedLobbySlot";
            }
            else if (draft.UseFullUnlocks)
            {
                _librarySoloUnlocks = MegaCrit.Sts2.Core.Unlocks.UnlockState.all.ToSerializable();
                _librarySoloUnlockSource = "AssumedFullyUnlocked";
            }
        }
        var sourceContext = context is not null && !candidate.IsUnverified
            ? SeedLibraryContextCapture.WithWitness(context, candidate) : context;
        if (sourceContext is { Mode: Core.World.Snapshots.WorldGameMode.Multiplayer })
            foreach (var player in sourceContext.Players)
                if (player.Selection?.Explicit == true) _partyExplicitSelections.Add(player.Slot);
        InstallResultOrigin(SeedLibraryResultProvenance.From(candidate, association), association, candidate.Seed, sourceContext);
    }

    private void InstallResultOrigin(SeedLibraryResultProvenance? provenance, SeedQueryAssociation? association,
        string seed, SeedLibraryContext? context)
    {
        _sourceEnvironmentSeed = seed;
        _sourceSearchEnvironment = context?.SearchEnvironment;
        _resultAssociation = association;
        _resultOrigin = provenance is not null && provenance.SourceContextIdentity.Length == 0
            ? context is not null
                ? provenance with { SourceSeed = seed, SourceContextIdentity = SeedLibraryStore.ContextIdentity(seed, context) }
                : provenance with { AppliesToCurrentContext = false } : provenance;
        RefreshResultOrigin();
    }

    internal (SeedQueryAssociation? Association, SeedLibraryResultProvenance? Provenance) CaptureResultOrigin(SeedLibraryContext context)
    {
        string seed = _page.LastFacts!.CanonicalSeed;
        if (_recheckedFavorite is { } reopened && !string.Equals(reopened.Seed, seed, StringComparison.OrdinalIgnoreCase))
            return (null, null);
        if (_recheckedFavorite is { ResultProvenance: { } history } favorite)
        {
            if (history.SourceContextIdentity.Length == 0 && favorite.Context is { } recorded)
                history = history with { SourceSeed = favorite.Seed, SourceContextIdentity = SeedLibraryStore.ContextIdentity(favorite.Seed, recorded) };
            var historicalOrigin = history.ForContext(seed, context);
            return (historicalOrigin.AppliesToCurrentContext ? FavoriteSourceAssociation(favorite) : null, historicalOrigin);
        }
        var origin = _resultOrigin?.ForContext(seed, context);
        return (origin?.AppliesToCurrentContext == true ? _resultAssociation : null, origin);
    }

    private void RefreshResultOrigin()
    {
        var provenance = _resultOrigin;
        Core.Identity.ModelKey[] pickups = [];
        if (provenance is not null)
        {
            try
            {
                var context = CaptureSeedLibraryContext();
                provenance = provenance.ForContext(_page.LastFacts!.CanonicalSeed, context);
                if (provenance.AppliesToCurrentContext &&
                    context.Players.FirstOrDefault(player => player.Slot == context.SelectedSlot) is { } owner)
                    pickups = ExplicitOpeningRelicFacts.DeclaredCapsuleContents(owner.OpeningPremise);
            }
            catch (InvalidOperationException) { provenance = provenance with { AppliesToCurrentContext = false }; }
        }
        _page.SetSearchSource(provenance, pickups);
    }

    internal void OpenSavedSearchResult(PersistedSearchResult result, SeedLibraryEntry? favorite = null)
    {
        if (result.Context is not { } context) throw new InvalidOperationException("SeedLibrary.ContextMissing");
        OpenPredictionContext(result.Seed, context);
        InstallResultOrigin(SeedLibraryResultProvenance.From(result, result.SourceAssociation), result.SourceAssociation, result.Seed, context);
        // The fresh match drives the prediction. The original receipt belongs to the bookmark.
        _recheckedFavorite = favorite;
    }

    internal void AnalyzeAdjacentSeed(string seed)
    {
        _sourceSearchEnvironment = null; _sourceEnvironmentSeed = null;
        // Only the first click imports evidence from Search. Subsequent predictions
        // use the configuration currently on screen, including per-seat unlocks.
        _resultOrigin = null;
        _resultAssociation = null;
        _recheckedFavorite = null;
        _strictLibrarySeed = "";
        _searchOpeningPending = false;
        _searchOpeningSeed = "";
        _searchOpeningQuery = SearchQuery.Empty;
        _librarySoloSelection = null;
        _page.SetSearchSource(null, []);
        _page.WithAdjacentSeed(seed, () =>
        {
            if (_partyDraft is not null) _partySelectionSeed = _page.CurrentDraft.RawSeed;
            AnalyzeCurrentDraft();
        });
    }

    private void ApplySearchOpening(SeedPredictionRequest request, SeedPredictionFacts facts)
    {
        if (!_searchOpeningPending && (_soloExplicitOpening || _librarySoloPremise.OpeningRoute is null)) return;
        _searchOpeningPending = false;
        _searchOpeningSeed = facts.CanonicalSeed;
        if (_searchOpeningQuery.OpeningRoute is null) return;
        var selected = ResolveSearchOpening(facts, _searchOpeningQuery);
        // The selection belongs to this prediction. The search keeps its recorded verdict.
        if (selected.Available)
            _page.SetPredictorContext(request.Character.CharacterKey, request.Ascension, 1, 0,
                request.AncientOptionConditions, selected.Route, selected.ChoiceSlot, "", notify: false);
    }

    internal static (int? ChoiceSlot, string Route, bool Available) ResolveSearchOpening(SeedPredictionFacts facts, SearchQuery query)
    {
        if (query.OpeningRoute is not { } opening) return (null, "", false);
        var choice = (facts.Neow?.Choices ?? []).FirstOrDefault(c => c.RelicKey == opening.RouteRelicKey);
        string route = "";
        bool unavailable = choice is null;
        if (choice is not null && query.OpeningRouteRelicRequirement is { IsEmpty: false } required)
        {
            var actual = choice.BonesOutcome?.OriginalRoutes.FirstOrDefault(r =>
                required.OrderMode == BonesRouteOrderMode.ExactOrder
                    ? r.AcquisitionOrder.SequenceEqual(required.RequiredRelicKeys)
                    : required.RequiredRelicKeys.All(k => r.AcquisitionOrder.Contains(k)));
            unavailable = actual is null;
            route = actual?.OpeningRewardContinuation?.Route.RouteId ?? actual?.RouteId ?? "";
        }
        return (choice?.SlotIndex, route, !unavailable);
    }
}
