using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    internal Task<Dictionary<string, PersistedSearchResult>> CheckSavedSeeds(WorkbenchSearchDraft original,
        string queryKey, IReadOnlyList<string> seeds, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        // The saved predicates are the request. Reading the library neither needs an
        // editor transaction nor changes the draft or cursor of an ongoing search.
        var selected = _persistence.SearchEnvironment;
        var association = new SeedQueryAssociation(queryKey, SeedQueryAssociationKind.UserAssigned);
        Task<Dictionary<string, PersistedSearchResult>> AllSeeds(SearchDisposition verdict, string issue,
            SeedLibraryContext? prediction = null) => Task.FromResult(seeds.ToDictionary(seed => seed, seed =>
                new PersistedSearchResult { Seed = seed, SourceAssociation = association, Context = prediction,
                    ValidationDisposition = verdict, ValidationIssue = issue }, StringComparer.Ordinal));
        if (selected == SeedSearchEnvironment.Ordinary &&
            (original.Query.CustomRun is { ChangesRules: true } ||
             !OrdinarySearchData.TryGet(_runtime.Detection.NormalizedVersion, out _)))
        {
            string issue = original.Query.CustomRun is { ChangesRules: true }
                ? "query.environment.requires_compatible" : "query.environment.ordinary_data_unavailable";
            return AllSeeds(SearchDisposition.Unknown, issue);
        }
        var (content, encounters) = SeedSearchEnvironmentInputs.Catalogs(selected, _runtime);
        var intent = original.WithoutEditorSnapshots().ToPresetIntent();
        var resolution = SearchPresetCompatibilityResolver.Resolve(intent, content, encounters, forSeedRecheck: true);
        if (!resolution.CanLoad)
        {
            if (resolution.MissingRequiredOutput is not { } key)
                return AllSeeds(SearchDisposition.Unknown, resolution.Issue + ":" +
                    string.Join(", ", resolution.Unresolved.Select(r => r.StableIdentity).Distinct()));
            string issue = (key.Category == BaseGameModelKeys.Categories.Card ? "SavedRequiredCardMissing:" :
                "SavedRequiredContentMissing:") + key.Serialized;
            // A retired reward can disprove the search while the same roster and
            // opening are still usable for a fresh prediction. No Match witness.
            SeedLibraryContext? prediction = null;
            try
            {
                var current = SeedLibraryContextCapture.ForSearch(BindPresetEnvironment(intent, selected), _runtime);
                if (SearchPresetCompatibilityResolver.FindUnresolvedIntentReferences(current, content, "SeedLibrary").Count == 0)
                    prediction = current;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                RuntimeIssueLedger.Current.Record(ex, "HistorySeedRecheck", nameof(QueryWorkbenchFrame),
                    "MissingOutputPredictionContext", "issues.capture_failed", correlationId: $"savedQuery={queryKey}");
            }
            return AllSeeds(SearchDisposition.NoMatch, issue, prediction);
        }
        return CheckBoundSeeds(BindPresetEnvironment(resolution.Draft!, selected), association, seeds, cancel, "HistorySeedRecheck");
    }

    // A saved intent is rebound above. A current workbench draft already owns
    // its roster and unlocks, including a manually assigned local profile seat.
    private Task<Dictionary<string, PersistedSearchResult>> CheckBoundSeeds(WorkbenchSearchDraft draft,
        SeedQueryAssociation association, IReadOnlyList<string> seeds, CancellationToken cancel, string operation)
    {
        var compiled = draft.Compile(_runtime, out _);
        var profile = _runtime.Profile;
        var preparation = SearchPreparationCompiler.Compile(compiled, new(ProfileSeedGenerator.CreateProbeSeed(profile), 1, 1, 1));
        void Report(Exception exception, string stage, string seed = "", string messageKey = "issues.capture_failed")
        {
            RuntimeIssueLedger.Current.Record(exception, operation, nameof(QueryWorkbenchFrame), stage,
                messageKey, correlationId: $"savedQuery={association.QueryKey};seed={seed};query={compiled.SemanticFingerprint}");
        }
        SeedLibraryContext? context = null;
        string[] contextWarnings = [];
        try { context = SeedLibraryContextCapture.ForSearch(draft, _runtime); }
        catch (Exception ex)
        {
            contextWarnings = [ex.ToString()];
            Report(ex, "HistoryResultContextCapture");
        }
        // Only frozen inputs cross the worker boundary. This batch has no scan cursor.
        return Task.Run(() =>
        {
            var results = new Dictionary<string, PersistedSearchResult>(StringComparer.Ordinal);
            foreach (var seed in seeds)
            {
                cancel.ThrowIfCancellationRequested();
                var result = new PersistedSearchResult { Seed = seed, Context = context, CharacterKey = draft.Character.Serialized,
                    Ascension = draft.Ascension, QueryFingerprint = compiled.SemanticFingerprint,
                    ValidationDisposition = preparation.Disposition, ValidationIssue = preparation.Issue, ExecutionWarnings = contextWarnings };
                if (preparation.Plan is { } plan)
                {
                    try
                    {
                        if (!ProfileSeedRules.TryCanonicalizePredictionSeed(profile, seed, out var canonical, out var issue))
                            throw new InvalidDataException(issue);
                        var exact = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                            TrustedRootHashInput.FromCanonicalSeed(profile, canonical), cancel);
                        if (exact.Facts is { } facts) ProductionExactSearchEvaluator.ThrowIfPredictionFailed(facts);
                        var candidate = exact.ToCandidate(plan, canonical, contextWarnings);
                        result = SearchResultProjection.FromCandidate(candidate, compiled.SemanticFingerprint, context,
                            exception => Report(exception, "HistoryResultContextWitness", seed));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException cancelled ||
                        !cancel.IsCancellationRequested || cancelled.CancellationToken != cancel)
                    {
                        result.ValidationDisposition = SearchDisposition.Unknown;
                        result.ValidationIssue = ex.Message;
                        Report(ex, "ExactWorker", seed, "runtime.issue.manual_validation_failed");
                    }
                }
                // The current verdict belongs to this check. Only the authored conditions
                // follow the player when opening this result in Analysis and favoriting it.
                result.SourceAssociation = association;
                results.Add(seed, result);
            }
            return results;
        }, cancel);
    }
}
