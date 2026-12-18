using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

internal sealed partial class SearchWorkspace
{
    // The manual button asks about this row's original attempt. A Library recheck
    // and a new search deliberately bind the user's current progress instead.
    internal (PreparedSearch Plan, SearchEnvironmentSignature Environment)? RestoreRecordedSoloValidation(
        ModRuntimeSnapshot runtime, QueryHistoryEntry? history, PersistedSearchResult? stored,
        SearchResultAction action, SearchEnvironmentSignature current)
    {
        if (history is not { IdentityVersion: 2, EnvironmentKnown: true, EnvironmentSignature: { } saved } ||
            !SearchEnvironmentIdentity.IsComparable(saved) || !SearchEnvironmentIdentity.IsComparable(current) ||
            saved.GameVersionIdentity != runtime.Detection.NormalizedVersion || saved.GameVersionIdentity != current.GameVersionIdentity ||
            saved.RngRuleIdentity != current.RngRuleIdentity || saved.UnlockFingerprint.Length == 0 ||
            saved.UnlockFingerprint == current.UnlockFingerprint || saved.SemanticOverallHash.Length == 0 ||
            saved.SemanticOverallHash != current.SemanticOverallHash || !RecordDisplayEnvironment.HaveSameDomains(saved, current) ||
            history.RuntimeEnvironmentFingerprint != saved.Fingerprint ||
            stored is not { IsUnverified: true, SupportScope.Evidence.Unlock: { Source: RequestFactSource.CurrentAccount,
                Complete: true } recorded } || action.Result is not { IsUnverified: true } ||
            stored.QueryFingerprint.Length == 0 || stored.QueryFingerprint != action.Result.QueryFingerprint ||
            stored.CharacterKey != action.Result.CharacterKey || stored.Ascension != action.Result.Ascension ||
            stored.Seed != action.Result.Seed || history.Id != action.HistoryId) return null;

        var link = AssociationFor(history, stored);
        if (stored.SourceAssociation != link || action.Association != link || action.Result.SourceAssociation != link ||
            action.Draft is not { Environment: SeedSearchEnvironment.Compatible, UseFullUnlocks: false,
                SoloLobbyUnlocks: null, RequiresLobbyRead: false } intent ||
            QueryHistoryIdentity.Key(intent) != history.QueryKey ||
            SearchResultProjection.BindSavedValidationDraft(history, stored) is not
                { Mode: WorldGameMode.Singleplayer, Players.Count: 0, Query.Players.Count: 0,
                    Environment: SeedSearchEnvironment.Compatible, UseFullUnlocks: false, SoloLobbyUnlocks: null } draft ||
            draft.Profile != runtime.Profile.ProfileId || draft.GameVersion != saved.GameVersionIdentity ||
            draft.Character.Serialized != stored.CharacterKey || draft.Ascension != stored.Ascension ||
            history.EnvironmentFingerprint != QueryHistoryIdentity.EnvironmentKey(draft, saved) ||
            (stored.Context ?? history.Context) is not { Players: [{ UnlockSource: "CapturedLocalProfile", Unlocks: { } progress }] })
            return null;

        var expected = new SeedLibraryContext(draft.GameVersion, runtime.Profile.ProfileId, draft.Mode, draft.Ascension,
            [new(0, draft.Character, progress, "CapturedLocalProfile", draft.AncientPremises,
                SeedLibraryContextCapture.OpeningPremise(draft.Query), null)])
            { SearchEnvironment = draft.Environment, CustomRun = draft.Query.CustomRun };
        string identity = SeedLibraryStore.ContextIdentity(stored.Seed, expected);
        bool SameContext(SeedLibraryContext? context) =>
            context is { SelectedSlot: 0, Players: [{ Slot: 0, Selection: null }] } &&
            SeedLibraryStore.ContextIdentity(stored.Seed, context) == identity;
        // A history can span several post-tutorial runs with identical search
        // rules. Its first capture is a fallback, never a replacement for a row.
        if (!SameContext(stored.Context ?? history.Context) || !SameContext(action.Result.Context ?? history.Context) ||
            !SameContext(action.Context ?? history.Context) ||
            action.Provenance.SourceContextIdentity.Length > 0 && action.Provenance.SourceContextIdentity != identity ||
            action.Provenance.RecordedEnvironment is { } shown &&
                SearchEnvironmentIdentity.Compare(shown, saved).Status != SearchEnvironmentComparisonStatus.Same)
            return null;

        // An unlock can change the observed card/relic catalogs too. Recompute the
        // entire signature with today's models and the saved DTO, without waiving
        // any changed or unavailable domain, world rule, or discovered act.
        var frozen = LobbyUnlockReadout.Copy(progress);
        var unlocks = UnlockState.FromSerializable(frozen);
        var restored = SearchEnvironmentSignatureBuilder.CaptureCompatible(runtime, unlocks);
        if (EnvironmentComparison(history, restored).Status != SearchEnvironmentComparisonStatus.Same ||
            QueryHistoryIdentity.EnvironmentKey(draft, restored) != history.EnvironmentFingerprint) return null;
        var authority = RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(runtime.Profile,
            ProfileSeedGenerator.CreateProbeSeed(runtime.Profile), CharacterIdentity.FromKey(draft.Character),
            draft.Ascension, runtime.Detection.DisplayVersion, predictionGameMode: WorldGameMode.Singleplayer,
            predictionGameModeAuthority: PredictionGameModeAuthority.ExplicitRequest,
            explicitUnlockState: new RequestSupportEvidenceCapture.RecordedAccountUnlocks(unlocks, recorded));
        // Scenario capture also needs the frozen DTO. Keep it on this temporary
        // compilation only. The source draft and its local-account label stay intact.
        var compiled = (draft with { SoloLobbyUnlocks = frozen }).Compile(runtime, out _, capturedAuthority: authority);
        if (compiled.SemanticFingerprint != stored.QueryFingerprint ||
            !ProvesManualValidationSource(history, stored, compiled)) return null;
        var execution = SearchPreparationCompiler.Compile(compiled, new(stored.Seed, 1, 1, 1, SkipExactValidation: false));
        if (!execution.Success || execution.Plan is not { } plan) throw new InvalidOperationException(execution.Issue);

        return ProvesRecordedAttempt(runtime, history, stored, plan) ? (plan, restored) : null;
    }

    // Before the first manual attempt only the scan checkpoint carries the
    // full execution identity. A failed check has its own one-seed checkpoint.
    private bool ProvesRecordedAttempt(ModRuntimeSnapshot runtime, QueryHistoryEntry history,
        PersistedSearchResult stored, PreparedSearch plan)
    {
        bool SameExecution(SearchContinuationSnapshot scan) =>
            scan.SemanticFingerprint == stored.QueryFingerprint && scan.SnapshotFingerprint.Length > 0 &&
            scan.ContinuationFingerprint.Length > 0 &&
            scan.ContinuationFingerprint == SearchContinuationIdentity.For(plan with
                { RunOptions = plan.RunOptions with { MapLossy = scan.MapSearch?.RequestedOptions } });
        var retry = ManualValidationContinuation(history, stored.Seed, stored.QueryFingerprint);
        if (retry is null)
            return history.Continuation is { } active && SameExecution(active) || history.RetainedContinuations.Any(SameExecution);
        return SameExecution(retry) && retry.PendingCandidates is [{ Stage: "ManualCandidateCheck" } pending] &&
            pending.Seed == stored.Seed && pending.QueryFingerprint == retry.SemanticFingerprint &&
            pending.SnapshotFingerprint == retry.SnapshotFingerprint && pending.ContinuationFingerprint == retry.ContinuationFingerprint &&
            VisibleSeedCandidateCodec.TryParseOrdinal(runtime.Profile, stored.Seed, out ulong ordinal, out _, out _) &&
            ordinal == pending.Ordinal && retry.NextOrdinal == ordinal &&
            history.ManualValidationSources.Any(source => source is { Version: 2, Authorities: [{ Slot: 0 }] } &&
                source.SnapshotFingerprint == retry.SnapshotFingerprint && source.SemanticFingerprint == retry.SemanticFingerprint &&
                source.Proves(plan.Model.CompiledSearch, history.QueryKey, plan.Model.CombatRewardRoutePolicy));
    }
}
