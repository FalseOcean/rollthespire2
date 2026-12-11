namespace RolltheSpire2.Presentation.Localization;

internal static class PlayerIssueText
{
    internal static string SearchStopped(IUiTextProvider text, Search.Contracts.SearchProgressSnapshot progress)
    {
        if (progress.FailureCode.StartsWith("SearchRecoveryCapacityReached:", StringComparison.Ordinal))
            return text.Get("workflow.recovery_capacity");
        if (progress.FailureCode.StartsWith(Search.FamilyExecution.GpuSeedHashMismatch.Code, StringComparison.Ordinal))
            return text.Get("issues.gpu_seed_hash_failed");
        var domain = FilterDomain(progress.FailedFilter);
        return domain is null ? text.Get("issues.search_failed") : text.Format("issues.search_filter_stopped", text.Get(domain));
    }

    internal static string SearchStoppedDetail(IUiTextProvider text, Search.Contracts.SearchProgressSnapshot progress)
    {
        if (progress.FailureCode.StartsWith("SearchRecoveryCapacityReached:", StringComparison.Ordinal))
            return NoticeDetail(text, "workflow.recovery_capacity");
        if (progress.FailureCode.StartsWith(Search.FamilyExecution.GpuSeedHashMismatch.Code, StringComparison.Ordinal))
            return NoticeDetail(text, "issues.gpu_seed_hash_failed");
        if (progress.GpuDeviceReleased) return NoticeDetail(text, "issues.gpu_device_released");
        var domain = FilterDomain(progress.FailedFilter);
        return domain is null ? NoticeDetail(text, "issues.search_failed") :
            text.Format("issues.search_filter_stopped.detail", text.Get(domain));
    }

    private static string? FilterDomain(string? filter) => filter switch
    {
        "N.Neow" => "query.domain.neow", "R.Relic" => "query.domain.relics",
        "A.AncientOption" => "query.domain.ancients", "C.CombatReward" => "workflow.family.c",
        "E.EventResult" => "query.domain.events", "M.StandardMap" => "query.domain.map",
        "S.MerchantShopColorless" => "query.domain.shop", "T.TransformationAggregate" => "query.domain.transform",
        "V.VariantOpening" => "workflow.family.v", "W.World" => "workflow.family.w",
        _ => null
    };

    internal static string Notice(IUiTextProvider text, string key) =>
        text.TryGet(key, out string message) ? message : text.Get("issues.unknown");

    internal static string NoticeDetail(IUiTextProvider text, string key) =>
        text.TryGet(key + ".detail", out string detail) ? detail : text.Get("issues.report_detail");
}
