using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Ui.Components;

/// <summary>Read the recorded Exact rejection only. Never infer a verdict
/// from a diagnostic, a replay estimate or the current editor contents.</summary>
internal static class SearchMismatchText
{
    private const string Prefix = "workflow.mismatch.";

    internal static string Describe(IUiTextProvider text, string? issue)
    {
        var lines = (issue ?? "").Split('\n', 16, StringSplitOptions.TrimEntries);
        string? seat = null;
        List<string> examples = [];
        const string marker = ";disposition=NoMatch;reason=";
        foreach (string line in lines.Skip(1))
        {
            if (line.StartsWith("source=P", StringComparison.Ordinal))
            {
                int end = line.IndexOf(";character=", StringComparison.Ordinal);
                if (end > 7 && Seat(line[7..end])) seat = line[7..end];
                continue;
            }
            if (examples.Count >= 3 || !line.StartsWith("route=", StringComparison.Ordinal)) continue;
            int start = line.LastIndexOf(marker, StringComparison.Ordinal);
            if (start <= 6) continue;
            string? detail = Reason(text, line[(start + marker.Length)..], branch: true);
            if (detail is null) continue;
            if (lines[0] == "Party.NoJointOpeningWitness")
            {
                string route = line[6..start];
                int slash = route.IndexOf('/');
                if (slash > 0 && Seat(route[..slash])) detail = route[..slash] + " · " + detail;
            }
            if (!examples.Contains(detail)) examples.Add(detail);
        }

        string headline = Reason(text, lines[0]) ?? text.Get(Prefix + (examples.Count > 0 ? "samples_only" : "unknown"));
        if (seat is not null) headline = seat + " · " + headline;
        if (examples.Count == 0 && lines[0] is "NoOpeningRouteMatched" or "NoNormalCombatRewardRouteMatched" or
            "Party.NoJointOpeningWitness" or "Party.N.NoJointWitness")
            return headline + " " + text.Get(Prefix + "no_samples");
        // Rejections are bounded first failures, never an exhaustive list or
        // evidence that every opening failed the same predicate.
        return headline + string.Concat(examples.Select(example => "\n" + text.Format(Prefix + "branch", example)));
    }

    private static bool Seat(string value) => value.Length == 2 && value[0] == 'P' && value[1] is >= '1' and <= '4';

    private static bool Number(string value, string prefix, out int number)
    {
        number = 0;
        return value.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(value.AsSpan(prefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out number) && number > 0;
    }

    private static string? Reason(IUiTextProvider text, string reason, bool branch = false)
    {
        if (reason.Length > 3 && reason[2] == '.' && Seat(reason[..2]))
            return Predicate(text, reason[3..], branch) is { } personal ? reason[..2] + " · " + personal : null;
        return Predicate(text, reason, branch);
    }

    private static string? Predicate(IUiTextProvider text, string reason, bool branch)
    {
        string[] parts = reason.Split(':', 4);
        string code = parts[0];
        // Party Exact evaluates one concrete opening at a time. "All" inside
        // a rejected child applies only to that choice, even in older records.
        if (branch && code == "AllOpeningsChangeCombatRewards") return text.Get(Prefix + "changes_rewards");
        if (branch && code is "NoOpeningRouteMatched" or "NoNormalCombatRewardRouteMatched")
            return text.Get(Prefix + "branch_rejected");
        if (code == "SavedRequiredCardMissing") return text.Get("issues.saved_query_card_missing");
        if (code == "SavedRequiredContentMissing") return text.Get("issues.saved_query_content_missing");
        if (code == "AllOpeningsChangeCombatRewards") return text.Get("workflow.reward_opening_all_changed");
        if (Number(code, "TreasureRelics.TargetMismatch.Slot", out int target))
            return text.Format(Prefix + "treasure", target);

        ModelKey? missing = code switch
        {
            "SmallCapsuleMissingFromRoute" => BaseGameModelKeys.Relics.SmallCapsule,
            "LargeCapsuleMissingFromRoute" => BaseGameModelKeys.Relics.LargeCapsule,
            "WhetstoneMissingFromCapsule" => BaseGameModelKeys.OrdinaryRelics.Whetstone,
            "WarPaintMissingFromCapsule" => BaseGameModelKeys.OrdinaryRelics.WarPaint,
            _ => null
        };
        if (missing is { } item)
        {
            string name = RuntimeGameContentNameResolver.Create(text.LanguageCode).Resolve(item, GameContentKind.Relic);
            return text.Format(Prefix + (code.EndsWith("FromCapsule", StringComparison.Ordinal)
                ? "capsule_missing" : "opening_missing"), name);
        }

        string? key = code switch
        {
            "NoOpeningRouteMatched" => "opening",
            "Party.NoJointOpeningWitness" or "Party.N.NoJointWitness" => "joint",
            "NoNormalCombatRewardRouteMatched" => "combat",
            "SelectedNeowRouteRelicMissing" or "TransformationAggregate.OpeningNotOffered" or "NeowRequiredRelicMissing" => "missing",
            "Party.InitialOffers" or "NeowIdentityFilterRejectedColdPath" or "Act1NeowOptionFilterRejected" => "offers",
            "NeowOfferWhitelistRejected" => "whitelist",
            "NeowsBonesRouteRequired" or "BonesRelicsRequireBonesRoute" or "FinalCurseRequiresBonesRoute" or
                "ValidationPresetRequiresBonesRoute" or "BonesOfferMissing" => "bones",
            "BonesRelicFilterRejected" or "BonesOfferedRelicTargetsMismatch" or "TransformationAggregate.BonesPairNotOffered" or
                "TransformationAggregate.NeowPairMismatch" => "pair",
            "BonesAcquisitionOrderMismatch" or "TransformationAggregate.NeowOrderMismatch" => "order",
            "GroupedCapsuleRequiresBonesSmallLargeRoute" or "GroupedCapsuleSourceMissing" => "capsules",
            "CapsuleContainedRelicFilterRejected" or "GroupedCapsuleMultisetMismatch" => "contents",
            "RequiredFinalCurseMismatch" or "BannedFinalCurse" or "FinalCurseStructuredMismatch" => "curse",
            "OptionalChoiceCommitmentConflict" or "OptionalChoiceCommitmentMismatch" or
                "TransformationAggregate.NeowCommitmentMismatch" => "commitment",
            "StructuredEffectSourceNotOnRoute" or "StructuredEffectSourceMissing" or
                "StructuredEffectGroupMissing" or "EffectOutputSourceMissing" => "source",
            "ExactSingleOutputMismatch" or "UnorderedOutputTargetsMismatch" or "IndependentOfferGroupTargetMissing" or
                "IndependentOfferGroupTargetsMismatch" or "EffectOutputFilterRejected" => "output",
            "KaleidoscopeExactOrderTargetsMismatch" => "kaleidoscope",
            "ScrollBoxesCompositionRarityMismatch" or "ScrollBoxesBundleCompositionMismatch" or
                "ScrollBoxesTripleClawMissing" => "scroll",
            "PartyTreasure.NotOffered" => "chest",
            "TreasureRelics.FirstEncounterSuppressed" => "suppressed",
            "FirstActUnknownEventPrefix.NonEventEncounter" => "events",
            "FirstActUnknownMonsterPrefix.NonMonsterEncounter" => "monsters",
            "UnknownRoomPrefix.EventMonsterConflict" => "conflict",
            "NoEligiblePinnedRewardRoute" or "RewardRouteNotEligibleForOpening" => "eligible",
            "RewardConditionRejected" or "CustomRun.CombatRewardRejected" => "reward",
            "CombatCardRewardSequenceRejected" => "cards",
            "CombatPotionRewardSequenceRejected" => "potions",
            "CombatRelicRewardSequenceRejected" => "relics",
            "CombatCardExclusion.Hit" => "excluded",
            "CombatCardCollection.OutsideWhitelist" => "outside",
            "CombatCardCollection.NoMemberOffered" => "none",
            "CustomRun.OpeningCardMinimaRejected" => "custom",
            "CustomRun.NoOpeningAward" or "CustomRun.OpeningSourceAbsent" => "custom_source",
            "CustomRun.EventInitialBasicsRemoved" => "basics",
            "CustomRun.DarvPandoraUnavailable" => "pandora",
            "MorphicGrove.ContainsRejected" => "grove",
            "CrystalSphere.TargetOutsidePremisePool" => "sphere",
            "MerchantPotion.Rejected" or "MerchantPotion.Unavailable" => "shop_potion",
            "MerchantRelic.Rejected" or "RelicShopSequenceRejected" => "shop_relic",
            "MerchantColorlessConditionRejected" or "MerchantColorlessSequenceRejected" => "shop_colorless",
            "RelicSequenceConditionRejected" => "sequence",
            "EventSequenceConditionRejected" or "EventSequenceSlotRejected" => "event",
            "EventResultConditionRejected" or "EventResult.OpportunityRejected" or
                "EventResult.WhitelistRejected" => "event_result",
            "EventResult.TrialCaseNotNondescript" or "TransformationAggregate.TrialCaseNotNondescript" => "trial",
            "TransformationAggregate.AllRoutesRejected" or "TransformationAggregate.PredicateRejected" or
                "TransformationAggregate.OutputCountMismatch" => "transform",
            "TransformationAggregate.NoProvenSharedOpeningRoute" or "TransformationAggregate.NoSharedOpeningRoute" => "shared",
            "StandardMap.PredicateRejected" => "map",
            "StandardMap.RouteSequenceRejected" => "path",
            "ElitePrefixResearch.AllPathsRejected" => "elite",
            "EncounterQueue.VariantMismatch" or "EncounterQueue.PositionAbsent" or
                "EncounterQueue.OutsideAllowedSet" => "encounter",
            "BossFilterRejected" or "BossOrdinalFilterRejected" or "VariantBossRejected" or
                "VariantBossBranchesRejected" => "boss",
            "Party.InitialWorldPredicate" or "VariantParentRejected" => "world",
            "Party.SecondBossAbsent" => "second",
            "AncientIdentityFilterRejected" or "AncientBranchIdentityRejected" => "ancient",
            "AncientOptionFilterRejected" or "AncientBranchOptionAnyRejected" => "ancient_options",
            "AncientBranchSeaGlassOptionMissing" or "AncientBranchSeaGlassTargetRejected" or
                "SeaGlassTargetFilterRejected" => "glass",
            "FishingRodDrawResearch.DrawsRejected" => "draw",
            "Party.InitialPredicate" => "initial",
            "EventSequenceEpochExcluded" => "locked",
            _ => null
        };
        if (key is null) return null;
        string detail = text.Get(Prefix + key);
        if (parts.Length < 2) return detail;

        if (key is "missing" or "chest" && parts is [_, "RELIC", { Length: > 0 and <= 128 } entry])
        {
            string relic = RuntimeGameContentNameResolver.Create(text.LanguageCode)
                .Resolve(new ModelKey("RELIC", entry), GameContentKind.Relic);
            return text.Format(Prefix + (key == "missing" ? "missing_relic" : "chest_target"), relic);
        }
        if (code is "Party.InitialOffers" or "CustomRun.OpeningCardMinimaRejected" && Seat(parts[1]))
            return parts[1] + " · " + detail;
        if (code == "MerchantColorlessConditionRejected" && Number(parts[1], "", out int merchant))
            return text.Format(Prefix + "merchant", merchant, detail);
        if (key is "excluded" or "outside" && Number(parts[1], "Battle", out int battle))
        {
            if (parts is [_, _, "CARD", { Length: > 0 and <= 128 } card])
                detail += " · " + RuntimeGameContentNameResolver.Create(text.LanguageCode)
                    .Resolve(new ModelKey("CARD", card), GameContentKind.Card);
            return text.Format(Prefix + "battle", battle, detail);
        }
        if (Number(parts[1], "Act", out int act))
        {
            if (code == "EventSequenceSlotRejected" && parts.Length > 2 && Number(parts[2], "", out int position))
                detail = text.Format(Prefix + "position", position);
            if (key == "boss" && parts.Length > 2 && Number(parts[2], "Ordinal", out int ordinal))
                detail = text.Format(Prefix + "boss_position", ordinal);
            return text.Format(Prefix + "act", act, detail);
        }
        return detail;
    }
}
