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
        if (selected == SeedSearchEnvironment.Ordinary &&
            (original.Query.CustomRun is { ChangesRules: true } ||
             !OrdinarySearchData.TryGet(_runtime.Detection.NormalizedVersion, out _)))
        {
            string issue = original.Query.CustomRun is { ChangesRules: true }
                ? "query.environment.requires_compatible" : "query.environment.ordinary_data_unavailable";
            return Task.FromResult(seeds.ToDictionary(seed => seed, seed => new PersistedSearchResult
                { Seed = seed, ValidationDisposition = SearchDisposition.Unknown, ValidationIssue = issue }, StringComparer.Ordinal));
        }
        var (content, encounters) = SeedSearchEnvironmentInputs.Catalogs(selected, _runtime);
        var resolution = SearchPresetCompatibilityResolver.Resolve(original.WithoutEditorSnapshots().ToPresetIntent(),
            content, encounters, forSeedRecheck: true);
        if (!resolution.CanLoad)
        {
            // An unordered transform pair requires every named output. Only a
            // complete current card catalogue can prove that one is absent.
            var missing = resolution.Unresolved.Where(r => r.Reason is "StableIdentityMissingFromCurrentSemanticUniverse"
                    or "StableIdentityMissingFromCurrentSemanticUniverse:Cards")
                .Select(r => r.StableIdentity).ToHashSet(StringComparer.Ordinal);
            var required = missing.Count == 0 ? null : original.Query.StructuredOpeningEffects
                .Concat(original.Query.Players.SelectMany(p => p.Conditions.StructuredOpeningEffects))
                .Where(c => !c.IsEmpty && c.Scope == NeowStructuredEffectScope.TransformResults &&
                    c.OutputKind == NeowStructuredOutputKind.Card &&
                    (c.Kind, c.OutputKeys.Count) is (NeowStructuredConditionKind.ExactSingle, 1) or
                        (NeowStructuredConditionKind.ExactUnorderedPair, 1 or 2))
                .SelectMany(c => c.OutputKeys).Where(k => k.Category == BaseGameModelKeys.Categories.Card)
                .Select(k => k.Serialized).FirstOrDefault(missing.Contains);
            var identities = string.Join(", ", resolution.Unresolved.Select(r => r.StableIdentity).Distinct());
            var issue = required is not null ? "SavedRequiredCardMissing:" + required : resolution.Issue + ":" + identities;
            return Task.FromResult(seeds.ToDictionary(seed => seed, seed => new PersistedSearchResult { Seed = seed,
                ValidationDisposition = required is null ? SearchDisposition.Unknown : SearchDisposition.NoMatch,
                ValidationIssue = issue }, StringComparer.Ordinal));
        }
        var draft = BindPresetEnvironment(resolution.Draft!, selected);
        var compiled = draft.Compile(_runtime, out _);
        var profile = _runtime.Profile;
        var preparation = SearchPreparationCompiler.Compile(compiled, new(ProfileSeedGenerator.CreateProbeSeed(profile), 1, 1, 1));
        void Report(Exception exception, string stage, string seed = "", string messageKey = "issues.capture_failed")
        {
            RuntimeIssueLedger.Current.Record(exception, "HistorySeedRecheck", nameof(QueryWorkbenchFrame), stage,
                messageKey, correlationId: $"savedQuery={queryKey};seed={seed};query={compiled.SemanticFingerprint}");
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
                result.SourceAssociation = new(queryKey, SeedQueryAssociationKind.UserAssigned);
                results.Add(seed, result);
            }
            return results;
        }, cancel);
    }
}
