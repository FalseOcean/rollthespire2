using System.Security.Cryptography;
using System.Text;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Beta109;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Rewards;

/// <summary>
/// Pure copied-data projection of consecutive default Monster rewards from
/// one completed Neow/Bones OpeningRewardContinuation. The first battle is tied
/// to the selected opening route. Battles two and three remain a consecutive
/// no-intervening-consumer baseline.
/// </summary>
public static class NormalCombatRewardSequencePredictor
{
    private const int CardsPerBattle = CombatRewardRelicRules.DefaultCardOptionCount;
    private const string Beta109RewardAuditSha256 =
        "9e3dc19016f535609a5a751e9983523df9b262c1666a6b405ee4779cdcd906a4";
    private const string Beta110RewardAuditSha256 =
        "cb4a2009cc5cffd4383e65aa82104d2f39a1c9532d844c6861a77b53c75088f4";
    private const string Beta111CompatibilityAuditSha256 =
        "ca7cecb2a9900f8d621d34a29f90cf6b0167b684fa2e22674d2d472893ae5523";

    private static readonly IReadOnlyList<NormalCombatRewardConditionalAssumption> DefaultConditionalAssumptions =
        Array.AsReadOnly(new[]
        {
            NormalCombatRewardConditionalAssumption.NonTutorialMonsterPipeline,
            NormalCombatRewardConditionalAssumption.RewardHooksNoOp,
            NormalCombatRewardConditionalAssumption.ForcePotionRewardFalse,
            NormalCombatRewardConditionalAssumption.PositiveGoldProportionAndDefaultGoldRewardPresent,
            NormalCombatRewardConditionalAssumption.NoInterveningRewardsConsumersOrHookStateChanges,
            NormalCombatRewardConditionalAssumption.OpeningRouteContinuationApplied,
            NormalCombatRewardConditionalAssumption.FullKillGoldProportionOne,
            NormalCombatRewardConditionalAssumption.DefaultMonsterGoldRangeNoEncounterOverride
        });

    private sealed record FixedGoldImpact(
        RewardImpactSourceKey Source,
        int Amount);

    private sealed record EveryOtherPowerCardImpact(
        RewardImpactSourceKey Source,
        int Amount,
        bool RequiresIsFromCombat);

    private sealed record LimitedCardRewardUpgradeImpact(
        RewardImpactSourceKey Source,
        int MaxUses);

    private readonly record struct CardRarityRollOutcome(
        EffectCardRarity Rarity,
        float OffsetBefore,
        float RareThreshold,
        float UncommonThreshold,
        float OffsetAfter);

    private readonly record struct ContinuationSelection(
        OpeningRewardContinuation[] Selected,
        int RealRouteCount,
        int IgnoredPerturbingRouteCount,
        int IgnoredUnknownRouteCount);

    private sealed class RouteRewardImpactState
    {
        public int LastingCandyCounter { get; set; }

        public HashSet<RewardImpactSourceKey> UsedFirstCardRewardEnchantSources { get; } = new();

        public Dictionary<RewardImpactSourceKey, int> CardRewardUpgradeUses { get; } = new();

        public int GetUpgradeUses(RewardImpactSourceKey source) =>
            CardRewardUpgradeUses.TryGetValue(source, out int uses) ? uses : 0;

        public void IncrementUpgradeUses(RewardImpactSourceKey source, int limit) =>
            CardRewardUpgradeUses[source] = CardRewardRelicRules.SilverCrucibleUsesAfterModification(GetUpgradeUses(source), limit);
    }

    private sealed record RouteRewardImpactPlan(
        IReadOnlyList<RewardImpactSourceKey> Sources,
        bool ForcePotionReward,
        IReadOnlyList<bool> AdditionalCardRewardIsFromCombat,
        IReadOnlyDictionary<EffectCardType, IReadOnlyList<RewardImpactSourceKey>> ForcedUpgradeSourcesByType,
        IReadOnlyList<FixedGoldImpact> FixedGoldImpacts,
        IReadOnlyList<EveryOtherPowerCardImpact> EveryOtherPowerCardImpacts,
        IReadOnlyList<RewardImpactSourceKey> FirstCardRewardGlamSources,
        IReadOnlyList<LimitedCardRewardUpgradeImpact> LimitedCardRewardUpgradeImpacts,
        string Fingerprint)
    {
        public bool HasAnyImpact => Sources.Count > 0;
        public int AdditionalCardRewardCount => AdditionalCardRewardIsFromCombat.Count;

        public IReadOnlyList<RewardImpactSourceKey> ForcedUpgradeSources(EffectCardType cardType) =>
            ForcedUpgradeSourcesByType.TryGetValue(cardType, out IReadOnlyList<RewardImpactSourceKey>? sources)
                ? sources
                : Array.Empty<RewardImpactSourceKey>();

        public RouteRewardImpactState CreateState() => new();
    }

    public static NormalCombatRewardSequencePredictionResult Predict(
        IRuntimeProfile profile,
        string canonicalSeed,
        int playerSlotIndex,
        int ascension,
        IReadOnlyList<NeowChoiceResult> neowChoices,
        NeowEffectAuthoritySnapshot? effectAuthority,
        WorldAuthoritySnapshot? worldAuthority) =>
        Predict(profile, canonicalSeed, playerSlotIndex, ascension, neowChoices, effectAuthority, worldAuthority,
            NormalCombatRewardProjectionRequest.RichAnalysis);

    public static NormalCombatRewardSequencePredictionResult Predict(
        IRuntimeProfile profile,
        string canonicalSeed,
        int playerSlotIndex,
        int ascension,
        IReadOnlyList<NeowChoiceResult> neowChoices,
        NeowEffectAuthoritySnapshot? effectAuthority,
        WorldAuthoritySnapshot? worldAuthority,
        NormalCombatRewardProjectionRequest projectionRequest) =>
        PredictCore(
            profile,
            profile.ComputeRootSeed(canonicalSeed),
            canonicalSeed,
            playerSlotIndex,
            ascension,
            neowChoices,
            effectAuthority,
            worldAuthority,
            projectionRequest);

    internal static NormalCombatRewardSequencePredictionResult PredictFromRootHash(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        int playerSlotIndex,
        int ascension,
        IReadOnlyList<NeowChoiceResult> neowChoices,
        NeowEffectAuthoritySnapshot? effectAuthority,
        WorldAuthoritySnapshot? worldAuthority) =>
        PredictFromRootHash(
            profile, rootHash, seedIdentity, playerSlotIndex, ascension, neowChoices,
            effectAuthority, worldAuthority, NormalCombatRewardProjectionRequest.RichAnalysis);

    internal static NormalCombatRewardSequencePredictionResult PredictFromRootHash(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        int playerSlotIndex,
        int ascension,
        IReadOnlyList<NeowChoiceResult> neowChoices,
        NeowEffectAuthoritySnapshot? effectAuthority,
        WorldAuthoritySnapshot? worldAuthority,
        NormalCombatRewardProjectionRequest projectionRequest,
        CombatRewardPoolPreparation? poolPreparation = null) =>
        PredictCore(
            profile,
            rootHash,
            seedIdentity,
            playerSlotIndex,
            ascension,
            neowChoices,
            effectAuthority,
            worldAuthority,
            projectionRequest,
            poolPreparation);

    private static NormalCombatRewardSequencePredictionResult PredictCore(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        int playerSlotIndex,
        int ascension,
        IReadOnlyList<NeowChoiceResult> neowChoices,
        NeowEffectAuthoritySnapshot? effectAuthority,
        WorldAuthoritySnapshot? worldAuthority,
        NormalCombatRewardProjectionRequest projectionRequest,
        CombatRewardPoolPreparation? poolPreparation = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(neowChoices);
        poolPreparation?.ObservePrediction();
        string fingerprint = effectAuthority?.SnapshotFingerprint ?? string.Empty;
        if (!profile.SupportsSeedRng)
        {
            return NormalCombatRewardSequencePredictionResult.Unsupported(
                profile.ProfileId,
                "RewardProfileSeedRngUnsupported",
                fingerprint);
        }
        if (effectAuthority is null)
        {
            return NormalCombatRewardSequencePredictionResult.Unknown(
                profile.ProfileId,
                "MissingRewardRuntimeAuthority",
                fingerprint);
        }
        if (effectAuthority.CapturedProfileId != profile.ProfileId)
        {
            return NormalCombatRewardSequencePredictionResult.Unknown(
                profile.ProfileId,
                "RewardAuthorityProfileMismatch",
                fingerprint);
        }
        if (!effectAuthority.HasExactFoundation)
            return NormalCombatRewardSequencePredictionResult.Unknown(profile.ProfileId, "RewardAuthorityFoundationIncomplete", fingerprint);

        if (!TryResolveStartingAct(profile, rootHash, seedIdentity, worldAuthority, out int act, out ModelKey actKey, out string actIssue))
        {
            return NormalCombatRewardSequencePredictionResult.Unknown(profile.ProfileId, actIssue, fingerprint);
        }
        if (act is < 1 or > 3)
        {
            return NormalCombatRewardSequencePredictionResult.Unknown(
                profile.ProfileId,
                "StartingActUpgradeRuleOutsideAuditedActRange",
                fingerprint);
        }

        var prepared = poolPreparation?.Resolve(profile.ProfileId, effectAuthority, worldAuthority);
        IReadOnlyList<NeowEffectCardSnapshot> cards;
        IReadOnlyList<NeowEffectPotionSnapshot> potions;
        if (prepared is not null) { cards = prepared.Cards; potions = prepared.Potions; }
        else (cards, potions) = BuildPoolInputs(effectAuthority, worldAuthority);
        string? cardPoolIssue = effectAuthority.CharacterRewardPool is null ? "MissingCharacterRewardPool"
            : effectAuthority.RewardCardOptionsUnobserved ? "CardFactoryOptionsUnobserved"
            : !CombatRewardPoolRules.HasCardIdentities(effectAuthority) ? "CharacterRewardPoolAuthorityIncomplete"
            : prepared is null ? ValidateCardPool(profile.ProfileId, cards) : null;
        string? potionPoolIssue = effectAuthority.PotionPool is null ? "MissingPotionPool"
            : effectAuthority.PotionGap == PotionGenerationGap.Options ? UnknownPotionOptions
            : effectAuthority.PotionOptionsUnobserved ? "PotionFactoryDrawsUnobserved"
            : !effectAuthority.PotionPoolExact ? "PotionPoolAuthorityIncomplete"
            : prepared is null ? ValidatePotionPool(potions) : null;

        OpeningRewardContinuation[] realContinuations = BuildChoiceContinuations(neowChoices);
        if (realContinuations.Length == 0)
        {
            return NormalCombatRewardSequencePredictionResult.Unknown(
                profile.ProfileId,
                "OpeningRewardContinuationMissing",
                fingerprint);
        }

        ContinuationSelection continuationSelection = SelectContinuations(realContinuations, projectionRequest);
        OpeningRewardContinuation[] continuations = continuationSelection.Selected;
        var starters = StartingCombatRewardRules.Capture(effectAuthority);
        if (starters.Length != 0)
            continuations = continuations.Select(route => StartingCombatRewardRules.IncludeHeld(route, starters)).ToArray();
        bool noEligibleSearchRewardRoute =
            projectionRequest.Scope == NormalCombatRewardProjectionScope.SearchExact &&
            continuations.Length == 0;

        RewardImpactSourceKey[] activeImpactSources = continuations
            .SelectMany(continuation => continuation.ActiveRewardImpactSources)
            .Where(source => source.IsValid)
            .Distinct()
            .OrderBy(source => source.Serialized, StringComparer.Ordinal)
            .ToArray();

        string cardPoolFingerprint = prepared?.CardPoolFingerprint ?? BuildCardPoolFingerprint(cards);
        string potionPoolFingerprint = prepared?.PotionPoolFingerprint ?? BuildPotionPoolFingerprint(potions);
        if (effectAuthority.PotionOptionsUnobserved) potionPoolFingerprint += ":" + effectAuthority.PotionGap;
        IGrouping<string, OpeningRewardContinuation>[] grouped = continuations
            .GroupBy(
                continuation => continuation.RewardsRngState is null
                    ? "unknown:" + continuation.Route.RouteId
                    : string.Join("|",
                        continuation.ContinuationFingerprint,
                        cardPoolFingerprint,
                        potionPoolFingerprint),
                StringComparer.Ordinal)
            .OrderBy(group => group.Min(route => route.Route.RouteOrder))
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .ToArray();

        int clampedAscension = Math.Clamp(ascension, 0, 10);
        int projectedRouteCount = 0;
        var routeResults = new List<NormalCombatRewardRoutePredictionResult>(grouped.Length);
        foreach (IGrouping<string, OpeningRewardContinuation> group in grouped)
        {
            OpeningRewardContinuation representative = group
                .OrderBy(route => route.Route.RouteOrder)
                .ThenBy(route => route.Route.RouteId, StringComparer.Ordinal)
                .First();
            OpeningRewardRouteDescriptor[] equivalentRoutes = group
                .Select(route => route.Route)
                .OrderBy(route => route.RouteOrder)
                .ThenBy(route => route.RouteId, StringComparer.Ordinal)
                .ToArray();
            string groupId = "reward.route." + BuildFingerprint(new[]
            {
                representative.ContinuationFingerprint,
                string.Join(",", equivalentRoutes.Select(route => route.RouteId))
            })[..16];

            if (!representative.CanProjectRewards)
            {
                string issue = representative.UnknownReasonCodes.FirstOrDefault() ??
                               "OpeningRewardContinuationUnavailable";
                routeResults.Add(new NormalCombatRewardRoutePredictionResult(
                    groupId,
                    representative,
                    equivalentRoutes,
                    SeedDomainEvaluationStatus.Unknown,
                    Array.Empty<NormalCombatRewardBattleResult>(),
                    PredictionPrecision.Unknown,
                    representative.Authority,
                    representative.Completeness,
                    issue,
                    representative.ContinuationFingerprint,
                    representative.Route.EvidenceCode));
                continue;
            }

            projectedRouteCount++;
            routeResults.Add(PredictRoute(
                profile.ProfileId,
                representative,
                equivalentRoutes,
                groupId,
                act,
                actKey,
                clampedAscension,
                cards,
                cardPoolIssue, potions, potionPoolIssue, projectionRequest.BattleCount));
        }

        bool anyEvaluated = routeResults.Any(route => route.Status == SeedDomainEvaluationStatus.Evaluated);
        PredictionPrecision overallPrecision = noEligibleSearchRewardRoute
            ? PredictionPrecision.Exact
            : anyEvaluated
                ? PredictionPrecision.Partial
                : PredictionPrecision.Unknown;
        SeedDomainEvaluationStatus overallStatus = noEligibleSearchRewardRoute
            ? SeedDomainEvaluationStatus.Evaluated
            : anyEvaluated
                ? SeedDomainEvaluationStatus.Evaluated
                : SeedDomainEvaluationStatus.Unknown;
        int maxCallCount = routeResults
            .Where(route => route.Status == SeedDomainEvaluationStatus.Evaluated)
            .SelectMany(route => route.Battles)
            .Select(battle => battle.RngCallCountAfter ?? battle.RngTrace.LastOrDefault()?.CallCountAfter ?? battle.RngCallCountBefore)
            .DefaultIfEmpty(0)
            .Max();
        string authorityFingerprint = BuildFingerprint(new[]
        {
            effectAuthority.SnapshotFingerprint,
            worldAuthority?.SnapshotFingerprint ?? string.Empty,
            profile.ProfileId.ToString(),
            seedIdentity,
            playerSlotIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
            clampedAscension.ToString(System.Globalization.CultureInfo.InvariantCulture),
            actKey.Serialized,
            cardPoolFingerprint,
            potionPoolFingerprint,
            projectionRequest.Scope.ToString(),
            projectionRequest.RouteSelectionMode.ToString(),
            continuationSelection.RealRouteCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            continuations.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            continuationSelection.IgnoredPerturbingRouteCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            continuationSelection.IgnoredUnknownRouteCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            string.Join(",", routeResults.Select(route =>
                $"{route.RouteGroupId}:{route.Status}:{route.ContinuationFingerprint}")),
            string.Join(",", DefaultConditionalAssumptions),
            OpeningCombatRewardImpactAdapterRegistry.RegistryVersion,
            string.Join(",", activeImpactSources.Select(source => source.Serialized)),
            "normal-combat-reward-opening-route-continuation-v3",
            RuntimeProfilePolicies.AuthorityId(profile.ProfileId),
            RuntimeProfilePolicies.AuditFingerprint(profile.ProfileId),
            RuntimeProfilePolicies.CatalogFingerprintPrefix(profile.ProfileId),
            RewardAuditSha256(profile.ProfileId)
        });

        return new NormalCombatRewardSequencePredictionResult(
            overallStatus,
            profile.ProfileId,
            act,
            actKey,
            NormalCombatRewardBaselinePolicy.OpeningRouteContinuationNoInterveningConsumers,
            Array.Empty<NormalCombatRewardBattleResult>(),
            overallPrecision,
            effectAuthority.SourceAuthority,
            effectAuthority.Completeness,
            "player.rewards",
            maxCallCount,
            noEligibleSearchRewardRoute
                ? "NoEligibleSearchRewardRoute"
                : anyEvaluated ? string.Empty : "NoOpeningRewardRouteCanProject",
            authorityFingerprint,
            Evidence(profile.ProfileId, "sequence-by-opening-route"),
            new[]
            {
                new PredictionDiagnostic(PredictionDiagnosticCodes.PredictionDomain, PredictionDomain.NormalCombatRewardSequence.ToString()),
                new PredictionDiagnostic(PredictionDiagnosticCodes.PredictionScope, PredictionScope.OpeningNormalCombatRewardSequence.ToString()),
                new PredictionDiagnostic(PredictionDiagnosticCodes.RngCalls, maxCallCount.ToString()),
                new PredictionDiagnostic("reward-rng-stream", "player.rewards"),
                new PredictionDiagnostic("reward-baseline-policy", NormalCombatRewardBaselinePolicy.OpeningRouteContinuationNoInterveningConsumers.ToString()),
                new PredictionDiagnostic("reward-starting-act", act.ToString()),
                new PredictionDiagnostic("reward-starting-biome", actKey.IsValid ? actKey.Serialized : "Unknown"),
                new PredictionDiagnostic("reward-card-pool-count", cards.Count.ToString()),
                new PredictionDiagnostic("reward-potion-pool-count", potions.Count.ToString()),
                new PredictionDiagnostic("reward-projection-scope", projectionRequest.Scope.ToString()),
                new PredictionDiagnostic("reward-route-selection-mode", projectionRequest.RouteSelectionMode.ToString()),
                new PredictionDiagnostic("reward-real-opening-route-count", continuationSelection.RealRouteCount.ToString()),
                new PredictionDiagnostic("reward-opening-route-count", continuations.Length.ToString()),
                new PredictionDiagnostic("reward-ignored-perturbing-route-count", continuationSelection.IgnoredPerturbingRouteCount.ToString()),
                new PredictionDiagnostic("reward-ignored-unknown-route-count", continuationSelection.IgnoredUnknownRouteCount.ToString()),
                new PredictionDiagnostic("reward-no-eligible-search-route", noEligibleSearchRewardRoute.ToString().ToLowerInvariant()),
                new PredictionDiagnostic("reward-continuation-group-count", routeResults.Count.ToString()),
                new PredictionDiagnostic("reward-modern-direct-audit", RuntimeProfilePolicies.IsModernCore(profile.ProfileId).ToString().ToLowerInvariant()),
                new PredictionDiagnostic("reward-source-audit-sha256", RewardAuditSha256(profile.ProfileId)),
                new PredictionDiagnostic(PredictionDiagnosticCodes.RuntimeAuthorityId, RuntimeProfilePolicies.AuthorityId(profile.ProfileId)),
                new PredictionDiagnostic("reward-adapter-audit-fingerprint", RuntimeProfilePolicies.AuditFingerprint(profile.ProfileId)),
                new PredictionDiagnostic(PredictionDiagnosticCodes.RuntimeCardCatalogFingerprint, effectAuthority.CatalogFingerprint),
                new PredictionDiagnostic(PredictionDiagnosticCodes.CardBaseOddsPolicy, RuntimeProfilePolicies.BaseOddsPolicy(profile.ProfileId).ToString()),
                new PredictionDiagnostic("reward-rarity-policy", "Encounter=StatefulCardRarityOdds.Roll;Candy=Other.BaseOdds.NoPityMutation"),
                new PredictionDiagnostic("reward-gold-projection", NormalCombatGoldProjectionStatus.ConditionalDefaultMonsterFullKill.ToString()),
                new PredictionDiagnostic("reward-card-creation-flags", "IsFromCombat|IsCardReward"),
                new PredictionDiagnostic("reward-force-potion-policy", "opening-relic-adapter-aware"),
                new PredictionDiagnostic("reward-tutorial-policy", "non-tutorial"),
                new PredictionDiagnostic("reward-hook-policy", "known-opening-relic-adapters-no-other-hooks"),
                new PredictionDiagnostic("reward-impact-adapter-version", OpeningCombatRewardImpactAdapterRegistry.RegistryVersion),
                new PredictionDiagnostic("reward-impact-adapter-count", activeImpactSources.Length.ToString()),
                new PredictionDiagnostic("reward-impact-adapter-sources", string.Join(",", activeImpactSources.Select(source => source.Serialized))),
                new PredictionDiagnostic("reward-impact-source-policy", "RelicOnly;CardModifierPowerReserved"),
                new PredictionDiagnostic("reward-conditional-assumptions", "route-specific")
            })
        {
            Routes = routeResults,
            ProjectionScope = projectionRequest.Scope,
            RouteSelectionMode = projectionRequest.RouteSelectionMode,
            RealOpeningRewardRouteCount = continuationSelection.RealRouteCount,
            EligibleOpeningRewardRouteCount = continuations.Length,
            ProjectedOpeningRewardRouteCount = projectedRouteCount,
            CanonicalRewardRouteCount = grouped.Length,
            IgnoredPerturbingRouteCount = continuationSelection.IgnoredPerturbingRouteCount,
            IgnoredUnknownRouteCount = continuationSelection.IgnoredUnknownRouteCount,
            NoEligibleSearchRewardRoute = noEligibleSearchRewardRoute
        };
    }

    private static NormalCombatRewardRoutePredictionResult PredictRoute(
        RuntimeProfileId profileId,
        OpeningRewardContinuation continuation,
        IReadOnlyList<OpeningRewardRouteDescriptor> equivalentRoutes,
        string groupId,
        int act,
        ModelKey actKey,
        int ascension,
        IReadOnlyList<NeowEffectCardSnapshot> cards,
        string? cardPoolIssue, IReadOnlyList<NeowEffectPotionSnapshot> potions, string? potionPoolIssue, int battleCount)
    {
        if (battleCount is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(battleCount));
        if (!TryBuildRouteImpactPlan(profileId, continuation, out RouteRewardImpactPlan impactPlan, out string impactIssue))
        {
            return UnknownRoute(
                groupId,
                continuation,
                equivalentRoutes,
                impactIssue);
        }

        Xoshiro256StarStar rewards = continuation.RewardsRngState!.Restore();
        float potionOdds = continuation.PotionRewardState;
        float cardOffset = CardRarityRules.InitialOffset;
        var battles = new List<NormalCombatRewardBattleResult>(battleCount);
        RouteRewardImpactState impactState = impactPlan.CreateState();
        LastingCandyCounterPolicy candyPolicy = RuntimeProfilePolicies.LastingCandyCounter(profileId);
        IReadOnlyList<NormalCombatRewardConditionalAssumption> conditionalAssumptions =
            BuildConditionalAssumptions(impactPlan);

        for (int battleOrdinal = 1; battleOrdinal <= battleCount; battleOrdinal++)
        {
            int callsBefore = rewards.CallCount;
            float potionBefore = potionOdds;
            float rarityBefore = cardOffset;
            var trace = new List<NormalCombatRewardRngTraceEntry>();

            if (candyPolicy == LastingCandyCounterPolicy.CombatEndEven && impactPlan.EveryOtherPowerCardImpacts.Count > 0)
            {
                impactState.LastingCandyCounter = CardRewardRelicRules.CandyCounterBeforeReward(candyPolicy, impactState.LastingCandyCounter);
                trace.Add(new NormalCombatRewardRngTraceEntry(
                    trace.Count,
                    battleOrdinal,
                    "lasting-candy-counter-before-reward",
                    $"Stable107CombatsSeen={impactState.LastingCandyCounter}",
                    rewards.CallCount));
            }

            bool potionDropped;
            if (impactPlan.ForcePotionReward && RuntimeProfilePolicies.IsModernCore(profileId))
            {
                // Beta109 PotionRewardOdds returns before the decision draw and
                // before pity mutation when White Beast Statue forces a potion.
                potionDropped = true;
                trace.Add(new NormalCombatRewardRngTraceEntry(
                    trace.Count,
                    battleOrdinal,
                    "potion-drop-gate-forced",
                    "WhiteBeastStatueBeta109EarlyReturn",
                    rewards.CallCount));
            }
            else
            {
                float potionRoll = NextFloat(
                    rewards,
                    trace,
                    battleOrdinal,
                    impactPlan.ForcePotionReward
                        ? "potion-drop-gate-forced-legacy"
                        : "potion-drop-gate");
                potionDropped = impactPlan.ForcePotionReward || PotionDropRules.Drops(potionRoll, potionOdds);
                potionOdds = PotionDropRules.Advance(potionOdds, potionDropped);
            }

            int minGold = ascension >= 3 ? 7 : 10;
            int maxGold = ascension >= 3 ? 15 : 20;
            int gold = NextIntRange(
                rewards,
                minGold,
                maxGold + 1,
                trace,
                battleOrdinal,
                "gold-amount-default-monster-full-kill");
            var goldRewards = new List<NormalCombatRewardGoldRewardResult>
            {
                new(
                    1,
                    gold,
                    true,
                    true,
                    null,
                    Evidence(profileId, "gold-default-monster-full-kill"))
            };
            foreach (FixedGoldImpact fixedGold in impactPlan.FixedGoldImpacts)
            {
                int rewardOrdinal = goldRewards.Count + 1;
                goldRewards.Add(new NormalCombatRewardGoldRewardResult(
                    rewardOrdinal,
                    fixedGold.Amount,
                    false,
                    false,
                    fixedGold.Source,
                    Evidence(profileId, "gold-fixed-opening-relic")));
                trace.Add(new NormalCombatRewardRngTraceEntry(
                    trace.Count,
                    battleOrdinal,
                    $"gold-fixed-reward-{rewardOrdinal}",
                    $"AddFixedGold:{fixedGold.Source.Serialized}:{fixedGold.Amount}",
                    rewards.CallCount,
                    IntResult: fixedGold.Amount));
            }

            var potionResult = ProjectPotion(profileId, rewards, trace, battleOrdinal, potionDropped,
                potions, potionPoolIssue, out string? issue);
            if (potionDropped && potionPoolIssue == UnknownPotionOptions &&
                !conditionalAssumptions.Contains(NormalCombatRewardConditionalAssumption.SuccessfulStandardPotionDrawWithUnknownOptions))
                conditionalAssumptions = [.. conditionalAssumptions,
                    NormalCombatRewardConditionalAssumption.SuccessfulStandardPotionDrawWithUnknownOptions];
            issue ??= cardPoolIssue;

            var cardRewards = new List<NormalCombatRewardCardRewardResult>(
                1 + impactPlan.AdditionalCardRewardCount);
            if (issue is null)
            {
                try
                {
                    for (int group = 0; group <= impactPlan.AdditionalCardRewardCount; group++)
                    {
                        bool fromCombat = group == 0 || impactPlan.AdditionalCardRewardIsFromCombat[group - 1];
                        cardRewards.Add(GenerateCardReward(profileId, rewards, trace, battleOrdinal, group + 1,
                            fromCombat, act, ascension, cards, ref cardOffset, impactPlan, impactState));
                    }
                }
                catch (InvalidOperationException ex) when (
                    ex.Message.StartsWith("CardRewardPoolExhausted:", StringComparison.Ordinal))
                {
                    issue = ex.Message;
                }
            }

            if (issue is null && candyPolicy == LastingCandyCounterPolicy.RewardOfferingOdd && impactPlan.EveryOtherPowerCardImpacts.Count > 0)
            {
                impactState.LastingCandyCounter = CardRewardRelicRules.CandyCounterBeforeOffering(candyPolicy, impactState.LastingCandyCounter, true);
                trace.Add(new NormalCombatRewardRngTraceEntry(
                    trace.Count,
                    battleOrdinal,
                    "lasting-candy-counter-after-reward",
                    $"Beta109CombatRewardsSeen={impactState.LastingCandyCounter}",
                    rewards.CallCount));
            }

            NormalCombatRewardBattleProjectionScope projectionScope = battleOrdinal == 1
                ? NormalCombatRewardBattleProjectionScope.OpeningRouteFirstCombat
                : NormalCombatRewardBattleProjectionScope.ConsecutiveDefaultMonsterNoInterveningConsumers;
            battles.Add(new NormalCombatRewardBattleResult(
                battleOrdinal,
                act,
                actKey,
                projectionScope,
                gold,
                NormalCombatGoldProjectionStatus.ConditionalDefaultMonsterFullKill,
                true,
                potionResult,
                cardRewards.FirstOrDefault()?.Cards ?? [],
                potionBefore,
                potionOdds,
                rarityBefore,
                issue is null ? cardOffset : null,
                PredictionPrecision.Partial,
                continuation.Authority,
                issue is null ? continuation.Completeness : SnapshotCompleteness.Partial,
                "player.rewards",
                callsBefore,
                issue is null ? rewards.CallCount : null,
                projectionScope == NormalCombatRewardBattleProjectionScope.OpeningRouteFirstCombat
                    ? ConditionalReason(profileId, "opening-route-first-combat")
                    : ConditionalReason(profileId, "consecutive-no-intervening-consumer"),
                Evidence(profileId, battleOrdinal == 1 ? "battle-opening-route" : "battle-consecutive-baseline"))
            {
                RngTrace = trace,
                ConditionalAssumptions = conditionalAssumptions,
                CardRewards = cardRewards,
                GoldRewards = goldRewards,
                AppliedRewardImpactSources = impactPlan.Sources,
                RewardImpactFingerprint = issue is null ? BuildBattleImpactFingerprint(
                    impactPlan,
                    impactState,
                    battleOrdinal) : string.Empty
            });
            if (issue is not null)
                return UnknownRoute(groupId, continuation, equivalentRoutes, issue, battles);
        }

        return new NormalCombatRewardRoutePredictionResult(
            groupId,
            continuation,
            equivalentRoutes,
            SeedDomainEvaluationStatus.Evaluated,
            battles,
            PredictionPrecision.Partial,
            continuation.Authority,
            continuation.Completeness,
            string.Empty,
            continuation.ContinuationFingerprint,
            Evidence(profileId, "route"));
    }

    private const string UnknownPotionOptions = "PotionFactoryOptionsUnobserved";

    private static NormalCombatRewardPotionResult ProjectPotion(RuntimeProfileId profileId,
        Xoshiro256StarStar rewards, List<NormalCombatRewardRngTraceEntry> trace, int battleOrdinal, bool dropped,
        IReadOnlyList<NeowEffectPotionSnapshot> potions, string? poolIssue, out string? issue)
    {
        issue = null;
        if (!dropped)
            return new(false, null, null, PredictionPrecision.Partial, Evidence(profileId, "potion-none"));

        // Conditional on a successful standard PotionReward. The factory takes
        // a rarity draw and one NextItem from a nonempty lane. With an opaque
        // option filter there is no trustworthy bound/index or item identity.
        // This does not apply when the generator itself has been replaced.
        if (poolIssue == UnknownPotionOptions)
        {
            var rolled = PotionRarityRules.RollWithUnknownOptions(rewards, out float roll);
            trace.Add(new(trace.Count, battleOrdinal, "potion-rarity", "NextFloat", rewards.CallCount - 1, NumericResult: roll));
            trace.Add(new(trace.Count, battleOrdinal, "potion-identity", "NextItem(unobserved)", rewards.CallCount));
            return new(true, null, rolled, PredictionPrecision.Partial, Evidence(profileId, "potion-options-unobserved"));
        }
        if (poolIssue is not null)
        {
            issue = poolIssue;
            return new(true, null, null, PredictionPrecision.Partial, Evidence(profileId, "potion-drop-gate"));
        }
        var rarity = PotionRarityRules.Evaluate(NextFloat(rewards, trace, battleOrdinal, "potion-rarity"));
        var candidates = potions.Where(item => item.Rarity == rarity).ToList();
        if (candidates.Count > 0)
        {
            var selected = NextItem(rewards, candidates, trace, battleOrdinal, "potion-identity", item => item.PotionKey);
            return new(true, selected.PotionKey, rarity, PredictionPrecision.Partial, Evidence(profileId, "potion"));
        }
        issue = $"PotionPoolEmptyForRolledRarity:Battle{battleOrdinal}:{rarity}";
        return new(true, null, rarity, PredictionPrecision.Partial, Evidence(profileId, "potion-drop-gate"));
    }

    private static NormalCombatRewardCardRewardResult GenerateCardReward(
        RuntimeProfileId profileId,
        Xoshiro256StarStar rewards,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        int rewardOrdinal,
        bool isFromCombat,
        int act,
        int ascension,
        IReadOnlyList<NeowEffectCardSnapshot> cards,
        ref float cardOffset,
        RouteRewardImpactPlan impactPlan,
        RouteRewardImpactState impactState)
    {
        var selectedThisReward = new HashSet<ModelKey>();
        var cardResults = new List<NormalCombatRewardCardResult>(CardsPerBattle + 1);
        for (int cardOrdinal = 1; cardOrdinal <= CardsPerBattle; cardOrdinal++)
        {
            cardResults.Add(GenerateCard(
                profileId,
                rewards,
                trace,
                battleOrdinal,
                rewardOrdinal,
                cardOrdinal,
                isFromCombat,
                act,
                ascension,
                cards,
                selectedThisReward,
                ref cardOffset,
                requiredCardType: null));
        }

        foreach (EveryOtherPowerCardImpact impact in impactPlan.EveryOtherPowerCardImpacts)
        {
            bool triggerCounter = CardRewardRelicRules.CandyCounterIsTriggering(
                RuntimeProfilePolicies.LastingCandyCounter(profileId), impactState.LastingCandyCounter);
            if (!triggerCounter || impact.RequiresIsFromCombat && !isFromCombat)
            {
                continue;
            }

            for (int added = 0; added < Math.Max(0, impact.Amount); added++)
            {
                if (!cards.Any(c => c.CardType == EffectCardType.Power)) continue;
                int cardOrdinal = cardResults.Count + 1;
                NormalCombatRewardCardResult generated = GenerateCard(
                    profileId,
                    rewards,
                    trace,
                    battleOrdinal,
                    rewardOrdinal,
                    cardOrdinal,
                    isFromCombat,
                    act,
                    ascension,
                    cards,
                    selectedThisReward,
                    ref cardOffset,
                    requiredCardType: EffectCardType.Power);
                cardResults.Add(generated with
                {
                    AppliedImpactSources = new[] { impact.Source }
                });
            }
        }

        ApplyLateCardRewardMutations(
            profileId,
            battleOrdinal,
            rewardOrdinal,
            cardResults,
            trace,
            rewards.CallCount,
            impactPlan,
            impactState);

        return new NormalCombatRewardCardRewardResult(
            rewardOrdinal,
            isFromCombat,
            cardResults,
            Evidence(profileId, rewardOrdinal == 1 ? "card-reward-primary" : "card-reward-additional"));
    }

    private static NormalCombatRewardCardResult GenerateCard(
        RuntimeProfileId profileId,
        Xoshiro256StarStar rewards,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        int rewardOrdinal,
        int cardOrdinal,
        bool isFromCombat,
        int act,
        int ascension,
        IReadOnlyList<NeowEffectCardSnapshot> cards,
        HashSet<ModelKey> selectedThisReward,
        ref float cardOffset,
        EffectCardType? requiredCardType)
    {
        string stagePrefix = rewardOrdinal == 1
            ? string.Empty
            : $"card-reward-{rewardOrdinal}-";
        string specialSuffix = requiredCardType is null ? string.Empty : $"-{requiredCardType.Value.ToString().ToLowerInvariant()}";
        float rarityRoll = NextFloat(
            rewards,
            trace,
            battleOrdinal,
            $"{stagePrefix}card-{cardOrdinal}{specialSuffix}-rarity");
        // The only typed extra card here is Candy: CardCreationSource.Other,
        // base odds and no Encounter pity read/update (including a Rare result).
        bool candy = requiredCardType == EffectCardType.Power;
        // Preserve the donor projection's cumulative Candy formula on archived
        // profiles as well; this extraction does not revise their reward model.
        CardRarityEvaluation candyOdds = candy
            ? CardRarityRules.EvaluateWithOffset(rarityRoll, CardBaseOddsType.Regular, ascension, 0f)
            : default;
        CardRarityRollOutcome rarityOutcome = candy
            ? new(candyOdds.Rarity, cardOffset, candyOdds.RareThreshold, candyOdds.UncommonThreshold, cardOffset)
            : RollCardRarity(rarityRoll, ascension, ref cardOffset);
        NormalCombatRewardRngTraceEntry rarityTrace = trace[^1];
        trace[^1] = rarityTrace with
        {
            CardRarityOffsetBefore = rarityOutcome.OffsetBefore,
            RareThreshold = rarityOutcome.RareThreshold,
            UncommonThreshold = rarityOutcome.UncommonThreshold,
            CardRarityOffsetAfter = rarityOutcome.OffsetAfter,
            RolledCardRarity = rarityOutcome.Rarity
        };

        IReadOnlyList<NeowEffectCardSnapshot> eligibleCards = requiredCardType is EffectCardType cardType
            ? cards.Where(card => card.CardType == cardType).ToArray()
            : cards;
        var exclusions = candy && !eligibleCards.Any(c => !selectedThisReward.Contains(c.CardKey))
            ? new HashSet<ModelKey>() : selectedThisReward;
        var candidates = AvailableCards(
            rarityOutcome.Rarity,
            eligibleCards,
            exclusions);
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException(
                $"CardRewardPoolExhausted:Battle{battleOrdinal}:Reward{rewardOrdinal}:Card{cardOrdinal}:{requiredCardType}");
        }

        NeowEffectCardSnapshot selectedCard = NextItem(
            rewards,
            candidates,
            trace,
            battleOrdinal,
            $"{stagePrefix}card-{cardOrdinal}{specialSuffix}-identity",
            item => item.CardKey);
        selectedThisReward.Add(selectedCard.CardKey);

        float upgradeRoll = NextFloat(
            rewards,
            trace,
            battleOrdinal,
            $"{stagePrefix}card-{cardOrdinal}{specialSuffix}-upgrade-roll");
        decimal odds = CardUpgradeRules.Odds(selectedCard.Rarity, act, ascension);
        // The draw is consumed even when the card's upgrade behavior is unavailable.
        // Preserve identities and subsequent draws, including the other reward groups.
        NormalCombatCardUpgradeState upgradeState = !selectedCard.BehaviorMetadataExact
            ? NormalCombatCardUpgradeState.Unknown
            : selectedCard.CanUpgrade && CardUpgradeRules.Passes(upgradeRoll, odds)
                ? NormalCombatCardUpgradeState.Upgraded
                : NormalCombatCardUpgradeState.NotUpgraded;

        return new NormalCombatRewardCardResult(
            cardOrdinal,
            selectedCard.CardKey,
            selectedCard.Rarity,
            selectedCard.CanUpgrade,
            upgradeRoll,
            selectedCard.CanUpgrade ? (float)odds : 0f,
            upgradeState,
            isFromCombat,
            PredictionPrecision.Partial,
            Evidence(profileId, rewardOrdinal == 1 ? "card" : "additional-card-reward-card"))
        {
            CardType = selectedCard.CardType
        };
    }

    private static void ApplyLateCardRewardMutations(
        RuntimeProfileId profileId,
        int battleOrdinal,
        int rewardOrdinal,
        List<NormalCombatRewardCardResult> cards,
        List<NormalCombatRewardRngTraceEntry> trace,
        int rewardsCallCount,
        RouteRewardImpactPlan impactPlan,
        RouteRewardImpactState impactState)
    {
        // Egg relics are late deterministic mutations. Natural upgrade rolls still
        // consume their normal RNG calls before these operations run.
        for (int index = 0; index < cards.Count; index++)
        {
            NormalCombatRewardCardResult card = cards[index];
            IReadOnlyList<RewardImpactSourceKey> eggSources =
                impactPlan.ForcedUpgradeSources(card.CardType);
            if (card.IsUpgradable && card.UpgradeState == NormalCombatCardUpgradeState.NotUpgraded && eggSources.Count > 0)
            {
                cards[index] = card with
                {
                    UpgradeState = NormalCombatCardUpgradeState.Upgraded,
                    AppliedImpactSources = MergeSources(card.AppliedImpactSources, eggSources)
                };
            }
        }

        // Silken Tress applies to the first card reward only. Lasting Candy's
        // nested Power is already part of that reward before late mutations.
        foreach (RewardImpactSourceKey source in impactPlan.FirstCardRewardGlamSources)
        {
            if (!CardRewardRelicRules.SilkenTressApplies(true, impactState.UsedFirstCardRewardEnchantSources.Contains(source)))
            {
                continue;
            }
            impactState.UsedFirstCardRewardEnchantSources.Add(source);

            for (int index = 0; index < cards.Count; index++)
            {
                NormalCombatRewardCardResult card = cards[index];
                if (!CardRewardRelicRules.CanGlamOption(card.CardType, card.Enchantments.Count > 0)) continue;
                cards[index] = card with
                {
                    Enchantments = MergeEnchantments(
                        card.Enchantments,
                        NormalCombatCardEnchantment.Glam),
                    AppliedImpactSources = MergeSources(
                        card.AppliedImpactSources,
                        new[] { source })
                };
            }
            trace.Add(new NormalCombatRewardRngTraceEntry(
                trace.Count,
                battleOrdinal,
                $"card-reward-{rewardOrdinal}-silken-tress",
                $"EnchantWithGlam:{source.Serialized}",
                rewardsCallCount));
        }

        // Silver Crucible consumes one of its first-three-card-reward charges for
        // each card reward it processes. It upgrades only cards that remain
        // upgradable after natural rolls and Egg mutations.
        foreach (LimitedCardRewardUpgradeImpact impact in impactPlan.LimitedCardRewardUpgradeImpacts)
        {
            int usesBefore = impactState.GetUpgradeUses(impact.Source);
            if (!CardRewardRelicRules.SilverCrucibleApplies(true, usesBefore, impact.MaxUses))
            {
                continue;
            }

            for (int index = 0; index < cards.Count; index++)
            {
                NormalCombatRewardCardResult card = cards[index];
                if (!card.IsUpgradable || card.UpgradeState != NormalCombatCardUpgradeState.NotUpgraded)
                {
                    continue;
                }
                cards[index] = card with
                {
                    UpgradeState = NormalCombatCardUpgradeState.Upgraded,
                    AppliedImpactSources = MergeSources(
                        card.AppliedImpactSources,
                        new[] { impact.Source })
                };
            }

            impactState.IncrementUpgradeUses(impact.Source, impact.MaxUses);
            trace.Add(new NormalCombatRewardRngTraceEntry(
                trace.Count,
                battleOrdinal,
                $"card-reward-{rewardOrdinal}-silver-crucible",
                $"UpgradeReward:{impact.Source.Serialized}:{usesBefore + 1}/{impact.MaxUses}",
                rewardsCallCount));
        }
    }

    private static IReadOnlyList<RewardImpactSourceKey> MergeSources(
        IReadOnlyList<RewardImpactSourceKey> existing,
        IEnumerable<RewardImpactSourceKey> additions) =>
        existing
            .Concat(additions)
            .Where(source => source.IsValid)
            .Distinct()
            .OrderBy(source => source.Serialized, StringComparer.Ordinal)
            .ToArray();

    private static IReadOnlyList<NormalCombatCardEnchantment> MergeEnchantments(
        IReadOnlyList<NormalCombatCardEnchantment> existing,
        NormalCombatCardEnchantment addition) =>
        existing.Append(addition).Distinct().OrderBy(item => item).ToArray();

    private static string BuildBattleImpactFingerprint(
        RouteRewardImpactPlan plan,
        RouteRewardImpactState state,
        int battleOrdinal) =>
        OpeningCombatRewardImpactAdapterRegistry.FingerprintParts(
            "opening-combat-reward-impact-battle-state-v1",
            plan.Fingerprint,
            battleOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            state.LastingCandyCounter.ToString(System.Globalization.CultureInfo.InvariantCulture),
            string.Join(",", state.UsedFirstCardRewardEnchantSources
                .OrderBy(source => source.Serialized, StringComparer.Ordinal)
                .Select(source => source.Serialized)),
            string.Join(",", state.CardRewardUpgradeUses
                .OrderBy(pair => pair.Key.Serialized, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key.Serialized}={pair.Value}")));

    private static bool TryBuildRouteImpactPlan(
        RuntimeProfileId profileId,
        OpeningRewardContinuation continuation,
        out RouteRewardImpactPlan plan,
        out string issueCode)
    {
        issueCode = string.Empty;
        bool forcePotion = false;
        var additionalCardRewards = new List<bool>();
        var upgradeSources = new Dictionary<EffectCardType, List<RewardImpactSourceKey>>();
        var fixedGoldImpacts = new List<FixedGoldImpact>();
        var everyOtherPowerImpacts = new List<EveryOtherPowerCardImpact>();
        var firstRewardGlamSources = new List<RewardImpactSourceKey>();
        var limitedUpgradeImpacts = new List<LimitedCardRewardUpgradeImpact>();
        RewardImpactSourceKey[] sources = continuation.ActiveRewardImpactSources
            .Where(source => source.IsValid)
            .Distinct()
            .OrderBy(source => source.Serialized, StringComparer.Ordinal)
            .ToArray();

        foreach (RewardImpactSourceKey source in sources)
        {
            if (!OpeningCombatRewardImpactAdapterRegistry.TryResolve(
                    profileId,
                    source,
                    out OpeningCombatRewardImpactAdapterDescriptor descriptor))
            {
                plan = default!;
                issueCode = $"OpeningRewardImpactAdapterMissing:{source.Serialized}";
                return false;
            }

            foreach (OpeningCombatRewardImpactOperation operation in descriptor.Operations)
            {
                switch (operation.Kind)
                {
                    case OpeningCombatRewardImpactOperationKind.ForcePotionReward:
                        forcePotion = true;
                        break;
                    case OpeningCombatRewardImpactOperationKind.AddCardReward:
                        for (int index = 0; index < Math.Max(0, operation.Amount); index++)
                        {
                            additionalCardRewards.Add(operation.AddedCardRewardIsFromCombat);
                        }
                        break;
                    case OpeningCombatRewardImpactOperationKind.ForceUpgradeCardType:
                        if (operation.CardType is not EffectCardType cardType)
                        {
                            plan = default!;
                            issueCode = $"OpeningRewardImpactAdapterInvalidCardType:{source.Serialized}";
                            return false;
                        }
                        if (!upgradeSources.TryGetValue(cardType, out List<RewardImpactSourceKey>? typeSources))
                        {
                            typeSources = new List<RewardImpactSourceKey>();
                            upgradeSources[cardType] = typeSources;
                        }
                        typeSources.Add(source);
                        break;
                    case OpeningCombatRewardImpactOperationKind.AddFixedGoldReward:
                        fixedGoldImpacts.Add(new FixedGoldImpact(source, Math.Max(0, operation.Amount)));
                        break;
                    case OpeningCombatRewardImpactOperationKind.AddPowerCardEveryOtherCombat:
                        if (operation.CardType is not EffectCardType.Power)
                        {
                            plan = default!;
                            issueCode = $"OpeningRewardImpactAdapterInvalidPowerCardType:{source.Serialized}";
                            return false;
                        }
                        everyOtherPowerImpacts.Add(new EveryOtherPowerCardImpact(
                            source, Math.Max(0, operation.Amount), operation.RequiresIsFromCombat));
                        break;
                    case OpeningCombatRewardImpactOperationKind.EnchantFirstCardRewardWithGlam:
                        if (!continuation.SilkenTressConsumedDuringOpening)
                            firstRewardGlamSources.Add(source);
                        break;
                    case OpeningCombatRewardImpactOperationKind.UpgradeNextCardRewards:
                        limitedUpgradeImpacts.Add(new LimitedCardRewardUpgradeImpact(
                            source,
                            Math.Max(0, operation.Amount)));
                        break;
                    default:
                        plan = default!;
                        issueCode = $"OpeningRewardImpactOperationUnsupported:{source.Serialized}:{operation.Kind}";
                        return false;
                }
            }
        }

        IReadOnlyDictionary<EffectCardType, IReadOnlyList<RewardImpactSourceKey>> immutableUpgradeSources =
            upgradeSources.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<RewardImpactSourceKey>)pair.Value
                    .Distinct()
                    .OrderBy(source => source.Serialized, StringComparer.Ordinal)
                    .ToArray());
        string fingerprint = string.IsNullOrWhiteSpace(continuation.RewardImpactFingerprint)
            ? OpeningCombatRewardImpactAdapterRegistry.BuildImpactFingerprint(profileId, sources)
            : continuation.RewardImpactFingerprint;
        plan = new RouteRewardImpactPlan(
            sources,
            forcePotion,
            additionalCardRewards.AsReadOnly(),
            immutableUpgradeSources,
            fixedGoldImpacts.AsReadOnly(),
            everyOtherPowerImpacts.AsReadOnly(),
            firstRewardGlamSources.Distinct().OrderBy(source => source.Serialized, StringComparer.Ordinal).ToArray(),
            limitedUpgradeImpacts.AsReadOnly(),
            fingerprint);
        return true;
    }

    private static IReadOnlyList<NormalCombatRewardConditionalAssumption> BuildConditionalAssumptions(
        RouteRewardImpactPlan impactPlan)
    {
        if (!impactPlan.HasAnyImpact)
        {
            return DefaultConditionalAssumptions;
        }

        var assumptions = DefaultConditionalAssumptions
            .Where(item => item != NormalCombatRewardConditionalAssumption.RewardHooksNoOp)
            .Where(item => !impactPlan.ForcePotionReward ||
                           item != NormalCombatRewardConditionalAssumption.ForcePotionRewardFalse)
            .Append(NormalCombatRewardConditionalAssumption.KnownOpeningRelicRewardAdaptersApplied)
            .Distinct()
            .ToArray();
        return Array.AsReadOnly(assumptions);
    }

    private static NormalCombatRewardRoutePredictionResult UnknownRoute(
        string groupId,
        OpeningRewardContinuation continuation,
        IReadOnlyList<OpeningRewardRouteDescriptor> equivalentRoutes,
        string issueCode, IReadOnlyList<NormalCombatRewardBattleResult>? observedBattles = null) => new(
        groupId,
        continuation,
        equivalentRoutes,
        observedBattles is { Count: > 0 } ? SeedDomainEvaluationStatus.Evaluated : SeedDomainEvaluationStatus.Unknown,
        observedBattles ?? Array.Empty<NormalCombatRewardBattleResult>(),
        observedBattles is { Count: > 0 } ? PredictionPrecision.Partial : PredictionPrecision.Unknown,
        continuation.Authority,
        SnapshotCompleteness.Partial,
        issueCode,
        continuation.ContinuationFingerprint,
        continuation.Route.EvidenceCode);

    private static ContinuationSelection SelectContinuations(
        IReadOnlyList<OpeningRewardContinuation> continuations,
        NormalCombatRewardProjectionRequest request)
    {
        OpeningRewardContinuation[] real = continuations.ToArray();
        if (request.Scope == NormalCombatRewardProjectionScope.RichAnalysis)
        {
            return new ContinuationSelection(real, real.Length, 0, 0);
        }

        if (request.RouteSelectionMode == NormalCombatRewardRouteSelectionMode.AllRealRoutes)
            return new ContinuationSelection(real, real.Length, 0, 0);

        if (request.RouteSelectionMode == NormalCombatRewardRouteSelectionMode.PinnedRealRoute)
        {
            if (request.PinnedRootRelicKey is not { } pinned || !pinned.IsValid)
                return new ContinuationSelection(Array.Empty<OpeningRewardContinuation>(), real.Length, 0, 0);

            IReadOnlyList<ModelKey> requiredOrder = request.RequiredAcquisitionOrder ?? Array.Empty<ModelKey>();
            OpeningRewardContinuation[] selected = real
                .Where(route => route.Route.RootRelicKey == pinned)
                .Where(route => requiredOrder.Count == 0 || route.Route.AcquisitionOrder.SequenceEqual(requiredOrder))
                .ToArray();
            return new ContinuationSelection(selected, real.Length, 0, 0);
        }

        if (request.RouteSelectionMode == NormalCombatRewardRouteSelectionMode.ProvablyNeutralRealRoutes)
        {
            var selected = new List<OpeningRewardContinuation>();
            int perturbing = 0;
            int unknown = 0;
            foreach (OpeningRewardContinuation continuation in real)
            {
                switch (OpeningRewardNeutralityClassifier.Classify(continuation))
                {
                    case OpeningRewardNeutrality.ProvablyNeutral:
                        selected.Add(continuation);
                        break;
                    case OpeningRewardNeutrality.Perturbing:
                        perturbing++;
                        break;
                    default:
                        unknown++;
                        break;
                }
            }
            return new ContinuationSelection(selected.ToArray(), real.Length, perturbing, unknown);
        }

        return new ContinuationSelection(Array.Empty<OpeningRewardContinuation>(), real.Length, 0, real.Length);
    }

    private static OpeningRewardContinuation[] BuildChoiceContinuations(
        IReadOnlyList<NeowChoiceResult> choices)
    {
        var output = new List<OpeningRewardContinuation>();
        foreach (NeowChoiceResult choice in choices.OrderBy(choice => choice.SlotIndex))
        {
            var routes = choice.OpeningRewardContinuations?.Routes is { Count: > 0 } observed
                ? observed : OpeningRewardContinuationAnalysis.Unknown(
                    choice.RelicKey,
                    "OpeningRewardContinuationMissingForChoice",
                    choice.EffectEvidenceCode).Routes;
            foreach (OpeningRewardContinuation route in routes)
            {
                OpeningRewardRouteDescriptor descriptor = route.Route with
                {
                    RouteId = $"choice.{choice.SlotIndex}.{route.Route.RouteId}",
                    RouteOrder = choice.SlotIndex * 1000 + route.Route.RouteOrder,
                    RootRelicKey = choice.RelicKey
                };
                output.Add(route with { Route = descriptor });
            }
        }
        return output.ToArray();
    }

    private static bool TryResolveStartingAct(
        IRuntimeProfile profile,
        ulong rootHash,
        string seedIdentity,
        WorldAuthoritySnapshot? authority,
        out int act,
        out ModelKey actKey,
        out string issue)
    {
        act = 0;
        actKey = default;
        issue = string.Empty;
        if (authority is null || authority.CapturedProfileId != profile.ProfileId)
        {
            issue = "MissingStartingActAuthority";
            return false;
        }

        if (RuntimeProfilePolicies.IsModernCore(profile.ProfileId))
        {
            if (authority.Beta109Generation is not { } generation || generation.Profile != profile.ProfileId)
            {
                issue = "MissingModernStartingActAuthority";
                return false;
            }
            // This baseline starts in act one. Its upgrade roll reads CurrentActIndex,
            // not the selected biome. Never infer a biome or a solo pool from missing evidence.
            if (!Beta109WorldSnapshotProjector.TryGetStartingAct(generation, rootHash, seedIdentity, out actKey))
            {
                if (!generation.IsMultiplayerExact)
                {
                    issue = "MissingSelectedActsForRewardProjection";
                    return false;
                }
                actKey = default;
            }
            act = 1;
            return true;
        }

        if (!SourceAuthorityRules.SupportsExactIdentity(authority.SourceAuthority) ||
            authority.Completeness != SnapshotCompleteness.Complete ||
            !authority.CatalogOrderExact || authority.ActGroups is not { Count: > 0 })
        {
            issue = "MissingStable107StartingActAuthority";
            return false;
        }
        WorldActGroupSnapshot? firstGroup = authority.ActGroups
            .OrderBy(group => group.Act)
            .FirstOrDefault(group => group.Acts.Count > 0);
        if (firstGroup is null)
        {
            issue = "MissingStable107StartingActAuthority";
            return false;
        }
        var actSelection = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(rootHash, "act_selection"));
        WorldActSnapshot legacyAct = firstGroup.Acts[actSelection.NextInt(firstGroup.Acts.Count)];
        if (!legacyAct.ActKey.IsValid)
        {
            issue = "MissingStable107StartingActAuthority";
            return false;
        }
        act = legacyAct.Act;
        actKey = legacyAct.ActKey;
        return true;
    }

    internal static (IReadOnlyList<NeowEffectCardSnapshot> Cards, IReadOnlyList<NeowEffectPotionSnapshot> Potions)
        BuildPoolInputs(NeowEffectAuthoritySnapshot authority, WorldAuthoritySnapshot? worldAuthority) =>
        BuildPoolInputs(authority, worldAuthority?.Beta109Generation?.IsMultiplayer == true);

    internal static (IReadOnlyList<NeowEffectCardSnapshot> Cards, IReadOnlyList<NeowEffectPotionSnapshot> Potions)
        BuildPoolInputs(NeowEffectAuthoritySnapshot authority, bool multiplayer)
    {
        return (CombatRewardPoolRules.Cards(authority.CharacterRewardPool ?? [], multiplayer).ToList(),
            CombatRewardPoolRules.Potions(authority.PotionPool ?? [], multiplayer).ToList());
    }

    internal static string BuildCardPoolFingerprint(IEnumerable<NeowEffectCardSnapshot> cards) =>
        BuildFingerprint(cards.Select(card =>
            $"{card.PoolOrder}:{card.CardKey.Serialized}:{card.Rarity}:{card.CardType}:{card.CanUpgrade}:" +
            $"{card.CanBeGeneratedInCombat}:{card.IsUnlockedInCapturedPool}:{card.IsDiscovered}:" +
            $"{card.EligibleForPostCombatRewardByPoolMembership}:{card.EligibilityAuthority}:{card.CatalogProfileId}"));

    internal static string BuildPotionPoolFingerprint(IEnumerable<NeowEffectPotionSnapshot> potions) =>
        BuildFingerprint(potions.Select(potion => $"{potion.PoolOrder}:{potion.PotionKey.Serialized}:{potion.Rarity}"));

    internal static string? ValidatePools(
        RuntimeProfileId profileId,
        IReadOnlyList<NeowEffectCardSnapshot> cards,
        IReadOnlyList<NeowEffectPotionSnapshot> potions) =>
        ValidateCardPool(profileId, cards) ?? ValidatePotionPool(potions);

    internal static string? ValidateCardPool(RuntimeProfileId profileId, IReadOnlyList<NeowEffectCardSnapshot> cards)
    {
        if (cards.Count == 0) return "CharacterRewardPoolEmpty";
        if (RuntimeProfilePolicies.UsesBeta110SharedAlgorithms(profileId) &&
            cards.Any(card => card.CatalogProfileId != profileId))
            return profileId + "CharacterRewardPoolCatalogProfileMismatch";
        if (RuntimeProfilePolicies.UsesBeta110SharedAlgorithms(profileId) &&
            cards.Any(card => string.IsNullOrWhiteSpace(card.EligibilityAuthority)))
            return profileId + "CharacterRewardEligibilityAuthorityMissing";
        if (cards.Select(card => card.CardKey).Distinct().Count() != cards.Count)
            return "CharacterRewardPoolContainsDuplicateModelKeys";
        if (cards.Select(card => card.PoolOrder).Distinct().Count() != cards.Count)
            return "CharacterRewardPoolContainsDuplicatePoolOrder";
        return null;
    }

    internal static string? ValidatePotionPool(IReadOnlyList<NeowEffectPotionSnapshot> potions)
    {
        if (potions.GroupBy(p => p.PotionKey).Any(group => group.Any(p => p.Rarity != group.First().Rarity)))
            return "PotionPoolInconsistentRarity";
        if (potions.Select(potion => potion.PoolOrder).Distinct().Count() != potions.Count)
            return "PotionPoolContainsDuplicatePoolOrder";
        return null;
    }

    private static CardRarityRollOutcome RollCardRarity(
        float value,
        int ascension,
        ref float currentOffset)
    {
        float offsetBefore = currentOffset;
        CardRarityEvaluation evaluated = CardRarityRules.EvaluateWithOffset(
            value, CardBaseOddsType.Regular, ascension, offsetBefore);
        currentOffset = CardRarityRules.AdvanceOffset(offsetBefore, evaluated.Rarity, ascension);

        return new CardRarityRollOutcome(
            evaluated.Rarity,
            offsetBefore,
            evaluated.RareThreshold,
            evaluated.UncommonThreshold,
            currentOffset);
    }

    private static IReadOnlyList<NeowEffectCardSnapshot> AvailableCards(
        EffectCardRarity rolled,
        IReadOnlyList<NeowEffectCardSnapshot> cards,
        HashSet<ModelKey> selected)
    {
        EffectCardRarity current = rolled;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var available = cards is PreparedCombatCardPool prepared
                ? prepared.Available(current, selected)
                : cards.Where(card => card.Rarity == current && !selected.Contains(card.CardKey)).ToList();
            if (available.Count > 0) return available;
            current = CardRarityRules.NextEncounterRarity(current);
        }
        return [];
    }

    private static float NextFloat(
        Xoshiro256StarStar rng,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        string stage)
    {
        float result = rng.NextFloat();
        trace.Add(new NormalCombatRewardRngTraceEntry(
            trace.Count,
            battleOrdinal,
            stage,
            "NextFloat",
            rng.CallCount,
            NumericResult: result));
        return result;
    }

    private static int NextInt(
        Xoshiro256StarStar rng,
        int bound,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        string stage)
    {
        int result = rng.NextInt(bound);
        trace.Add(new NormalCombatRewardRngTraceEntry(
            trace.Count,
            battleOrdinal,
            stage,
            "NextInt",
            rng.CallCount,
            IntResult: result));
        return result;
    }

    private static int NextIntRange(
        Xoshiro256StarStar rng,
        int minInclusive,
        int maxExclusive,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        string stage)
    {
        int result = minInclusive + rng.NextInt(maxExclusive - minInclusive);
        trace.Add(new NormalCombatRewardRngTraceEntry(
            trace.Count,
            battleOrdinal,
            stage,
            $"NextInt({minInclusive},{maxExclusive})",
            rng.CallCount,
            IntResult: result));
        return result;
    }

    private static T NextItem<T>(
        Xoshiro256StarStar rng,
        IReadOnlyList<T> source,
        List<NormalCombatRewardRngTraceEntry> trace,
        int battleOrdinal,
        string stage,
        Func<T, ModelKey> keySelector)
    {
        int index = NextInt(rng, source.Count, trace, battleOrdinal, stage);
        T selected = source[index];
        NormalCombatRewardRngTraceEntry previous = trace[^1];
        trace[^1] = previous with { SelectedKey = keySelector(selected) };
        return selected;
    }

    private static string ConditionalReason(RuntimeProfileId profileId, string suffix) => profileId switch
    {
        RuntimeProfileId.Beta110 => "Beta110DefaultMonsterRewardPipelinePendingValidation:" + suffix,
        RuntimeProfileId.Beta111 => "Beta111DefaultMonsterRewardPipelineSemanticCompatible:" + suffix,
        RuntimeProfileId.Beta109 => "Beta109HistoricalDonorDefaultMonsterRewardPipelineConditional:" + suffix,
        _ => "Stable107DefaultMonsterRewardPipelineConditional:" + suffix
    };

    private static EvidenceCode Evidence(RuntimeProfileId profileId, string suffix) => profileId switch
    {
        RuntimeProfileId.Beta110 => $"beta110.normal-combat-reward.{suffix}.source-audited-pending-runtime-validation",
        RuntimeProfileId.Beta111 => $"beta111.normal-combat-reward.{suffix}.semantic-compatible-source-audited",
        RuntimeProfileId.Beta109 => $"beta109-historical-donor.normal-combat-reward.{suffix}.fixture-reference-only",
        _ => $"stable107.normal-combat-reward.{suffix}.donor-and-delta-audited-conditional"
    };

    private static string RewardAuditSha256(RuntimeProfileId profileId) => profileId switch
    {
        RuntimeProfileId.Beta110 => Beta110RewardAuditSha256,
        RuntimeProfileId.Beta111 => Beta111CompatibilityAuditSha256,
        RuntimeProfileId.Beta109 => Beta109RewardAuditSha256,
        _ => "stable107-donor-and-runtime-validation"
    };

    private static string BuildFingerprint(IEnumerable<string> values)
    {
        string joined = string.Join("\n", values);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
    }
}
