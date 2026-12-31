using System.Text.Json;
using System.Text.Json.Serialization;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Infrastructure.Diagnostics;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Workspace;

// Latest acknowledged Workbench attempt, independent of whichever history the UI is displaying.
// Keep a bounded list of detached receipts so the feedback action never reruns a seed.
internal sealed class SearchFeedbackAttempt
{
    internal const int CandidateLimit = 64;
    private const int EvidenceLimit = 16;
    private const int TextLimit = 4096;
    private const int CandidateJsonLimit = 24 * 1024;
    internal static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { Persistence.UserDocumentJson.ModelKeys, new JsonStringEnumConverter() }
    };

    public string BatchId { get; init; } = "";
    public string LogSessionId { get; init; } = "";
    public string QueryFingerprint { get; init; } = "";
    public JsonElement? Request { get; init; }
    public SearchProgressSnapshot? LastCheckpoint { get; set; }
    public string? ExecutionPlanId { get; set; }
    public ulong? ScannedFrontierOrdinal { get; set; }
    public ulong? ContinuationOrdinal { get; set; }
    public int? PendingCount { get; set; }
    public IReadOnlyList<SearchPendingCandidate>? Pending { get; set; }
    public int ReceivedCount { get; set; }
    public List<JsonElement> FirstReceivedCandidates { get; init; } = [];

    internal static SearchFeedbackAttempt Start(SearchStartContext request, string sessionId, WorkbenchSearchDraft? editor = null)
    {
        var plan = request.Plan;
        var compiled = plan.Model.CompiledSearch;
        var context = compiled.Context;
        var draft = request.Draft;
        return new()
        {
            BatchId = request.BatchId, LogSessionId = sessionId,
            QueryFingerprint = compiled.SemanticFingerprint,
            Request = JsonSerializer.SerializeToElement(new
            {
                request.BatchId, LogSessionId = sessionId, request.HistoryId, request.QueryKey,
                request.EnvironmentFingerprint, request.StartedAtUtc,
                EnvironmentSignature = request.Environment,
                Rt2Version = typeof(SearchWorkspace).Assembly.GetName().Version?.ToString(),
                Rt2ModuleId = typeof(SearchWorkspace).Module.ModuleVersionId,
                QueryFingerprint = compiled.SemanticFingerprint,
                AuthoredDraft = editor?.WithoutCapturedAuthority(), draft.Environment,
                plan.SnapshotFingerprint, plan.CanonicalStartSeed, request.ScanStartOrdinal, plan.SourceIdentity,
                MappedOrigin = plan.IsMapped ? (ulong?)plan.MappedStartOrdinal : null,
                ResumedFromOrdinal = request.Resolution.Continuation?.NextOrdinal,
                ExplicitOrigin = request.Resolution.ExplicitOriginChangeId.Length > 0,
                plan.RunOptions, plan.Model.ProfileId, GameVersion = plan.Model.Detection.NormalizedVersion,
                context.UnlockSnapshotFingerprint, context.CatalogFingerprint,
                context.EffectSnapshotFingerprint, context.WorldSnapshotFingerprint,
                draft.Character, draft.Ascension, draft.Mode, draft.ObservationVersion,
                draft.AncientPremises, draft.Query, Context = SearchContext(request.Context, includeEncounters: true),
                Players = draft.Players.Select(player => new { player.Slot, player.Character, player.UnlockSource })
            }, Json)
        };
    }

    internal void Receive(SearchCandidate candidate)
    {
        ReceivedCount++;
        if (FirstReceivedCandidates.Count >= CandidateLimit) return;
        var evaluation = candidate.Evaluation;
        var neow = candidate.Facts?.Neow;
        var party = candidate.Party;
        var receipt = new
        {
            candidate.Seed, candidate.CharacterKey, candidate.Ascension, candidate.ProfileId,
            candidate.SnapshotFingerprint, candidate.IsUnfiltered, candidate.ValidationDisposition,
            ValidationIssue = LimitText(candidate.ValidationIssue), FailureCode = LimitText(evaluation.FailureCode)
        };
        var details = JsonSerializer.SerializeToElement(new
        {
            ExecutionWarnings = Sample(candidate.ExecutionWarnings, LimitText),
            MatchedRouteIds = Sample(evaluation.MatchedRouteIds, LimitText),
            Witnesses = Sample(evaluation.Witnesses, witness => witness),
            Evidence = Sample(evaluation.Evidence, item => item),
            RouteRejections = Sample(evaluation.RouteRejections, rejection => rejection with { Reason = LimitText(rejection.Reason) }),
            ReplayEstimate = evaluation.ReplayEstimate is { } estimate ? new
            {
                estimate.Disposition, estimate.Assumptions, Issue = LimitText(estimate.Issue),
                Routes = Sample(estimate.Routes, LimitText), Evidence = Sample(estimate.Evidence, item => item)
            } : null,
            Neow = neow is null ? null : new
            {
                neow.IdentityPrecision, neow.Status, neow.IssueCode,
                Choices = Sample(neow.Choices, OpeningChoice)
            },
            Party = party is null ? null : new
            {
                party.PartyFingerprint, party.ObservationWindow, party.Players,
                Transactions = Sample(party.Transactions, transaction => new
                {
                    transaction.Slot, transaction.Option, transaction.Intent, transaction.Choices, transaction.OpeningRouteId,
                    Offers = Sample(transaction.Offers, EffectGroup), Results = Sample(transaction.Results, EffectGroup)
                })
            },
            candidate.MapSearch
        }, Json);
        // Even an unusually large modded result keeps its seed and original disposition.
        bool detailsOmitted = details.GetRawText().Length > CandidateJsonLimit;
        FirstReceivedCandidates.Add(JsonSerializer.SerializeToElement(new
        {
            Receipt = receipt, Details = detailsOmitted ? (JsonElement?)null : details, DetailsOmitted = detailsOmitted
        }, Json));
    }

    internal void Checkpoint(SearchProgressSnapshot progress, SearchContinuationSnapshot? continuation,
        ulong? scannedFrontier, string? planId)
    {
        LastCheckpoint = progress with
        {
            FailureCode = LimitText(progress.FailureCode), CleanupIssue = LimitText(progress.CleanupIssue),
            ReplayAssumptions = LimitText(progress.ReplayAssumptions),
            ExecutionWarnings = progress.ExecutionWarnings.Take(EvidenceLimit).Select(LimitText).ToArray()
        };
        ScannedFrontierOrdinal = scannedFrontier;
        ContinuationOrdinal = continuation?.NextOrdinal;
        ExecutionPlanId = planId;
        var pending = continuation?.PendingCandidates;
        PendingCount = pending?.Count;
        Pending = pending?.Take(EvidenceLimit).Select(item => item with { ExceptionText = LimitText(item.ExceptionText) }).ToArray();
    }

    internal static string LimitText(string value) => value.Length <= TextLimit ? value : value[..TextLimit] + " [truncated]";

    private static object Sample<T, TProjection>(IReadOnlyList<T> items, Func<T, TProjection> project) =>
        new { items.Count, Items = items.Take(EvidenceLimit).Select(project).ToArray() };

    internal static object? SearchContext(Persistence.SeedLibraryContext? context, bool includeEncounters = false) => context is null ? null : new
    {
        context.GameVersion, context.Profile, context.Mode, context.Ascension, context.SelectedSlot,
        context.SearchEnvironment, context.CustomRun,
        Players = context.Players.Select(player => new
        {
            player.Slot, player.Character, player.UnlockSource, player.AncientPremises,
            player.OpeningPremise, player.Selection, player.Unlocks.NumberOfRuns, player.Unlocks.UnlockedEpochs,
            EncountersSeen = includeEncounters
                ? player.Unlocks.EncountersSeen?.Select(id => new ModelKey(id.Category, id.Entry)).ToArray()
                : null
        }).ToArray()
    };

    private static object EffectGroup(PredictedEffectGroup group) => new
    {
        group.GroupId, group.GroupOrder, group.SelectionPolicy, group.RequiredSelectionCount,
        group.SelectionSetId, group.BundleId, group.SourceRelicKey,
        Orders = Sample(group.OrderedItems, effect => new
        {
            effect.Kind, effect.TargetKey, effect.SourceKey, effect.ItemOrder, effect.Multiplicity, effect.Amount,
            effect.Precision, effect.OfferItemId, effect.Relation
        })
    };

    private static object OpeningChoice(NeowChoiceResult choice) => new
    {
        choice.SlotIndex, choice.RelicKey, choice.IdentityPrecision, choice.EffectPrecision,
        EffectGroups = Sample(choice.EffectGroups, EffectGroup),
        Bones = choice.BonesOutcome is { } bones ? new
        {
            bones.OfferedRelics, bones.OrderComparisonStatus,
            Routes = Sample(bones.OriginalRoutes, route => new
            {
                route.RouteId, route.AcquisitionOrder, route.Precision, route.RouteProjectionStatus, route.EffectiveRouteStatus,
                route.PlayerChoiceSelections,
                Relics = Sample(route.RelicScopedResults, result => new
                {
                    result.SourceRelicKey, result.Precision, Effects = Sample(result.EffectGroups, EffectGroup)
                })
            })
        } : null
    };
}

internal sealed partial class SearchWorkspace
{
    // A check has no batch or cursor. Freeze only the last verdict accepted by a
    // manual UI entry point, before the draft, lobby or current selection changes.
    private string? _seedCheckJson;
    private string? _seedCheckCaptureIssue;

    internal void RecordSeedCheck(string source, WorkbenchSearchDraft draft, Persistence.PersistedSearchResult result)
    {
        _seedCheckJson = null;
        _seedCheckCaptureIssue = null;
        try
        {
            var context = result.Context;
            _seedCheckJson = JsonSerializer.Serialize(new
            {
                SchemaVersion = 1, Source = source, PublishedUtc = DateTimeOffset.UtcNow, result.Seed,
                SearchEnvironment = context?.SearchEnvironment ?? SearchEnvironment,
                EnvironmentFingerprint = CurrentEnvironmentFingerprint,
                Request = new
                {
                    draft.Character, draft.Ascension, draft.Mode, draft.ObservationVersion,
                    draft.AncientPremises, draft.UseFullUnlocks, draft.WithoutCapturedAuthority().Query,
                    Players = draft.Players.Select(player => new { player.Slot, player.Character, player.UnlockSource })
                },
                result.QueryFingerprint, ContextAvailable = context is not null,
                Context = SearchFeedbackAttempt.SearchContext(context, includeEncounters: true),
                result.ValidationDisposition, ValidationIssue = SearchFeedbackAttempt.LimitText(result.ValidationIssue),
                result.WitnessOpeningRouteId, result.RewardOpenings, result.RewardHits, result.CustomOpening,
                ReplayEstimate = result.ReplayEstimate is { } estimate ? new
                {
                    estimate.Disposition, Assumptions = SearchFeedbackAttempt.LimitText(estimate.Assumptions),
                    Issue = SearchFeedbackAttempt.LimitText(estimate.Issue)
                } : null
            }, SearchFeedbackAttempt.Json);
            Feedback.Write("Check", Guid.NewGuid().ToString("N"), source, JsonSerializer.Deserialize<JsonElement>(_seedCheckJson),
                outcome: result.EffectiveValidationDisposition.ToString());
        }
        catch (Exception ex)
        {
            _seedCheckCaptureIssue = "SeedCheckEvidence: " + ex.GetType().Name;
            RuntimeIssueLedger.Current.Record(ex, "FeedbackMetadataCaptureFailed", nameof(SearchWorkspace),
                "SeedCheckEvidence", "runtime.issue.feedback_metadata_failed", RuntimeIssueSeverity.Warning,
                correlationId: source + "/" + result.Seed);
        }
    }

    internal string? CaptureSeedCheckFeedbackJson(List<string> warnings)
    {
        if (_seedCheckCaptureIssue is not null) warnings.Add(_seedCheckCaptureIssue);
        return _seedCheckJson;
    }

    internal FeedbackInputFile SearchInputs { get; }
    internal FeedbackInputFile AnalysisInputs { get; }
    internal FeedbackJournal Feedback { get; }
    internal FeedbackInputAttachment SearchInputsForExport() => SearchInputs.ForExport(_workspace.LatestSearchFeedback?.BatchId);

    internal void RecordSearchInputs(SearchStartContext start, string sessionId)
    {
        var plan = start.Plan;
        var compiled = plan.Model.CompiledSearch;
        var request = new { start.BatchId, LogSessionId = sessionId, start.HistoryId, start.QueryKey,
            start.EnvironmentFingerprint, start.StartedAtUtc, start.ScanStartOrdinal, plan.CanonicalStartSeed,
            plan.SourceIdentity, MappedOrigin = plan.IsMapped ? (ulong?)plan.MappedStartOrdinal : null,
            plan.SnapshotFingerprint, compiled.SemanticFingerprint, AuthoredQuery = start.Draft.Query,
            EffectiveQuery = compiled.Query, compiled.NormalizedQuery, compiled.Context.EvaluationAssumptions,
            plan.Model.Detection, plan.Model.ProfileId, plan.Model.Evaluation, plan.Model.CombatRewardRoutePolicy, plan.Model.ExactOptions,
            plan.RunOptions, plan.ResolvedScanCount, start.Resolution.Continuation,
            start.Draft.AncientPremises, start.Draft.UseFullUnlocks, start.Draft.ObservationVersion,
            SearchMode = Preferences.SearchMode };
        var data = start.Draft.Environment == SeedSearchEnvironment.Ordinary &&
            Infrastructure.Snapshots.OrdinarySearchData.TryGet(plan.Model.Detection.NormalizedVersion, out var embedded)
                ? embedded : null;
        var input = new FeedbackPredictionInputs("Search", start.BatchId, request, compiled.Context.Authority,
            compiled.Context.Party, data?.RuntimeAuthority ?? RuntimeAuthorityEnvironment.Current.Authority, data?.GameAssemblySha256);
        SearchInputs.Record(start.BatchId, input.Encode);
    }

    internal void InstallSearchFeedback(SearchFeedbackAttempt attempt)
    {
        _workspace.LatestSearchFeedback = attempt;
        MarkWorkspaceDirty();
    }

    internal string? CaptureSearchFeedbackJson()
    {
        var attempt = _workspace.LatestSearchFeedback;
        // Saved display rows can be from several attempts. Their own source and legacy
        // precision survive, but a selected history never supplies missing session details.
        var selected = _workspace.ResultDraft is not null && (_workspace.ActiveHistoryId.Length > 0 || _workspace.Results.Count > 0) &&
                       (attempt is null || attempt.BatchId != _workspace.ResultBatchId)
            ? new
            {
                _workspace.ActiveHistoryId, DisplayBatchId = _workspace.ResultBatchId,
                Request = new
                {
                    _workspace.ResultDraft.Character, _workspace.ResultDraft.Ascension, _workspace.ResultDraft.Mode,
                    _workspace.ResultDraft.AncientPremises, _workspace.ResultDraft.WithoutCapturedAuthority().Query,
                    Players = _workspace.ResultDraft.Players.Select(player => new { player.Slot, player.Character, player.UnlockSource })
                },
                Context = SearchFeedbackAttempt.SearchContext(_workspace.ResultContext), Count = _workspace.Results.Count,
                LastStoredRows = _workspace.Results.TakeLast(SearchFeedbackAttempt.CandidateLimit).Select(row => new
                {
                    row.Seed, row.CharacterKey, row.Ascension, row.QueryFingerprint, row.SourceAssociation,
                    row.IsUnverified, row.ValidationDisposition, row.IsUnfiltered,
                    ValidationIssue = SearchFeedbackAttempt.LimitText(row.ValidationIssue),
                    row.WitnessOpeningRouteId
                }).ToArray()
            }
            : null;
        if (attempt is null && selected is null) return null;
        return JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            LatestAttemptSelection = "LatestInstalledSession;SeeOperationsForAdmissionAndStartupFailures",
            LatestAttempt = attempt,
            RunningExactRejections = _runtime?.PendingRejections(attempt?.BatchId),
            LatestAttemptIsExecuting = attempt is not null && _runtime?.IsReceivingSearchFeedback(attempt) == true,
            SelectedStoredHistory = selected
        }, SearchFeedbackAttempt.Json);
    }
}
