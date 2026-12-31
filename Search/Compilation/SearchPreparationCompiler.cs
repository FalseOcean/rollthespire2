using RolltheSpire2.Core.Authority;
using System.Security.Cryptography;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Compilation;

/// <summary>
/// Production S0 compile boundary. CompiledSearch is projected directly to Exact
/// evaluation criteria; no Legacy execution DTO, Fast plan, or backend planner is built.
/// </summary>
public static class SearchPreparationCompiler
{
    // Party ForPlayer is also used during per-candidate Exact evaluation. The
    // necessary-condition preparation belongs to the immutable compiled input,
    // rather than being rebuilt for each seed or copied from another player.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CompiledSearch,
        Lazy<VariantOpeningPreparation>> VariantOpeningPreparations = new();

    private static VariantOpeningPreparation PrepareVariantOpening(CompiledSearch compiled) =>
        VariantOpeningPreparations.GetValue(compiled, static source => new Lazy<VariantOpeningPreparation>(
            () => VariantOpeningPreparation.Prepare(source), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    internal static SearchModel ForPlayer(SearchModel parent, CompiledSearch player)
    {
        var projection = CompiledSearchEvaluationProjector.Project(player);
        // Match the top-level Exact admission: runtime-proven equivalence is valid,
        // while lossy and unsupported projections remain rejected.
        if (projection.Fidelity is ProjectionFidelity.LossyButConservative or ProjectionFidelity.Unsupported)
            throw new InvalidOperationException("Party.PlayerProjection:" + string.Join(",", projection.Diagnostics));
        return new(player, projection.Evaluation, BuildCombatRewardRoutePolicy(player), player.SemanticFingerprint)
        { IncludeDiagnostics = parent.IncludeDiagnostics, ExactOptions = ShionExactTrialOptions.Off, VariantOpening = PrepareVariantOpening(player) };
    }

    public static SearchPreparationResult Compile(CompiledSearch compiled, SearchRunOptions runOptions) =>
        Compile(compiled, runOptions, feasibilityOfCompiled: null);

    internal static SearchPreparationResult Compile(CompiledSearch compiled, SearchRunOptions runOptions,
        SearchFeasibilityResult? feasibilityOfCompiled)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        ArgumentNullException.ThrowIfNull(runOptions);
        runOptions = runOptions with
        {
            MapLossy = (runOptions.MapLossy ?? MapLossyOptions.Default).Normalize(),
            GpuRootBatchSize = GpuRootBatchSizes.Normalize(runOptions.GpuRootBatchSize)
        };

        SearchContext context = compiled.Context;
        RuntimeVersionResolution compatibility = RuntimeProfileRegistry.Resolve(context.Detection);
        IRuntimeProfile profile = RuntimeProfileRegistry.Select(compatibility);
        if (profile.ProfileId == RuntimeProfileId.Unsupported || profile.ProfileId != context.ProfileId)
            return Reject(SearchDisposition.Unsupported, "ProfileDetectionMismatch");
        if (!compatibility.AllowsProductionSearch || compatibility.Blocks(CompatibilityDomainMask.RuntimeBinding))
        {
            return Reject(SearchDisposition.Unknown,
                compatibility.IsKnownIncompatible
                    ? "KnownIncompatibleCompatibilitySearchFailClosed:" + compatibility.EvidenceCode
                    : "UnsupportedCompatibilitySearchFailClosed:" + compatibility.EvidenceCode);
        }
        if (profile.ProfileId == RuntimeProfileId.Beta110 && !Beta110ValidationAuthority.RuntimeAccepted)
            return Reject(SearchDisposition.Unknown, "Beta110PendingUserValidationSearchFailClosed");

        string? contextIssue = ValidateContext(compiled);
        if (contextIssue is not null) return Reject(SearchDisposition.Unknown, contextIssue);
        if (CustomRunPredicates.Admission(compiled) is { } rejection)
            return Reject(rejection.Disposition, rejection.FailureCode);
        if (CustomRunPredicates.Conflict(compiled) is { } conflict) return Reject(SearchDisposition.NoMatch, conflict);

        if (context.Party is not null)
        {
            var verified = SearchCompiler.Compile(compiled.Query, context);
            if (verified.SemanticFingerprint != compiled.SemanticFingerprint || verified.Status != compiled.Status ||
                System.Text.Json.JsonSerializer.Serialize(verified.NormalizedQuery) != System.Text.Json.JsonSerializer.Serialize(compiled.NormalizedQuery))
                return Reject(SearchDisposition.Unsupported, "Party.CompiledPredicateMismatch");
            if (compiled.Status == QueryNormalizationStatus.Impossible)
                return Reject(SearchDisposition.NoMatch, "Party.InitialConjunctionImpossible");
            if (SearchFeasibilityAnalyzer.DarvConflict(verified) is { } darvProof)
                return Reject(SearchDisposition.NoMatch, "SearchImpossible:" + darvProof.ReasonCode + ":" + darvProof.Diagnostic);
            if (SearchFeasibilityAnalyzer.CrystalRelicConflict(verified) is { } crystalProof)
                return Reject(SearchDisposition.NoMatch, "SearchImpossible:" + crystalProof.ReasonCode + ":" + crystalProof.Diagnostic);
        }
        else
        {
            var runnable = compiled.Status == QueryNormalizationStatus.Impossible ? compiled : SearchRuleRemainders.For(compiled).Compiled;
            SearchFeasibilityResult feasibility = ReferenceEquals(runnable, compiled) && feasibilityOfCompiled is not null
                ? feasibilityOfCompiled : SearchFeasibilityAnalyzer.Analyze(runnable);
            if (feasibility.IsImpossible)
                return Reject(SearchDisposition.NoMatch, "SearchImpossible:" + feasibility.Proof!.ReasonCode + ":" + feasibility.Proof.Diagnostic);
        }

        if (runOptions.ScanCount <= 0) return Reject(SearchDisposition.Unsupported, "ScanCountMustBePositive");
        if (runOptions.TargetMatchCount <= 0) return Reject(SearchDisposition.Unsupported, "TargetMatchCountMustBePositive");
        if (runOptions.WorkerCount is < 1 or > 64) return Reject(SearchDisposition.Unsupported, "WorkerCountOutsideSupportedRange");
        if (runOptions.ManualFamilyOrder is { Count: > 0 } manualOrder)
        {
            if (manualOrder.Any(string.IsNullOrWhiteSpace) ||
                manualOrder.Distinct(StringComparer.Ordinal).Count() != manualOrder.Count)
                return Reject(SearchDisposition.Unsupported, "ManualFamilyOrder.InvalidOrDuplicateUnit");
            // The request owns its order: subsequent draft edits cannot change a
            // compiled attempt, its replay workload, or startup planning.
            runOptions = runOptions with { ManualFamilyOrder = Array.AsReadOnly(manualOrder.ToArray()) };
        }
        else runOptions = runOptions with { ManualFamilyOrder = null };
        if (!profile.TryCanonicalizeSeed(runOptions.StartSeed, out string canonicalStart, out string seedIssue))
            return Reject(SearchDisposition.Unsupported, "InvalidStartSeed:" + seedIssue);

        if (!Enum.IsDefined(runOptions.SeedRange))
            return Reject(SearchDisposition.Unsupported, "InvalidSeedRange");
        long resolvedScanCount = runOptions.ScanCount;
        ulong? textCapacity = null;
        if (RuntimeProfilePolicies.UsesBeta110SharedAlgorithms(context.ProfileId))
        {
            if (!VisibleSeedCandidateCodec.TryParseOrdinal(profile, canonicalStart, out ulong startOrdinal, out _, out string ordinalIssue))
                return Reject(SearchDisposition.Unsupported, "InvalidStartSeedOrdinal:" + ordinalIssue);
            textCapacity = VisibleSeedCandidateCodec.SpaceSize(profile) - startOrdinal;
        }

        ExactSearchEvaluationProjectionResult projection = CompiledSearchEvaluationProjector.Project(compiled);
        if (projection.Fidelity is ProjectionFidelity.LossyButConservative or ProjectionFidelity.Unsupported)
            return Reject(SearchDisposition.Unsupported,
                "ExactEvaluationProjectionFailClosed:" + projection.Fidelity + ":" + string.Join(",", projection.Diagnostics));

        ExactSearchEvaluationProjection evaluation = projection.Evaluation;
        CompatibilityDomainMask requiredDomains = RequiredCompatibilityDomains(evaluation);
        if (compiled.NormalizedQuery.MerchantRelicConditions.Count > 0 ||
            compiled.NormalizedQuery.Players.Any(p => p.Conditions.MerchantRelicConditions.Count > 0))
            requiredDomains |= CompatibilityDomainMask.RelicSequence;
        if (compatibility.Blocks(requiredDomains))
            return Reject(SearchDisposition.Unknown,
                $"CompatibilityDomainFailClosed:required={requiredDomains};blocked={compatibility.BlockedDomains};evidence={compatibility.EvidenceCode}");
        // Missing observations are evaluated as Unknown by their providers. They
        // cannot prevent independent known predicates from participating or be
        // mistaken for a query-wide mismatch before any seed is observed.

        CombatRewardRoutePolicyContract rewardPolicy = BuildCombatRewardRoutePolicy(compiled);
        var model = PrepareRewardPools(new SearchModel(compiled, evaluation, rewardPolicy, compiled.SemanticFingerprint)
        { IncludeDiagnostics = runOptions.IncludeDiagnostics, ExactOptions = ShionExactTrialOptions.CaptureEnvironment(),
            VariantOpening = PrepareVariantOpening(compiled) });
        var source = SearchCandidateSource.Select(model, runOptions, out bool bindSource);
        if (source is null) return Reject(SearchDisposition.Unsupported, "MappedCursorSourceMismatch");
        var plan = new PreparedSearch(model, runOptions, canonicalStart, resolvedScanCount, "") { CandidateSource = source };
        if (plan.IsMapped)
        {
            if (plan.OrdinalLimit == 0) return Reject(SearchDisposition.Unsupported, "EmptyMappedSearchRange");
            ulong origin = runOptions.MappedStartOrdinal ?? profile.ComputeRootSeed(canonicalStart) % source.Count;
            if (origin >= source.Count) return Reject(SearchDisposition.Unsupported, "InvalidMappedSearchRange");
            resolvedScanCount = (long)Math.Min((ulong)runOptions.ScanCount, source.Count - origin);
            plan = plan with
            {
                MappedStartOrdinal = origin,
                // Old workloads can omit identity when they still address
                // the very same enumeration. Preserve all explicit pins.
                RunOptions = runOptions with { MappedSourceIdentity = bindSource ? source.Identity : null }
            };
        }
        else if (runOptions.MappedStartOrdinal.HasValue)
            return Reject(SearchDisposition.Unsupported, "MappedCursorRequiresMappedSource");
        else if (textCapacity is { } remaining)
        {
            if (runOptions.ScanCount == long.MaxValue) resolvedScanCount = checked((long)remaining);
            else if ((ulong)runOptions.ScanCount > remaining)
                return Reject(SearchDisposition.Unsupported, "SearchRangeExceedsBeta110VisibleSeedSpace");
        }
        string[] fingerprintParts =
        {
            "family-execution-s0", compiled.SemanticFingerprint, compatibility.EvidenceCode,
            canonicalStart, resolvedScanCount.ToString(), runOptions.TargetMatchCount.ToString(),
            runOptions.WorkerCount.ToString(), rewardPolicy.ExactPolicy.ToString()
        };
        if (runOptions.ManualFamilyOrder is { } order)
            fingerprintParts = [..fingerprintParts, "ManualFamilyOrder:" + string.Join('|', order)];
        if (runOptions.MapLossy.Enabled)
            fingerprintParts = [..fingerprintParts, "MapLossy:" + runOptions.MapLossy.Identity];
        if (plan.SourceIdentity.Length > 0) fingerprintParts = [..fingerprintParts, plan.SourceIdentity];
        if (plan.IsMapped)
            fingerprintParts = [..fingerprintParts, plan.MappedStartOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        return SearchPreparationResult.Accepted(plan with
        {
            ResolvedScanCount = resolvedScanCount,
            SnapshotFingerprint = Fingerprint(fingerprintParts)
        });
    }

    private static SearchModel PrepareRewardPools(SearchModel request)
    {
        // Fixed-pool reuse is bounded to solo modern Exact. Party ForPlayer runs
        // per candidate and must not allocate a new preparation on each visit.
        if (!request.Evaluation.RequiresNormalCombatRewardDomain || request.CompiledSearch.Context.Party is not null ||
            request.Authority.PlayersCount != 1 || request.ProfileId is not (RuntimeProfileId.Beta110 or RuntimeProfileId.Beta111) ||
            SearchRuleRemainders.For(request.CompiledSearch).Causes.Length != 0)
            return request;
        string? mode = Environment.GetEnvironmentVariable("RT2_C_PREPARED_REWARD_POOLS")?.Trim().ToLowerInvariant();
        if (mode is not (null or "" or "on" or "off"))
            throw new InvalidOperationException("UnknownPreparedRewardPoolsMode:" + mode);
        var preparation = new CombatRewardPoolPreparation(mode != "off");
        // Preparation is auxiliary. An invalid source stays on the original
        // predictor path with its existing guard order and original exception.
        FamilyAuxiliaryEvidence.Read(nameof(SearchPreparationCompiler), "PrepareRewardPools", () =>
        {
            preparation.Prepare(request.ProfileId, request.Authority.EffectAuthority, request.Authority.WorldAuthority);
            return true;
        }, false, request.SnapshotFingerprint);
        if (preparation.Pools is not { } pools) return request with { RewardPoolPreparation = preparation };
        var owned = request.Authority.WithEffectAuthority(pools.OwnedAuthority);
        return request with
        {
            CompiledSearch = request.CompiledSearch with { Context = request.CompiledSearch.Context with { Authority = owned } },
            RewardPoolPreparation = preparation
        };
    }

    private static SearchPreparationResult Reject(SearchDisposition disposition, string issue) =>
        SearchPreparationResult.Rejected(disposition, issue);

    private static string? ValidateContext(CompiledSearch compiled)
    {
        SearchContext context = compiled.Context;
        RuntimeContextAuthoritySnapshot authority = context.Authority;
        if (authority.ProfileId != context.ProfileId ||
            !string.Equals(authority.GameVersion, context.Detection.NormalizedVersion, StringComparison.Ordinal))
            return "SnapshotProfileMismatch";
        if (!context.CharacterKey.IsValid || context.CharacterKey.Category != BaseGameModelKeys.Categories.Character)
            return "InvalidCharacterKey";
        if (authority.Character.CharacterKey != context.CharacterKey || authority.Ascension != context.Ascension)
            return "SnapshotRequestContextMismatch";
        if (string.IsNullOrWhiteSpace(authority.UnlockSnapshotFingerprint) || string.IsNullOrWhiteSpace(authority.CatalogFingerprint))
            return "SnapshotFingerprintMissing";
        return null;
    }

    internal static CombatRewardRoutePolicyContract BuildCombatRewardRoutePolicy(CompiledSearch compiled) =>
        compiled.ResolvedRouteSemantics.CombatReward.Kind switch
        {
            ResolvedCombatRewardRouteKind.NotApplicable => CombatRewardRoutePolicyContract.None,
            ResolvedCombatRewardRouteKind.PinnedOpeningRoute => new(
                CombatRewardFastRoutePolicy.UnpinnedAssumeUnperturbed,
                CombatRewardExactRoutePolicy.PinnedRealRoute),
            ResolvedCombatRewardRouteKind.NeutralNonPerturbingContinuation => new(
                CombatRewardFastRoutePolicy.UnpinnedAssumeUnperturbed,
                CombatRewardExactRoutePolicy.UnpinnedVerifyNeutralRealRoute),
            ResolvedCombatRewardRouteKind.AnyRealOpeningRoute => new(
                CombatRewardFastRoutePolicy.DeferRealRoutesToExact,
                CombatRewardExactRoutePolicy.UnpinnedVerifyAnyRealRoute),
            _ => CombatRewardRoutePolicyContract.None
        };

    private static CompatibilityDomainMask RequiredCompatibilityDomains(ExactSearchEvaluationProjection evaluation)
    {
        CompatibilityDomainMask domains = CompatibilityDomainMask.None;
        if (evaluation.HasNeowConstraints) domains |= CompatibilityDomainMask.Neow;
        if (evaluation.RequiresRelicSequenceDomain) domains |= CompatibilityDomainMask.RelicSequence;
        if (evaluation.RequiresWorldDomain) domains |= CompatibilityDomainMask.WorldEventAncient;
        if (evaluation.RequiresNormalCombatRewardDomain) domains |= CompatibilityDomainMask.CombatReward;
        return domains;
    }

    private static string Fingerprint(IEnumerable<string> values) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", values)))).ToLowerInvariant();
}
