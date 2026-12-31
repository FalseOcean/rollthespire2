using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Shell;

namespace RolltheSpire2.Ui.Workspace;

internal static class SearchResultProjection
{
    // A manual check evaluates the original text directly. Its plan needs a
    // valid enumeration anchor, but the single-seed receipt is keyed by text.
    internal static bool TryManualOrdinal(IRuntimeProfile profile, string seed, out ulong ordinal)
    {
        if (profile.ProfileId == RuntimeProfileId.Beta111 && seed.Length is 13 or 14 &&
            ProfileSeedRules.TryCanonicalize(seed, seed.Length, out string canonical, out _) && canonical == seed)
        {
            ordinal = profile.ComputeRootSeed(seed);
            return true;
        }
        return VisibleSeedCandidateCodec.TryParseOrdinal(profile, seed, out ordinal, out _, out _);
    }

    internal static SearchRunOptions ManualOptions(IRuntimeProfile profile, string seed)
    {
        if (!TryManualOrdinal(profile, seed, out _)) throw new InvalidOperationException("ManualValidationSeedIdentity");
        return new(seed.Length > 12 ? ProfileSeedGenerator.CreateProbeSeed(profile) : seed, 1, 1, 1);
    }

    internal static PersistedSearchResult FromCandidate(SearchCandidate candidate, string queryFingerprint,
        SeedLibraryContext? context, Action<Exception> reportContextFailure)
    {
        var result = FromCandidate(candidate, queryFingerprint);
        result.Context = context;
        if (context is not null && !candidate.IsUnverified)
        {
            try { result.Context = SeedLibraryContextCapture.WithWitness(context, candidate, result.WitnessOpeningRouteId); }
            catch (Exception exception)
            {
                result.ExecutionWarnings = result.ExecutionWarnings.Append(exception.ToString()).ToArray();
                reportContextFailure(exception);
            }
        }
        return result;
    }

    internal static PersistedSearchResult FromCandidate(SearchCandidate candidate, string queryFingerprint)
    {
        var route = SelectedOpening(candidate);
        var reward = candidate.Party is { Transactions.Count: > 0 } ? null : SelectedRewardProof(candidate, route);
        return new()
        {
            Seed = candidate.Seed, CharacterKey = candidate.CharacterKey.Serialized, Ascension = candidate.Ascension,
            QueryFingerprint = queryFingerprint, Party = candidate.Party, IsUnverified = candidate.IsUnverified,
            IsUnfiltered = candidate.IsUnverified && candidate.IsUnfiltered, ValidationDisposition = candidate.ValidationDisposition,
            ReplayEstimate = candidate.Evaluation.ReplayEstimate, ValidationIssue = candidate.ValidationIssue, SupportScope = candidate.SupportScope, MapSearch = candidate.MapSearch,
            ExecutionWarnings = candidate.ExecutionWarnings.ToArray(), WitnessOpeningRouteId = route?.OpeningRouteId ?? "",
            TreasureSources = TreasureSources(candidate, route), MapRouteWitnesses = MapRouteWitnessProjection.FromCandidate(candidate),
            CustomOpening = CustomOpening(candidate), RewardOpenings = ProjectOpenings(candidate, reward), RewardHits = ProjectHits(candidate, reward)
        };
    }

    // Several openings can satisfy one query. Bind the selection, reward
    // allocation and other observations to the same concrete witness.
    internal static SearchMatchWitness? SelectedOpening(SearchCandidate candidate) =>
        candidate.IsUnverified ? null : candidate.Witnesses.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.OpeningRouteId));

    internal static CombatRewardOpeningChoice[]? RewardOpenings(SearchCandidate candidate) =>
        ProjectOpenings(candidate, SelectedRewardProof(candidate, SelectedOpening(candidate)));

    private static CombatRewardOpeningChoice[]? ProjectOpenings(SearchCandidate candidate, SearchMatchEvidence? selected)
    {
        if (candidate.IsUnverified) return null;
        if (candidate.Party is { Transactions.Count: > 0 } party &&
            candidate.MatchEvidence.Any(e => e.ConditionId == "normal-combat-reward"))
            return party.Transactions.Select(t => new CombatRewardOpeningChoice(t.Slot + 1, t.Option.Serialized,
                t.AcquisitionOrder?.Select(key => key.Serialized).ToArray() ?? [])).ToArray();

        if (selected is not { RelatedKey: { IsValid: true } relic } proof) return null;
        return [new(null, relic.Serialized, relic == BaseGameModelKeys.Relics.NeowsBones
            ? proof.AcquisitionOrder?.Select(key => key.Serialized).ToArray() ?? [] : [])];
    }

    private static SearchMatchEvidence? SelectedRewardProof(SearchCandidate candidate, SearchMatchWitness? route)
    {
        if (route is null || !route.MatchedConditions.Contains("normal-combat-reward")) return null;
        return candidate.MatchEvidence.FirstOrDefault(e => e.Code == "NormalCombatRewardRouteMatched" &&
            e.RouteId == route.OpeningRouteId && e.AcquisitionOrder is { } order && order.SequenceEqual(route.AcquisitionOrder));
    }

    private static CombatRewardHit[]? ProjectHits(SearchCandidate candidate, SearchMatchEvidence? selected)
    {
        if (candidate.IsUnverified) return null;
        CombatRewardHit[]? result = null;
        foreach (var proof in candidate.MatchEvidence)
        {
            if (proof.RewardHits is not { Length: > 0 } hits) continue;
            if (proof.Code != "CustomRun.CombatRewardMatched")
            {
                if (candidate.Party is not { Transactions.Count: > 0 } party)
                    return selected?.RewardHits is { } solo && solo.All(hit => hit.Player == 0) ? solo : null;
                // A party transaction stores the continuation without the
                // choice prefix. Match the seat, option and complete route.
                if (proof.RouteId is not { } route || !route.StartsWith("choice.", StringComparison.Ordinal)) continue;
                int split = route.IndexOf('.', "choice.".Length);
                var player = hits[0].Player;
                if (proof.Code != $"P{player}.NormalCombatRewardRouteMatched" || hits.Any(hit => hit.Player != player)) continue;
                var pick = party.Transactions.FirstOrDefault(t => t.Slot + 1 == player);
                if (pick is null || pick.Option != proof.RelatedKey || pick.OpeningRouteId.Length == 0 ||
                    split < 0 || !route.AsSpan(split + 1).SequenceEqual(pick.OpeningRouteId) ||
                    pick.AcquisitionOrder is { } order && proof.AcquisitionOrder?.SequenceEqual(order) != true) continue;
            }
            result = result is null ? hits : [.. result, .. hits];
        }
        return result;
    }

    internal static CustomOpeningAward[]? CustomOpening(SearchCandidate candidate)
    {
        if (candidate.ValidationDisposition != SearchDisposition.Match) return null;
        var groups = candidate.MatchEvidence.Where(e => e.Code == "CustomRun.OpeningGroup" &&
            e.Ordinal > 0 && e.OutcomeId != null && e.AcquisitionOrder is { Count: > 0 }).Select(e =>
            new CustomOpeningAward(e.Ordinal!.Value, e.OutcomeId!, e.AcquisitionOrder!.Select(key => key.Entry).ToArray(),
                e.OutcomeId is "DRAFT" or "SEALED_DECK" ? e.OrderedOptionKeys?.Select(key => key.Entry).ToArray() : null)).ToArray();
        return groups.Length == 0 ? null : groups;
    }

    internal static IReadOnlyList<PersistedTreasureSource> TreasureSources(SearchCandidate candidate) =>
        TreasureSources(candidate, SelectedOpening(candidate));

    private static IReadOnlyList<PersistedTreasureSource> TreasureSources(SearchCandidate candidate, SearchMatchWitness? opening)
    {
        if (candidate.ValidationDisposition != SearchDisposition.Match) return [];
        var witness = opening ?? candidate.PrimaryWitness;
        if (witness is null) return [];
        var sources = new List<PersistedTreasureSource>();
        foreach (var evidence in candidate.MatchEvidence)
        {
            bool early = evidence.Code == "TreasureRelicObtainedAtOpening";
            if (!early && evidence.Code != "TreasureRelicAtEncounter") continue;
            int slot = evidence.ConditionId switch { "TreasureRelics.Slot1" => 1, "TreasureRelics.Slot2" => 2, _ => 0 };
            if (slot == 0 || evidence.RelatedKey is not { IsValid: true } relic ||
                relic.Category != BaseGameModelKeys.Categories.Relic ||
                !witness.MatchedConditions.Contains(evidence.ConditionId!, StringComparer.Ordinal) ||
                (string.IsNullOrEmpty(evidence.RouteId)
                    ? !string.IsNullOrEmpty(evidence.OutcomeId)
                    : evidence.RouteId != witness.OpeningRouteId || (evidence.OutcomeId ?? "") != witness.OutcomeId) ||
                (early ? evidence.Ordinal is not null : evidence.Ordinal is not (>= 1 and <= 2))) continue;
            sources.Add(new(relic.Serialized, slot, evidence.Ordinal, early));
        }
        // Conflicting receipts are not a source for one selected target slot.
        return sources.Distinct().GroupBy(source => source.TargetSlot).Where(group => group.Count() == 1)
            .Select(group => group.Single()).OrderBy(source => source.TargetSlot).ToArray();
    }

    // History stores editable intent (V5) separately from per-seat unlocks.
    // The original row is the first source of those observations. A missing
    // row context may fall back only to the same history's own capture.
    internal static WorkbenchSearchDraft? BindSavedValidationDraft(QueryHistoryEntry history, PersistedSearchResult result)
    {
        var draft = history.Draft;
        var context = result.Context ?? history.Context;
        if (draft is null || context is null || context.Mode != draft.Mode || context.Ascension != draft.Ascension ||
            QueryHistoryIdentity.Key(draft) != history.QueryKey ||
            (draft.Players.Count == 0 ? context.Players.Count != 1 || context.Players[0].Character != draft.Character :
                context.Players.Count != draft.Players.Count || draft.Players.Where((player, slot) =>
                    player.Slot != slot || context.Players[slot].Slot != slot || context.Players[slot].Character != player.Character ||
                    context.Players[slot].Unlocks is null || string.IsNullOrWhiteSpace(context.Players[slot].UnlockSource)).Any()))
            return null;
        if (draft.Players.Count > 0 &&
            (context.SearchEnvironment is { } environment && environment != draft.Environment ||
             result.SourceAssociation is { } origin && (origin.SearchRecordId.Length > 0 && origin.SearchRecordId != history.Id ||
                 origin.QueryKey.Length > 0 && origin.QueryKey != history.QueryKey ||
                 origin.EnvironmentFingerprint.Length > 0 && origin.EnvironmentFingerprint != history.EnvironmentFingerprint)))
            return null;
        var bound = draft with
        {
            Version = draft.Players.Count > 0 ? 4 : 3,
            GameVersion = context.GameVersion, Profile = context.Profile,
            Players = draft.Players.Select(player => player with
                { Unlocks = LobbyUnlockReadout.Copy(context.Players[player.Slot].Unlocks),
                    UnlockSource = context.Players[player.Slot].UnlockSource }).ToArray()
        };
        return bound.Players.Count == 0 || QueryHistoryIdentity.Key(bound) == history.QueryKey ? bound : null;
    }

    internal static PreparedSearch RebuildSavedValidationPlan(ModRuntimeSnapshot runtime,
        QueryHistoryEntry history, PersistedSearchResult result)
    {
        if (history.Draft is null || (result.Context ?? history.Context) is null)
            throw new InvalidOperationException("ManualValidationOriginalContextUnavailable");
        var bound = BindSavedValidationDraft(history, result);
        if (bound is null || bound.Profile != runtime.Profile.ProfileId || bound.GameVersion != runtime.Detection.NormalizedVersion)
            throw new InvalidOperationException("ManualValidationOriginalContextMismatch");
        // Solo compilation captures local authority. The semantic fingerprint
        // must prove that it still equals the original saved authority.
        var compiled = bound.Compile(runtime, out _);
        if (!SearchWorkspace.ProvesManualValidationSource(history, result, compiled))
            throw new InvalidOperationException("ManualValidationOriginalAuthorityMismatch");
        var execution = SearchPreparationCompiler.Compile(compiled, ManualOptions(runtime.Profile, result.Seed));
        return execution.Success && execution.Plan is { } plan ? plan : throw new InvalidOperationException(execution.Issue);
    }
}
