using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    // The identities that could have been saved before each correction. A
    // history can only come from one of these successive versions.
    private enum ScanRules { Released, TrialCase, CombatPools, AncientPool, CapsuleOpening, CrystalCardRoutes }
    private const ScanRules CurrentRules = ScanRules.CrystalCardRoutes;
    private static readonly ScanRules[] PreviousRules = [ScanRules.CapsuleOpening, ScanRules.AncientPool, ScanRules.CombatPools, ScanRules.TrialCase, ScanRules.Released];
    private sealed record ScanIdentity(string Original, bool RevisesCombatPools, bool RevisesAncientPool, string CapsuleOpening,
        bool RevisesCrystalCards)
    {
        internal bool HasScanRevision => RevisesCombatPools || RevisesAncientPool || CapsuleOpening.Length != 0 || RevisesCrystalCards;
    }

    private static readonly ConditionalWeakTable<SearchModel, Lazy<ScanIdentity>> ModelIdentities = new();
    private static readonly ConditionalWeakTable<SearchModel, string> PreTrialIdentities = new();

    private static Lazy<ScanIdentity> IdentityFor(SearchModel model) => ModelIdentities.GetValue(model, static source =>
        new(() => new(For(source.CompiledSearch, source.CombatRewardRoutePolicy), RevisesCombatPools(source),
            AncientOptionFamilyPlan.CouldPreviouslyRejectIncompleteAncientSet(source), CapsuleContinuationRevision.For(source),
            CrystalSphereSearchSemantics.CouldPreviouslyMissNamedCards(source.CompiledSearch))));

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

    private static string For(PreparedSearch plan, ScanIdentity identity, ScanRules rules)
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
        // Preserve full-search identities and keep lossy frontiers in their own scope.
        return plan.MapLossy.Enabled ? model + ":MapLossy:" + plan.MapLossy.Identity : model;
    }

    internal static bool UsesPreviousScanRules(SearchContinuationSnapshot continuation, PreparedSearch plan)
    {
        var identity = IdentityFor(plan.Model).Value;
        if (!identity.HasScanRevision) return false;
        string fingerprint = continuation.ContinuationFingerprint;
        // The workspace already matched the archived draft and captured
        // environment. A legacy interval can be replayed without its ledger.
        if (fingerprint.Length == 0)
            return MatchesMapScope(continuation.MapSearch, plan.MapLossy);

        return fingerprint != For(plan, identity, CurrentRules) &&
            PreviousRules.Any(rules => fingerprint == For(plan, identity, rules));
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
                ["World"] = RuntimePredictionInputIdentity.AuthorityPayload(
                    context.Authority.WithWorldAuthority(party.World))?["WorldAuthority"]?.DeepClone()
            } : null,
            [nameof(compiled.ResolvedRouteSemantics)] = JsonSerializer.SerializeToNode(compiled.ResolvedRouteSemantics),
            [nameof(compiled.RequiresComplexBonesDeckInteractionEvaluation)] = compiled.RequiresComplexBonesDeckInteractionEvaluation,
            ["Policy"] = JsonSerializer.SerializeToNode(policy)
        };
        var bytes = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(bytes);
        WriteCanonical(writer, payload);
        writer.Flush();
        string identity = "v1:" + Convert.ToHexString(SHA256.HashData(bytes.WrittenSpan));
        return SearchCompiler.UsesRevisedTreasureClaims(context, compiled.NormalizedQuery)
            ? identity + TreasureRelicSearchCondition.ClaimSequenceRevision : identity;
    }

    private static JsonNode? QueryPayload(SearchQuery query, bool includeTrialRevision)
    {
        var node = JsonSerializer.SerializeToNode(query)!;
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

    private static void WriteCanonical(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var item in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(item.Key);
                    WriteCanonical(writer, item.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            case null: writer.WriteNullValue(); break;
            default: node.WriteTo(writer); break;
        }
    }

    internal static bool Matches(SearchContinuationSnapshot continuation, PreparedSearch plan,
        string fingerprint) => continuation.ContinuationFingerprint.Length > 0
            ? continuation.ContinuationFingerprint == fingerprint
            : !IdentityFor(plan.Model).Value.HasScanRevision && LegacyMatches(continuation, plan);

    private static bool LegacyMatches(SearchContinuationSnapshot continuation, PreparedSearch plan) =>
        continuation.SemanticFingerprint == plan.Model.CompiledSearch.SemanticFingerprint &&
        continuation.SnapshotFingerprint == plan.SnapshotFingerprint;

    internal static bool SameSource(SearchContinuationSnapshot first, SearchContinuationSnapshot second) =>
        first.ContinuationFingerprint.Length > 0 && second.ContinuationFingerprint.Length > 0
            ? first.ContinuationFingerprint == second.ContinuationFingerprint
            : !HasScanRevision(first.ContinuationFingerprint) && !HasScanRevision(second.ContinuationFingerprint) &&
                first.SemanticFingerprint == second.SemanticFingerprint && first.SnapshotFingerprint == second.SnapshotFingerprint;

    private static bool HasScanRevision(string fingerprint) =>
        fingerprint.Contains(CombatPoolRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(AncientPoolRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(CapsuleOpeningRevision, StringComparison.Ordinal) ||
        fingerprint.Contains(CrystalCardRevision, StringComparison.Ordinal);
}
