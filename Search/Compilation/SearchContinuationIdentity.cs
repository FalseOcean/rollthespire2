using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Compilation;

// Request/model inputs are stable across scan windows and recapture. The
// execution SnapshotFingerprint remains the identity of each actual attempt.
internal static class SearchContinuationIdentity
{
    private const string CombatPoolRevision = ":CombatRewardOrderedPools.v1";
    private const string AncientPoolRevision = ":AncientOptionCompleteSharedPool.v1";
    private const string CapsuleOpeningRevision = ":ModernCapsuleOpening.v1:";
    private const string CrystalCardRevision = ":CrystalNamedCardRoutes.v1";
    private const string RewardOpeningTransformRevision = ":DarvRewardOpening.v1";
    private const string FixedCompanionRevision = ":FixedBonesContinuation.v1";
    private const string OpeningFactsRevision = ":OpeningObservations.v1";

    // The identities that could have been saved before each correction. A
    // history can only come from one of these successive versions.
    private enum ScanRules { Released, TrialCase, CombatPools, AncientPool, CapsuleOpening, CrystalCardRoutes, RewardOpeningTransform, FixedCompanion, OpeningFacts }
    private const ScanRules CurrentRules = ScanRules.OpeningFacts;
    private static readonly ScanRules[] PreviousRules = [ScanRules.FixedCompanion, ScanRules.RewardOpeningTransform, ScanRules.CrystalCardRoutes, ScanRules.CapsuleOpening, ScanRules.AncientPool, ScanRules.CombatPools, ScanRules.TrialCase, ScanRules.Released];
    private sealed record ScanIdentity(string Original, bool RevisesCombatPools, bool RevisesAncientPool, string CapsuleOpening,
        bool RevisesCrystalCards, bool RevisesRewardOpeningTransform, bool RevisesFixedCompanion, bool RevisesOpeningFacts)
    {
        internal bool HasScanRevision => RevisesCombatPools || RevisesAncientPool || CapsuleOpening.Length != 0 ||
            RevisesCrystalCards || RevisesRewardOpeningTransform || RevisesFixedCompanion || RevisesOpeningFacts;
    }

    private static readonly ConditionalWeakTable<SearchModel, Lazy<ScanIdentity>> ModelIdentities = new();
    private static readonly ConditionalWeakTable<SearchModel, string> PreTrialIdentities = new();

    private static Lazy<ScanIdentity> IdentityFor(SearchModel model) => ModelIdentities.GetValue(model, static source =>
        new(() => new(For(source.CompiledSearch, source.CombatRewardRoutePolicy), RevisesCombatPools(source),
            AncientOptionFamilyPlan.CouldPreviouslyRejectIncompleteAncientSet(source), CapsuleContinuationRevision.For(source),
            CrystalSphereSearchSemantics.CouldPreviouslyMissNamedCards(source.CompiledSearch),
            // Party T did not exist in older scans. A replaced Neow does not
            // choose one of the ordinary reward openings either.
            source.Authority.PlayersCount == 1 && source.CompiledSearch.NormalizedQuery.CustomRun?.Modifiers.Length is not > 0 &&
                TransformationAggregateCondition.UsesRewardOpening(source),
            TransformationAggregateCondition.PreviousFixedCompanionIssue(source.CompiledSearch.NormalizedQuery) is not null,
            RevisesOpeningFacts(source.CompiledSearch))));

    private static bool RevisesOpeningFacts(CompiledSearch compiled)
    {
        var query = compiled.NormalizedQuery;
        if (compiled.Context.Party is { } party)
        {
            if (PartyNeowQuery.HasTransactions(query) && party.World.Beta109Generation is not { HasExactPartyRelicBags: true })
                return true;
            return compiled.PlayerSearches.Take(party.Players.Count).Any(RevisesOpeningFacts);
        }
        var owner = compiled.Context.Authority;
        if (owner.PlayersCount > 1 && (query.OpeningRoute is not null || query.HasCombatRewardConstraints) &&
            (!query.LegacyNeow.NeowRelics.IsEmpty || query.NeowOfferWhitelist is not null)) return true;
        if (owner.EffectAuthority is not { } effects) return false;
        bool bones = query.OpeningRoute?.RouteRelicKey == BaseGameModelKeys.Relics.NeowsBones;
        if (bones && (effects.BranchBudget < 2 || !effects.HasExactRelicBagSourcePools &&
            query.OpeningRouteRelicRequirement?.RequiredRelicKeys.Count == 1) &&
            (owner.PlayersCount > 1 || query.TransformationAggregate is { IsBones: true })) return true;
        if (effects.HasExactPotions && effects.HasExactCharacterRewardPool) return false;
        bool CanTake(ModelKey key) => query.OpeningRoute?.RouteRelicKey == key ||
            bones && (query.OpeningRouteRelicRequirement?.RequiredRelicKeys is not { Count: 2 } pair || pair.Contains(key));
        bool coffer = CanTake(BaseGameModelKeys.Relics.LostCoffer);
        bool tablet = CanTake(BaseGameModelKeys.Relics.HeftyTablet);
        return query.StructuredOpeningEffects.Any(c => c.SourceRelicKey == BaseGameModelKeys.Relics.LostCoffer ||
                   c.SourceRelicKey == BaseGameModelKeys.Relics.HeftyTablet && (!effects.HasExactCharacterRewardPool || coffer)) ||
            query.HasCombatRewardConstraints && (coffer || tablet && !effects.HasExactCharacterRewardPool);
    }

    private static bool RevisesCombatPools(SearchModel model) => model.CompiledSearch.Context.Party is { } party
        ? model.CompiledSearch.PlayerSearches.Take(party.Players.Count).Where(child => child.NormalizedQuery.HasCombatRewardConstraints &&
            CombatRewardReplay.HasIncompletePoolCapture(child.Context.Authority.EffectAuthority))
            .Any(child => CombatRewardReplay.CouldPreviouslyFilterWithIncompletePools(SearchPreparationCompiler.ForPlayer(model, child)))
        : CombatRewardReplay.CouldPreviouslyFilterWithIncompletePools(model);

    // The captured authority is immutable. Build the model identity alongside
    // allocation, then use the same validated value (or failure) in recovery.
    internal static void BeginPreparation(PreparedSearch plan)
    {
        var identity = IdentityFor(plan.Model);
        if (identity.IsValueCreated) return;
        _ = Task.Run(() =>
        {
            try { _ = identity.Value; }
            catch (Exception error) { Bootstrap.RuntimeLog.WarnException("continuationIdentityPreparationFailed=true", error); }
        });
    }

    internal static string For(PreparedSearch plan) => For(plan, IdentityFor(plan.Model).Value, CurrentRules);

    // Repricing can change the default enumeration. A failed candidate or
    // unreceived delivery still needs its own decoder. Use today's profile
    // cursor for that source, never the old scan extent or target progress.
    internal static PreparedSearch ForOutstandingWork(PreparedSearch plan, IEnumerable<SearchContinuationSnapshot> history)
    {
        var options = plan.RunOptions;
        if (!options.AllowMappedCandidates || options.SkipExactValidation || options.MappedStartOrdinal.HasValue)
            return plan;
        foreach (var saved in history)
        {
            if (saved.UnreceivedOrdinals is not { Count: > 0 } &&
                !saved.PendingCandidates.Any(p => p.Stage != "ManualCandidateCheck")) continue;
            if (Matches(saved, plan, For(plan))) return plan;
            foreach (var source in SearchCandidateSource.Options(plan.Model))
            {
                if (source == SearchCandidateSource.Direct && options.SeedRange != SearchSeedRange.Extended) continue;
                var candidate = plan with { CandidateSource = source };
                if (candidate.SourceIdentity != (saved.CandidateSourceIdentity ?? "") ||
                    !Matches(saved, candidate, For(candidate))) continue;
                bool mapped = source != SearchCandidateSource.Text;
                var restored = SearchPreparationCompiler.Compile(plan.Model.CompiledSearch, options with
                {
                    AllowMappedCandidates = mapped,
                    MappedSourceIdentity = mapped ? source.Identity : null
                });
                if (restored.Plan is { } selected && Matches(saved, selected, For(selected))) return selected;
            }
        }
        return plan;
    }

    // A manual check never enumerates the saved stream. Verify its original
    // fingerprint without applying today's automatic source selection.
    internal static string ForRecordedCheck(PreparedSearch plan, SearchContinuationSnapshot scan) =>
        For(plan with { RunOptions = plan.RunOptions with { MapLossy = scan.MapSearch?.RequestedOptions } },
            IdentityFor(plan.Model).Value, CurrentRules, scan.CandidateSourceIdentity ?? "");

    private static string For(PreparedSearch plan, ScanIdentity identity, ScanRules rules, string? recordedSource = null)
    {
        string model = identity.Original;
        if (rules == ScanRules.Released && plan.Model.CompiledSearch.NormalizedQuery.TransformationAggregate?.NeedsTrialCaseRevision == true)
            model = PreTrialIdentities.GetValue(plan.Model, static source =>
                For(source.CompiledSearch, source.CombatRewardRoutePolicy, includeTrialRevision: false));
        if (rules >= ScanRules.CombatPools && identity.RevisesCombatPools)
            model += CombatPoolRevision;
        if (rules >= ScanRules.AncientPool && identity.RevisesAncientPool)
            model += AncientPoolRevision;
        if (rules >= ScanRules.CapsuleOpening && identity.CapsuleOpening.Length != 0)
            model += CapsuleOpeningRevision + identity.CapsuleOpening;
        if (rules >= ScanRules.CrystalCardRoutes && identity.RevisesCrystalCards)
            model += CrystalCardRevision;
        if (rules >= ScanRules.RewardOpeningTransform && identity.RevisesRewardOpeningTransform)
            model += RewardOpeningTransformRevision;
        if (rules >= ScanRules.FixedCompanion && identity.RevisesFixedCompanion)
            model += FixedCompanionRevision;
        if (rules >= ScanRules.OpeningFacts && identity.RevisesOpeningFacts)
            model += OpeningFactsRevision;
        string source = recordedSource ?? plan.SourceIdentity;
        if (source.Length > 0) model += ":Source:" + source;
        // Preserve full-search identities and keep lossy frontiers in their own scope.
        return plan.MapLossy.Enabled ? model + ":MapLossy:" + plan.MapLossy.Identity : model;
    }

    internal static bool UsesPreviousScanRules(SearchContinuationSnapshot continuation, PreparedSearch plan)
    {
        var identity = IdentityFor(plan.Model).Value;
        string fingerprint = continuation.ContinuationFingerprint;
        // The workspace already matched the archived draft and captured
        // environment. A legacy interval can be replayed without its ledger.
        if (fingerprint.Length == 0)
            return identity.HasScanRevision && MatchesMapScope(continuation.MapSearch, plan.MapLossy);
        if (fingerprint == For(plan, identity, CurrentRules)) return false;
        if (identity.HasScanRevision && PreviousRules.Any(rules => fingerprint == For(plan, identity, rules))) return true;
        if (SearchCompiler.BeforeOpeningBinding(plan.Model.CompiledSearch) is not { } previous) return false;
        var unbound = identity with { Original = For(previous), RevisesFixedCompanion = false };
        return PreviousRules.Any(rules => fingerprint == For(plan, unbound, rules));
    }

    // A ledger is transferable only across this correction with all other
    // inputs and scan rules identical. Earlier revisions can supply a range
    // for re-evaluation, but cannot certify delivery or failure ownership.
    internal static bool MatchesBeforeFixedCompanion(SearchContinuationSnapshot continuation, PreparedSearch plan)
    {
        var identity = IdentityFor(plan.Model).Value;
        return identity.RevisesFixedCompanion && !identity.RevisesOpeningFacts &&
            continuation.ContinuationFingerprint == For(plan, identity, ScanRules.RewardOpeningTransform);
    }

    internal static bool MatchesMapScope(MapSearchProvenance? scan, MapLossyOptions requested) =>
        (scan?.RequestedOptions ?? MapLossyOptions.Default).Identity == requested.Identity &&
        (scan is not { Applied: true } || scan.Strategy == MapLossyOptions.CurrentStrategy);

    internal static string For(CompiledSearch compiled) =>
        For(compiled, SearchPreparationCompiler.BuildCombatRewardRoutePolicy(compiled));

    internal static string For(CompiledSearch compiled, CombatRewardRoutePolicyContract policy) =>
        For(compiled, policy, includeTrialRevision: true);

    private static string For(CompiledSearch compiled, CombatRewardRoutePolicyContract policy, bool includeTrialRevision)
    {
        var context = compiled.Context;
        bool customRun = compiled.NormalizedQuery.CustomRun != null;
        var payload = new JsonObject
        {
            ["Query"] = QueryPayload(compiled.NormalizedQuery, includeTrialRevision),
            [nameof(context.ProfileId)] = JsonSerializer.SerializeToNode(context.ProfileId),
            [nameof(context.CharacterKey)] = JsonSerializer.SerializeToNode(context.CharacterKey),
            [nameof(context.Ascension)] = context.Ascension,
            ["Authority"] = RuntimePredictionInputIdentity.AuthorityPayload(context.Authority, customRun),
            [nameof(context.EvaluationAssumptions)] = JsonSerializer.SerializeToNode(context.EvaluationAssumptions),
            ["Party"] = context.Party is { } party ? new JsonObject
            {
                ["Players"] = new JsonArray(party.Players.Select(p => RuntimePredictionInputIdentity.AuthorityPayload(p, customRun)).ToArray()),
                [nameof(party.UnlockProvenance)] = JsonSerializer.SerializeToNode(party.UnlockProvenance),
                [nameof(party.UnlockSources)] = JsonSerializer.SerializeToNode(party.UnlockSources),
                ["World"] = RuntimePredictionInputIdentity.WorldPayload(party.World)
            } : null,
            [nameof(compiled.ResolvedRouteSemantics)] = JsonSerializer.SerializeToNode(compiled.ResolvedRouteSemantics),
            [nameof(compiled.RequiresComplexBonesDeckInteractionEvaluation)] = compiled.RequiresComplexBonesDeckInteractionEvaluation,
            ["Policy"] = JsonSerializer.SerializeToNode(policy)
        };
        if (compiled.NormalizedQuery.MerchantPotionConditions is not null)
            payload["MerchantPotionStock"] = MerchantPotionQueryEvaluator.StockFingerprint(context.Authority);
        foreach (var player in compiled.PlayerSearches.Where(p => p.NormalizedQuery.MerchantPotionConditions is not null))
            payload["MerchantPotionStock:" + player.Context.Authority.PlayerSlotIndex] =
                MerchantPotionQueryEvaluator.StockFingerprint(player.Context.Authority);
        using var bytes = new HashBuffer();
        using var writer = new Utf8JsonWriter(bytes);
        RuntimePredictionInputIdentity.WriteCanonical(writer, payload);
        writer.Flush();
        string identity = "v1:" + bytes.Finish();
        return SearchCompiler.UsesRevisedTreasureClaims(context, compiled.NormalizedQuery)
            ? identity + TreasureRelicSearchCondition.ClaimSequenceRevision : identity;
    }

    // Utf8JsonWriter hands over completed chunks on rotation and Flush. Only
    // the SHA-256 digest survives the call, even for multi-seat and scenario inputs.
    private sealed class HashBuffer : IBufferWriter<byte>, IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private byte[] _buffer = new byte[16 * 1024];

        public void Advance(int count) => _hash.AppendData(_buffer.AsSpan(0, count));
        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            if (_buffer.Length < sizeHint) _buffer = new byte[sizeHint];
            return _buffer;
        }
        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
        internal string Finish() => Convert.ToHexString(_hash.GetHashAndReset());
        public void Dispose() => _hash.Dispose();
    }

    // Scenario authorities and seat conditions are written below with their
    // historical projection. Avoid serializing the full captures to discard them.
    private static readonly JsonSerializerOptions QueryOptions = CreateQueryOptions();

    private static JsonSerializerOptions CreateQueryOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            string? rewritten = type.Type == typeof(MorphicGroveScenario) ? nameof(MorphicGroveScenario.Authority) :
                type.Type == typeof(PlayerOfferQuery) ? nameof(PlayerOfferQuery.Conditions) : null;
            if (rewritten is not null) type.Properties.Single(p => p.Name == rewritten).Get = null;
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }

    private static JsonNode? QueryPayload(SearchQuery query, bool includeTrialRevision)
    {
        var node = JsonSerializer.SerializeToNode(query, QueryOptions)!;
        // This field was added after v1 resume identities shipped. Its absent
        // historical value is an empty condition list; retain every authored row.
        if (query.MerchantRelicConditions.Count == 0) node.AsObject().Remove(nameof(SearchQuery.MerchantRelicConditions));
        if (query.EncounterQueues.Count == 0) node.AsObject().Remove(nameof(SearchQuery.EncounterQueues));
        for (int i = 0; i < query.EventResultConditions.Count; i++)
            if (query.EventResultConditions[i].MorphicGroveScenario is { } scenario)
                node["EventResultConditions"]![i]!["MorphicGroveScenario"]!["Authority"] =
                    RuntimePredictionInputIdentity.AuthorityPayload(scenario.Authority);
        if (query.TransformationAggregate is { } aggregate)
        {
            var transform = node[nameof(SearchQuery.TransformationAggregate)]!.AsObject();
            transform.Remove(nameof(TransformationAggregateCondition.UsesAncient));
            transform.Remove(nameof(TransformationAggregateCondition.UsesExtendedRequirements));
            transform.Remove(nameof(TransformationAggregateCondition.AncientOpportunityCount));
            // The old material-count gate could skip seeds that match the same
            // saved request under its declared roll count. Rescan those windows.
            if (aggregate.UsesAncient)
                transform["AncientRollPremiseRevision"] = TransformationAggregateCondition.AncientRollPremiseRevision;
            if (aggregate.UsesAuthoredPickupRolls(query.OpeningRoute is not null))
                transform["AuthoredPickupRollRevision"] = TransformationAggregateCondition.AuthoredPickupRollRevision;
            if (includeTrialRevision && aggregate.NeedsTrialCaseRevision)
                transform["IndependentTrialCaseRevision"] = TransformationAggregateCondition.IndependentTrialCaseRevision;
            if (!aggregate.UsesExtendedRequirements)
            {
                // Preserve the v1 identity of aggregate searches saved before source scopes.
                transform.Remove(nameof(TransformationAggregateCondition.AncientSource));
                transform.Remove(nameof(TransformationAggregateCondition.AncientAct));
                transform.Remove(nameof(TransformationAggregateCondition.PandoraCountOverride));
                transform.Remove(nameof(TransformationAggregateCondition.PandoraAutomaticCount));
                transform.Remove(nameof(TransformationAggregateCondition.ResultRequirements));
            }
            if (aggregate.EventScenario is { } eventScenario)
                transform[nameof(TransformationAggregateCondition.EventScenario)]!["Authority"] =
                    RuntimePredictionInputIdentity.AuthorityPayload(eventScenario.Authority);
        }
        for (int i = 0; i < query.Players.Count; i++)
            node["Players"]![i]!["Conditions"] = QueryPayload(query.Players[i].Conditions, includeTrialRevision);
        return node;
    }

    internal static bool Matches(SearchContinuationSnapshot continuation, PreparedSearch plan,
        string fingerprint) => continuation.ContinuationFingerprint.Length > 0
            ? (continuation.CandidateSourceIdentity ?? "") == plan.SourceIdentity && continuation.ContinuationFingerprint == fingerprint
            : plan.SourceIdentity.Length == 0 && !IdentityFor(plan.Model).Value.HasScanRevision && LegacyMatches(continuation, plan);

    private static bool LegacyMatches(SearchContinuationSnapshot continuation, PreparedSearch plan) =>
        continuation.SemanticFingerprint == plan.Model.CompiledSearch.SemanticFingerprint &&
        continuation.SnapshotFingerprint == plan.SnapshotFingerprint;

    internal static bool MatchesPending(SearchPendingCandidate pending, SearchContinuationSnapshot source, string fingerprint) =>
        pending.ContinuationFingerprint.Length > 0 ? pending.ContinuationFingerprint == fingerprint :
            pending.QueryFingerprint == source.SemanticFingerprint && pending.SnapshotFingerprint == source.SnapshotFingerprint;

    internal static bool SameSource(SearchContinuationSnapshot first, SearchContinuationSnapshot second) =>
        first.ContinuationFingerprint.Length > 0 && second.ContinuationFingerprint.Length > 0
            ? first.ContinuationFingerprint == second.ContinuationFingerprint
            : string.IsNullOrEmpty(first.CandidateSourceIdentity) && string.IsNullOrEmpty(second.CandidateSourceIdentity) &&
                !HasScanRevision(first.ContinuationFingerprint) && !HasScanRevision(second.ContinuationFingerprint) &&
                first.SemanticFingerprint == second.SemanticFingerprint && first.SnapshotFingerprint == second.SnapshotFingerprint;

    private static bool HasScanRevision(string fingerprint) =>
        fingerprint.Contains(CombatPoolRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(AncientPoolRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(CapsuleOpeningRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(CrystalCardRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(RewardOpeningTransformRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(FixedCompanionRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(OpeningFactsRevision, StringComparison.Ordinal);
}
