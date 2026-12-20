using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Presentation.Localization;

namespace RolltheSpire2.Presentation.Ui1;

internal static class ReplayAssumptionPresentation
{
    // Keep technical provenance in facts and feedback. A default generator
    // used with the captured inputs does not need a compatibility warning.
    // Search verdicts and missing inputs have separate presentation rules.
    internal static string AnalysisPremises(string? causes) =>
        string.IsNullOrEmpty(causes) ? "" : string.Join("|", causes
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(cause => cause.Split(':', 2)[0] is not (
                "RoomGenerationMethodPatched" or "RelicInitializationMethodPatched" or
                "StandardAncientOptionGenerator" or "StandardNeowOfferRules" or
                "StandardRewardCardSelection" or Beta111MerchantColorlessAuthority.StandardRulesAssumption)));

    internal static string Describe(IUiTextProvider text, string causes)
    {
        var labels = causes.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(cause => cause.Split(':', 2)[0] switch
            {
                "NoAdditionalEventRemovals" => "event_removals",
                "StandardAncientOptionGenerator" => "ancient_options",
                "RoomGenerationMethodPatched" => "rooms",
                "RelicInitializationMethodPatched" => "bags",
                "StandardNeowOfferPool" => "offer_pool",
                "AdditionalNeowOptions" => "extra_neow",
                "StandardRewardCardSelection" => "reward_card_selection",
                "StandardNeowOfferRules" => "offer_rules",
                Beta111MerchantColorlessAuthority.StandardRulesAssumption => "shop_colorless_rules",
                Beta111MerchantColorlessAuthority.StandardLayoutAssumption => "shop_colorless_layout",
                Beta111MerchantColorlessAuthority.CapturedOrderAssumption => "shop_colorless_order",
                "UnresolvedEligibilityIncluded" => "eligibility",
                "UnknownHookOrModifier" or "StandardRunRules" => "setup",
                _ => "model"
            }).Distinct().Select(key => text.Get("predictor.analysis.premise." + key));
        return string.Join(text.Get("predictor.analysis.separator"), labels);
    }
}
