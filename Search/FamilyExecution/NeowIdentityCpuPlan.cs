namespace RolltheSpire2.Search.FamilyExecution;

// N-owned identity-only realization. No continuation is exported: R replays its
// own prerequisites. Only the identities required at the end of the shuffle are tracked.
internal sealed class NeowIdentityCpuPlan
{
    private readonly NeowReplayPlan _plan;
    private readonly NeowBonesTargets _targets;
    private readonly bool _impossible;
    internal bool FixedPair => _targets.IsPair;
    internal double Survival => _impossible ? 0 : _targets.Survival(_plan.Authority.BonesEligibleRelicIds.Length);

    private NeowIdentityCpuPlan(NeowReplayPlan plan, NeowBonesTargets targets, bool impossible)
    {
        _plan = plan;
        _targets = targets;
        _impossible = impossible;
    }

    internal static NeowIdentityCpuPlan? TryCompile(NeowReplayPlan plan)
    {
        ulong bones = Beta110FastRelicCatalog.Bit(Beta110FastRelicCatalog.NeowsBones);
        if (!plan.AuditedIdentityReplay || !plan.Bones || plan.Selected != Beta110FastRelicCatalog.NeowsBones ||
            plan.StructuredConditions.Length != 0 || plan.HasFinalCurseFastProjection || plan.ExactOnly.Length != 0 ||
            (plan.TopAny & ~bones) != 0 || (plan.TopAll & ~bones) != 0 || plan.TopBan != 0 ||
            !plan.Authority.IdentityAuthorityExact || NeowBonesTargets.Find(plan) is not { } targets ||
            NeowIdentityOfferFacts.IsPositiveCandidate(Beta110FastRelicCatalog.NeowsBones)) return null;
        // With just one target, another required or banned identity may
        // still depend on the unknown partner. Ordinary replay owns that case.
        bool needsOther = plan.BonesAny != 0 && (plan.BonesAny & targets.Required) == 0;
        if (!targets.IsPair && (needsOther || plan.BonesBan != 0 || plan.First != Beta110FastRelicCatalog.InvalidId ||
            plan.Second != Beta110FastRelicCatalog.InvalidId)) return null;
        return new(plan, targets, needsOther || (plan.BonesBan & targets.Required) != 0);
    }

    internal bool Matches(ulong root)
    {
        if (_impossible) return false;
        var authority = _plan.Authority;
        ulong playerRoot = unchecked(root + (ulong)authority.PlayerSlotIndex);
        if (_plan.FirstCurse(root) != Beta110FastRelicCatalog.NeowsBones) return false;
        return _targets.Survives(playerRoot, authority.UsesChildShuffle, authority.BonesEligibleRelicIds.Length);
    }
}
