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
    private WorkbenchSearchDraft? _resultDraft;
    private SeedLibraryEntry? _recheckedFavorite;

    // Live fallback when the search could not capture a restorable context.
    // Keep the detached row's observations and the original execution inputs.
    internal int? ImportUncapturedSearch(SearchResultAction action, WorkbenchSearchDraft draft)
    {
        UseRecordEnvironment(draft.Environment);
        ReopenedWithoutRequestedOpening = false;
        var result = action.Result;
        _searchOpeningSeed = result.Seed;
        _searchOpeningQuery = draft.Query;
        _searchOpeningPending = result.IsUnverified;
        if (draft.Players.Count == 0)
        {
            _librarySoloCustomRun = draft.Query.CustomRun;
            _librarySoloPremise = SeedLibraryContextCapture.OpeningPremise(draft.Query);
            if (_page.OrdinaryData is { } ordinary)
            {
                _librarySoloUnlocks = ordinary.FullUnlocks();
                _librarySoloUnlockSource = "AssumedFullyUnlocked";
            }
            else if (draft.SoloLobbyUnlocks is { } lobby)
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
        InstallResultOrigin(action.Provenance, action.Association, result.Seed, null, draft);
        return InstallSearchTargets(AnalysisSearchTargets.From(result.Seed, draft,
            result.EffectiveValidationDisposition, result.IsUnverified ? null : result.RewardOpenings));
    }

    private void InstallResultOrigin(SeedLibraryResultProvenance? provenance, SeedQueryAssociation? association,
        string seed, SeedLibraryContext? context, WorkbenchSearchDraft? draft = null)
    {
        _sourceEnvironmentSeed = seed;
        _sourceSearchEnvironment = context?.SearchEnvironment ?? draft?.Environment;
        _resultAssociation = association;
        // A one-off check has no history row. Take the original conditions along
        // so a later favorite does not need to borrow the current editor.
        _resultDraft = association is not null ? draft?.ToPresetIntent() : null;
        _resultOrigin = provenance is not null && provenance.SourceContextIdentity.Length == 0
            ? context is not null
                ? provenance with { SourceSeed = seed, SourceContextIdentity = SeedLibraryStore.ContextIdentity(seed, context) }
                : provenance with { AppliesToCurrentContext = false } : provenance;
        RefreshResultOrigin();
    }

    internal (SeedLibraryContext Context, SeedQueryAssociation? Association, SeedLibraryResultProvenance? Provenance, WorkbenchSearchDraft? Draft)
        CaptureResultOrigin(SeedLibraryContext context)
    {
        string seed = _page.LastFacts!.CanonicalSeed;
        if (_recheckedFavorite is { } reopened && !string.Equals(reopened.Seed, seed, StringComparison.OrdinalIgnoreCase))
            return (context, null, null, null);
        if (_recheckedFavorite is { ResultProvenance: { } history } favorite)
        {
            if (history.SourceContextIdentity.Length == 0 && favorite.Context is { } recorded)
                history = history with { SourceSeed = favorite.Seed, SourceContextIdentity = SeedLibraryStore.ContextIdentity(favorite.Seed, recorded) };
            var historicalOrigin = (favorite.Context is { } saved ? history.ForContext(favorite.Seed, saved) : history)
                .ForContext(seed, context);
            if (!historicalOrigin.AppliesToCurrentContext) return (context, null, historicalOrigin, null);
            if (favorite.Context is { } original) context = context.WithAutomaticSelectionsFrom(original);
            return (context, FavoriteSourceAssociation(favorite), historicalOrigin, null);
        }
        var origin = _resultOrigin?.ForContext(seed, context);
        return origin?.AppliesToCurrentContext == true ? (context, _resultAssociation, origin, _resultDraft) : (context, null, origin, null);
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

    internal void OpenSavedSearchResult(PersistedSearchResult result, SeedLibraryEntry? favorite = null,
        WorkbenchSearchDraft? source = null, SeedLibraryResultProvenance? provenance = null)
    {
        if (result.Context is not { } context) throw new InvalidOperationException("SeedLibrary.ContextMissing");
        if (context.SearchEnvironment is null && source?.Environment is { } environment)
            context = context with { SearchEnvironment = environment };
        var windows = SavedSearchTargets(result.Seed, context, result.SourceAssociation,
            result.EffectiveValidationDisposition, favorite, source, result.IsUnverified ? null : result.RewardOpenings);
        OpenPredictionContext(result.Seed, context, windows, unconfirmedRequest: result.IsUnverified);
        InstallResultOrigin(provenance ?? SeedLibraryResultProvenance.From(result, result.SourceAssociation),
            result.SourceAssociation, result.Seed, context, source);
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
        _resultDraft = null;
        _searchTargets = null;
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
        if (_canRetryOpening && _strictLibrarySeed == facts.CanonicalSeed && selected.ChoiceSlot is null &&
            facts.Neow?.Choices is { Count: > 0 } choices &&
            choices.All(c => c.IdentityPrecision is PredictionPrecision.Exact or PredictionPrecision.Partial))
            throw new InvalidOperationException(UnavailableOpening);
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
