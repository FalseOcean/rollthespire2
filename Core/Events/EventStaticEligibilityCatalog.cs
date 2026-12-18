using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Core.Events;

public enum EventStaticEligibilityDecision
{
    KeepConservatively,
    RejectByActIndex,
    RejectByPlayerMode,
    RejectByUnlockState,
    RejectAlwaysDisallowed
}

public sealed record EventStaticEligibilityResult(
    EventStaticEligibilityDecision Decision,
    string RuleId,
    IReadOnlyList<int> AllowedActs,
    PredictionPrecision Precision,
    EvidenceCode EvidenceCode,
    EventCandidateEligibilityKind EligibilityKind = EventCandidateEligibilityKind.RuntimeDependent)
{
    public bool ShouldReject => Decision != EventStaticEligibilityDecision.KeepConservatively;
    public bool IsRuntimeDependent => !ShouldReject && EligibilityKind == EventCandidateEligibilityKind.RuntimeDependent;
}

/// <summary>
/// Run-start effective-candidate eligibility projection. It never executes live
/// EventModel.IsAllowed and never fabricates future RunState. Audited predicates can reject
/// immutable necessary conditions (Act, player mode/count, unlock facts and the
/// replacement-only WarHistorianRepy identity); any remaining gold/HP/deck/relic/
/// potion/route/visited/hook dependency stays RuntimeDependent.
/// </summary>
public static class EventStaticEligibilityCatalog
{
    public const string CatalogVersion = "event-effective-candidate-beta111-v4";

    private sealed record Rule(
        EventStaticEligibilityDecision Decision,
        string RuleId,
        IReadOnlyList<int> AllowedActs);

    private static readonly IReadOnlyDictionary<string, Rule> Stable107Rules = BuildStable107Rules();
    private static readonly IReadOnlyDictionary<string, Rule> Beta110Rules = BuildBeta110Rules();
    private static readonly IReadOnlyDictionary<string, Rule> Beta111Rules = BuildBeta111Rules();
    private static readonly Rule Beta113MuseumRule = new(EventStaticEligibilityDecision.RejectByActIndex,
        "Act2Only:MuseumOfTorture", Array.AsReadOnly(new[] { 2 }));
    private static readonly IReadOnlyDictionary<ModelKey, IReadOnlyList<int>> Modern113AllowedActs =
        BuildModern113AllowedActs();

    private static readonly IReadOnlyDictionary<ModelKey, string> Modern113Names =
        Modern113AllowedActs.Keys.ToDictionary(key => key, key => Normalize(key.Entry));

    public static bool IsAuditedModern113(ModelKey eventKey) => Modern113AllowedActs.ContainsKey(eventKey);

    public static IReadOnlyList<int> KnownModern113AllowedActs(ModelKey eventKey) =>
        Modern113AllowedActs.GetValueOrDefault(eventKey) ?? Array.Empty<int>();

    private static readonly IReadOnlySet<string> Beta111RuntimeDependentEvents = new HashSet<string>(
        new[]
        {
            "Amalgamator", "ByrdonisNest", "ColossalFlower", "CrystalSphere",
            "DenseVegetation", "EndlessConveyor", "FakeMerchant", "FieldOfManSizedHoles",
            "GraveOfTheForgotten", "JungleMazeAdventure", "LuminousChoir", "MorphicGrove",
            "PunchOff", "RanwidTheElder", "RelicTrader", "RoundTeaParty", "SlipperyBridge",
            "SpiralingWhirlpool", "StoneOfAllTime", "TeaMaster", "TheFutureOfPotions",
            "TheLegendsWereTrue", "TrashHeap", "UnrestSite", "WaterloggedScriptorium",
            "WelcomeToWongos", "WhisperingHollow", "WoodCarvings", "ZenWeaver"
        }.Select(Normalize),
        StringComparer.Ordinal);

    // Vanilla Beta111 events with no remaining dynamic IsAllowed dependency at this
    // projection layer. Unknown/custom events deliberately stay RuntimeDependent.
    private static readonly IReadOnlySet<string> Beta111KnownStaticEligibleEvents = new HashSet<string>(
        new[]
        {
            "AromaOfChaos", "AbyssalBaths", "BattlewornDummy", "BrainLeech", "Bugslayer",
            "ColorfulPhilosophers", "DollRoom", "DoorsOfLightAndDark", "DrowningBeacon",
            "HungryForMushrooms", "InfestedAutomaton", "LostWisp", "PotionCourier",
            "Reflections", "RoomFullOfCheese", "SapphireSeed", "SelfHelpBook",
            "SpiritGrafter", "SunkenStatue", "SunkenTreasury", "Symbiote", "TabletOfTruth",
            "TheLanternKey", "ThisOrThat", "TinkerTime", "Trial", "Wellspring"
        }.Select(Normalize),
        StringComparer.Ordinal);

    public static PredictionPrecision ProjectionPrecision(RuntimeProfileId profileId) => profileId switch
    {
        RuntimeProfileId.Stable107 => PredictionPrecision.Exact,
        RuntimeProfileId.Beta110 or RuntimeProfileId.Beta111 => PredictionPrecision.Exact,
        RuntimeProfileId.Beta109 => PredictionPrecision.Partial,
        _ => PredictionPrecision.Unknown
    };

    public static string ProjectionAuthorityCode(RuntimeProfileId profileId) => profileId switch
    {
        RuntimeProfileId.Stable107 => "Stable107DirectSourceAuditedStaticCandidateContract",
        RuntimeProfileId.Beta110 => "Beta110StaticCandidateActMaskContractExact",
        RuntimeProfileId.Beta111 => "Beta111EffectiveCandidateImmutableNecessaryConditionsSourceAudited",
        RuntimeProfileId.Beta109 => "Stable107DonorProjectionPendingModernConditionValidation",
        _ => "UnsupportedProfile"
    };

    public static EventStaticEligibilityResult Evaluate(
        ModelKey eventKey,
        int act,
        RuntimeProfileId profileId) =>
        Evaluate(eventKey, act, profileId, EventPoolSourceKind.Shared, null);

    public static EventStaticEligibilityResult Evaluate(
        ModelKey eventKey,
        int act,
        RuntimeProfileId profileId,
        EventPoolSourceKind source) =>
        Evaluate(eventKey, act, profileId, source, null);

    public static EventStaticEligibilityResult Evaluate(
        ModelKey eventKey,
        int act,
        RuntimeProfileId profileId,
        EventPoolSourceKind source,
        EventImmutableEligibilityContext? immutableContext)
    {
        EventImmutableEligibilityContext context = immutableContext ?? EventImmutableEligibilityContext.Unknown;
        bool modern113 = context.RngSemantics == RngSemanticProfileId.Modern113;
        PredictionPrecision precision = ProjectionPrecision(profileId);
        // Retain these in the shuffle and the Ancient cursor. They are
        // ineligible only when walking the resulting single-player queue.
        if (context.ThingsRules && context.IsSinglePlayerExact && eventKey.Category == "EVENT" &&
            eventKey.Entry is "THINGS_BRONZE_CAULDRON" or "THINGS_SPIKED_DOOR" or
                "THINGS_SILENT_BANQUET" or "THINGS_VOLUNTEERS_BURDEN")
            return new(EventStaticEligibilityDecision.RejectByPlayerMode, "MultiplayerOnly:" + eventKey.Entry,
                [], precision, "event-pool-sequence.static-rule.things-party", EventCandidateEligibilityKind.StaticEligible);
        string profileEvidence = profileId switch
        {
            RuntimeProfileId.Stable107 => "stable107-static-candidate-contract",
            RuntimeProfileId.Beta110 => "beta110-static-candidate-contract",
            RuntimeProfileId.Beta111 when modern113 => "beta113-effective-candidate-source-audited",
            RuntimeProfileId.Beta111 => "beta111-effective-candidate-source-audited",
            RuntimeProfileId.Beta109 => "beta109-historical-donor-provisional",
            _ => "unsupported-profile"
        };
        IReadOnlyDictionary<string, Rule> rules = profileId switch
        {
            RuntimeProfileId.Beta111 => Beta111Rules,
            RuntimeProfileId.Beta110 => Beta110Rules,
            _ => Stable107Rules
        };

        string normalized = modern113 ? Modern113Names.GetValueOrDefault(eventKey) ?? string.Empty : Normalize(eventKey.Entry);
        Rule? rule = normalized.Length > 0 && rules.TryGetValue(normalized, out Rule? found) ? found : null;
        if (modern113 && normalized == "MUSEUMOFTORTURE")
            rule = Beta113MuseumRule;

        if (rule?.Decision == EventStaticEligibilityDecision.RejectAlwaysDisallowed)
        {
            return Reject(rule, precision,
                $"event-pool-sequence.static-rule.always-disallowed.{profileEvidence}");
        }

        // Captured membership determines the Act variant. An audited Modern113
        // CurrentActIndex predicate belongs to the event regardless of queue source.
        if ((source == EventPoolSourceKind.Shared || modern113) &&
            rule is { AllowedActs.Count: > 0 } &&
            !rule.AllowedActs.Contains(act))
        {
            return new EventStaticEligibilityResult(
                EventStaticEligibilityDecision.RejectByActIndex,
                rule.RuleId,
                rule.AllowedActs,
                precision,
                $"event-pool-sequence.static-rule.act-index-reject.{profileEvidence}",
                EventCandidateEligibilityKind.StaticEligible);
        }

        if (profileId == RuntimeProfileId.Beta111)
        {
            EventStaticEligibilityResult? immutableDecision = EvaluateBeta111ImmutableContext(
                normalized, context, precision, profileEvidence);
            if (immutableDecision is not null)
            {
                // Context-specific positive facts may collapse a mixed predicate to
                // StaticEligible (DenseVegetation/JungleMazeAdventure in SP).
                if (immutableDecision.ShouldReject ||
                    immutableDecision.EligibilityKind == EventCandidateEligibilityKind.StaticEligible)
                {
                    return immutableDecision;
                }
            }
        }

        EventCandidateEligibilityKind eligibility = profileId == RuntimeProfileId.Beta111
            ? ClassifyBeta111Retained(normalized, context)
            : EventCandidateEligibilityKind.RuntimeDependent;
        if (modern113 && normalized is "MUSEUMOFTORTURE" or "WATERFALLOFOBVIOUSSECRETS")
            eligibility = EventCandidateEligibilityKind.StaticEligible;
        string ruleId = rule?.RuleId ?? "NoAuditedStaticExclusion";
        IReadOnlyList<int> allowedActs = rule?.AllowedActs ?? Array.Empty<int>();
        return new EventStaticEligibilityResult(
            EventStaticEligibilityDecision.KeepConservatively,
            ruleId,
            allowedActs,
            precision,
            eligibility == EventCandidateEligibilityKind.RuntimeDependent
                ? $"event-pool-sequence.static-rule.runtime-dependent.{profileEvidence}"
                : $"event-pool-sequence.static-rule.static-eligible.{profileEvidence}",
            eligibility);
    }

    private static EventStaticEligibilityResult? EvaluateBeta111ImmutableContext(
        string normalized,
        EventImmutableEligibilityContext context,
        PredictionPrecision precision,
        string profileEvidence)
    {
        if (normalized == "FAKEMERCHANT" && context.IsMultiplayerExact)
        {
            return new EventStaticEligibilityResult(
                EventStaticEligibilityDecision.RejectByPlayerMode,
                "SinglePlayerOnly:FakeMerchant",
                new[] { 2, 3 },
                precision,
                $"event-pool-sequence.static-rule.player-mode-reject.{profileEvidence}",
                EventCandidateEligibilityKind.StaticEligible);
        }

        if ((normalized == "DENSEVEGETATION" || normalized == "JUNGLEMAZEADVENTURE") &&
            context.IsSinglePlayerExact)
        {
            return new EventStaticEligibilityResult(
                EventStaticEligibilityDecision.KeepConservatively,
                "SinglePlayerFastPath:" + normalized,
                Array.Empty<int>(),
                precision,
                $"event-pool-sequence.static-rule.singleplayer-static-eligible.{profileEvidence}",
                EventCandidateEligibilityKind.StaticEligible);
        }

        if (normalized == "COLORFULPHILOSOPHERS" &&
            context.IsSinglePlayerExact && context.CharacterCardPoolCountExact)
        {
            string unlockRule = context.RngSemantics == RngSemanticProfileId.Modern113
                ? "NonFoolCharacterCardPools>1:ColorfulPhilosophers" : "CharacterCardPools>1:ColorfulPhilosophers";
            if (context.CharacterCardPoolCount <= 1)
            {
                return new EventStaticEligibilityResult(
                    EventStaticEligibilityDecision.RejectByUnlockState,
                    unlockRule,
                    Array.Empty<int>(),
                    precision,
                    $"event-pool-sequence.static-rule.unlock-reject.{profileEvidence}",
                    EventCandidateEligibilityKind.StaticEligible);
            }

            return new EventStaticEligibilityResult(
                EventStaticEligibilityDecision.KeepConservatively,
                unlockRule,
                Array.Empty<int>(),
                precision,
                $"event-pool-sequence.static-rule.unlock-static-eligible.{profileEvidence}",
                EventCandidateEligibilityKind.StaticEligible);
        }

        return null;
    }

    private static EventCandidateEligibilityKind ClassifyBeta111Retained(
        string normalized,
        EventImmutableEligibilityContext context)
    {
        if ((normalized == "DENSEVEGETATION" || normalized == "JUNGLEMAZEADVENTURE") &&
            context.IsSinglePlayerExact)
        {
            return EventCandidateEligibilityKind.StaticEligible;
        }
        if (normalized == "COLORFULPHILOSOPHERS")
        {
            return context.IsSinglePlayerExact && context.CharacterCardPoolCountExact && context.CharacterCardPoolCount > 1
                ? EventCandidateEligibilityKind.StaticEligible
                : EventCandidateEligibilityKind.RuntimeDependent;
        }
        if (Beta111RuntimeDependentEvents.Contains(normalized))
        {
            return EventCandidateEligibilityKind.RuntimeDependent;
        }
        return Beta111KnownStaticEligibleEvents.Contains(normalized)
            ? EventCandidateEligibilityKind.StaticEligible
            : EventCandidateEligibilityKind.RuntimeDependent;
    }

    private static IReadOnlyDictionary<ModelKey, IReadOnlyList<int>> BuildModern113AllowedActs()
    {
        // Native 0.113.1 ActModel.AllEvents and ModelDb.AllSharedEvents. Sunken
        // Statue is present in both Act 1 variants, which UI obtains from the snapshot.
        // See .build-evidence/event-transform-expansion/event-eligibility-review.md.
        var actsByEvent = new Dictionary<ModelKey, IReadOnlyList<int>>(ModelKeyComparer.Instance);
        AddLocal(1, "AROMA_OF_CHAOS", "BYRDONIS_NEST", "DENSE_VEGETATION", "JUNGLE_MAZE_ADVENTURE",
            "LUMINOUS_CHOIR", "MORPHIC_GROVE", "SAPPHIRE_SEED", "SUNKEN_STATUE", "TABLET_OF_TRUTH",
            "UNREST_SITE", "WELLSPRING", "WHISPERING_HOLLOW", "WOOD_CARVINGS", "ABYSSAL_BATHS",
            "DOORS_OF_LIGHT_AND_DARK", "DROWNING_BEACON", "ENDLESS_CONVEYOR", "PUNCH_OFF", "SPIRALING_WHIRLPOOL",
            "SUNKEN_TREASURY", "TRASH_HEAP", "WATERFALL_OF_OBVIOUS_SECRETS", "WATERLOGGED_SCRIPTORIUM", "WUPPY_IN_TROUBLE");
        AddLocal(2, "AMALGAMATOR", "BUGSLAYER", "COLORFUL_PHILOSOPHERS", "COLOSSAL_FLOWER",
            "FIELD_OF_MAN_SIZED_HOLES", "INFESTED_AUTOMATON", "LOST_WISP", "SPIRIT_GRAFTER", "THE_LANTERN_KEY", "ZEN_WEAVER");
        AddLocal(3, "BATTLEWORN_DUMMY", "GRAVE_OF_THE_FORGOTTEN", "HUNGRY_FOR_MUSHROOMS", "REFLECTIONS",
            "ROUND_TEA_PARTY", "SHRINE_OF_THE_WARLORD", "THERMAE_NONUPEIPE", "TINKER_TIME", "TRIAL");

        IReadOnlyList<int> allActs = Array.AsReadOnly(new[] { 1, 2, 3 });
        string[] sharedEntries = ["BRAIN_LEECH", "CRYSTAL_SPHERE", "DOLL_ROOM", "FAKE_MERCHANT",
            "MUSEUM_OF_TORTURE", "POTION_COURIER", "RANWID_THE_ELDER", "RELIC_TRADER", "ROOM_FULL_OF_CHEESE",
            "SELF_HELP_BOOK", "SLIPPERY_BRIDGE", "STONE_OF_ALL_TIME", "SYMBIOTE", "TEA_MASTER", "THE_FUTURE_OF_POTIONS",
            "THE_LEGENDS_WERE_TRUE", "THIS_OR_THAT", "WAR_HISTORIAN_REPY", "WELCOME_TO_WONGOS"];
        foreach (string entry in sharedEntries)
        {
            Rule? rule = entry == "MUSEUM_OF_TORTURE" ? Beta113MuseumRule : Beta111Rules.GetValueOrDefault(Normalize(entry));
            actsByEvent.Add(new ModelKey(BaseGameModelKeys.Categories.Event, entry), rule?.AllowedActs ?? allActs);
        }
        return actsByEvent;

        void AddLocal(int act, params string[] entries)
        {
            IReadOnlyList<int> acts = Array.AsReadOnly(new[] { act });
            foreach (string entry in entries)
                actsByEvent.Add(new ModelKey(BaseGameModelKeys.Categories.Event, entry), acts);
        }
    }

    private static EventStaticEligibilityResult Reject(
        Rule rule,
        PredictionPrecision precision,
        EvidenceCode evidenceCode) => new(
            rule.Decision,
            rule.RuleId,
            rule.AllowedActs,
            precision,
            evidenceCode,
            EventCandidateEligibilityKind.StaticEligible);

    private static IReadOnlyDictionary<string, Rule> BuildStable107Rules()
    {
        var rules = NewRuleDictionary();
        AddFullActRules(rules);
        AddReplacementOnlyRule(rules);
        return rules;
    }

    private static IReadOnlyDictionary<string, Rule> BuildBeta110Rules()
    {
        var rules = NewRuleDictionary();
        // Preserve the existing Beta110 source contract: only pure Act predicates
        // were audited there. Beta111 receives the expanded mixed-predicate audit.
        AddActRule(rules, "BrainLeech", 1, 2);
        AddActRule(rules, "DollRoom", 2);
        AddActRule(rules, "PotionCourier", 2, 3);
        AddActRule(rules, "RoomFullOfCheese", 1, 2);
        AddActRule(rules, "Symbiote", 2, 3);
        AddReplacementOnlyRule(rules);
        return rules;
    }

    private static IReadOnlyDictionary<string, Rule> BuildBeta111Rules()
    {
        var rules = NewRuleDictionary();
        AddFullActRules(rules);
        AddReplacementOnlyRule(rules);
        return rules;
    }

    private static void AddFullActRules(Dictionary<string, Rule> rules)
    {
        AddActRule(rules, "BrainLeech", 1, 2);
        AddActRule(rules, "CrystalSphere", 2, 3);
        AddActRule(rules, "DollRoom", 2);
        AddActRule(rules, "FakeMerchant", 2, 3);
        AddActRule(rules, "PotionCourier", 2, 3);
        AddActRule(rules, "RanwidTheElder", 2, 3);
        AddActRule(rules, "RelicTrader", 2, 3);
        AddActRule(rules, "RoomFullOfCheese", 1, 2);
        AddActRule(rules, "StoneOfAllTime", 2);
        AddActRule(rules, "Symbiote", 2, 3);
        AddActRule(rules, "TeaMaster", 1, 2);
        AddActRule(rules, "TheLegendsWereTrue", 1);
        AddActRule(rules, "WelcomeToWongos", 2);
    }

    private static Dictionary<string, Rule> NewRuleDictionary() =>
        new(StringComparer.Ordinal);

    private static void AddActRule(Dictionary<string, Rule> rules, string entry, params int[] allowedActs) =>
        rules[Normalize(entry)] = new Rule(
            EventStaticEligibilityDecision.RejectByActIndex,
            "ActIndex:" + entry,
            Array.AsReadOnly(allowedActs));

    private static void AddReplacementOnlyRule(Dictionary<string, Rule> rules)
    {
        rules[Normalize("WarHistorianRepy")] = new Rule(
            EventStaticEligibilityDecision.RejectAlwaysDisallowed,
            "ReplacementOnly:WarHistorianRepy",
            Array.Empty<int>());
    }

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
