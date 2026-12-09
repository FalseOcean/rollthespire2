using RolltheSpire2.Core.Seed;
namespace RolltheSpire2.Search.FamilyExecution;

// Independent Party N CPU core. Query semantics remain owned by Production Exact.
internal static class NeowPartyReplay
{
    internal static readonly ulong RewardsHash = XxHash64.Hash("rewards"u8, 0);
    private static readonly ulong EventHash = XxHash64.Hash("NEOW"u8, 0);
    private static readonly ulong NicheHash = XxHash64.Hash("niche"u8, 0);
    private static readonly ulong TransformationsHash = XxHash64.Hash("transformations"u8, 0);
    private static readonly ulong PotionHash = XxHash64.Hash("combat_potion_generation"u8, 0);
    internal static NeowReplayObservation Observe(ulong root, NeowReplayPlan plan)
    {
        byte curse = ObserveCurse(root, plan, out var rng);
        return ObserveAfterCurse(root, plan, curse, rng);
    }

    internal static NeowReplayObservation ObserveAfterCurse(ulong root, NeowReplayPlan plan, byte curse, Beta110FastRng rng)
    {
        var authority = plan.Authority;
        Span<byte> positive = stackalloc byte[17];
        var identity = authority.Identity.ForCurse(curse);
        identity.FixedCandidates.CopyTo(positive);
        int count = identity.FixedCandidates.Length;
        foreach (var choice in identity.AppendChoices)
            positive[count++] = rng.NextBool() ? choice.TrueCandidate : choice.FalseCandidate;
        rng.UnstableShuffle(positive[..count], authority.RngSemantics);
        return CompleteObservation(root, plan, new(positive[0], positive[1], curse,
            Beta110FastRelicCatalog.InvalidId, Beta110FastRelicCatalog.InvalidId, default, true));
    }

    // Reuse the same slot's initial offers. Predicates can differ, so recompute
    // their masks and real Bones checkpoint instead of copying IdentityPass.
    internal static NeowReplayObservation CompleteObservation(ulong root, NeowReplayPlan plan, NeowReplayObservation offers)
    {
        var authority = plan.Authority;
        ulong top = Bit(offers.First) | Bit(offers.Second) | Bit(offers.Curse);
        bool pass = (plan.TopAny == 0 || (top & plan.TopAny) != 0) & ((top & plan.TopAll) == plan.TopAll) &
            ((top & plan.TopBan) == 0) & (plan.Selected == Beta110FastRelicCatalog.InvalidId || (top & Bit(plan.Selected)) != 0) &
            (!(plan.Bones || plan.RequireBones) || (top & Bit(Beta110FastRelicCatalog.NeowsBones)) != 0);
        byte first = Beta110FastRelicCatalog.InvalidId, second = first;
        var rewards = new Beta110FastRng(unchecked(root + (ulong)authority.PlayerSlotIndex + RewardsHash));
        if (plan.Bones)
        {
            Span<byte> pool = stackalloc byte[authority.BonesEligibleRelicIds.Length];
            authority.BonesEligibleRelicIds.CopyTo(pool);
            if (authority.UsesChildShuffle)
            {
                var nonCombat = new Beta110FastRng(unchecked(root + (ulong)authority.PlayerSlotIndex + NeowFamilyReplay.NonCombatHash));
                nonCombat.UnstableShuffle(pool, authority.RngSemantics);
            }
            else rewards.UnstableShuffle(pool);
            first = pool[0]; second = pool[1];
            ulong pair = Bit(first) | Bit(second);
            pass &= (plan.BonesAny == 0 || (pair & plan.BonesAny) != 0) & ((pair & plan.BonesAll) == plan.BonesAll) & ((pair & plan.BonesBan) == 0);
            if (plan.First != Beta110FastRelicCatalog.InvalidId && plan.Second != Beta110FastRelicCatalog.InvalidId)
                pass &= pair == (Bit(plan.First) | Bit(plan.Second));
        }
        return new(offers.First, offers.Second, offers.Curse, first, second, rewards, pass);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static byte ObserveCurse(ulong root, NeowReplayPlan plan, out Beta110FastRng rng)
    {
        var a = plan.Authority;
        rng = new Beta110FastRng(unchecked(root + (ulong)a.PlayerSlotIndex + EventHash));
        return a.EligibleCurseRelicIds[rng.NextInt(a.EligibleCurseRelicIds.Length)];
    }

    internal static bool Matches(ulong root, NeowReplayPlan plan)
    {
        return Matches(root, plan, Observe(root, plan));
    }

    internal static bool Matches(ulong root, NeowReplayPlan plan, NeowReplayObservation observation)
    {
        if (!observation.IdentityPass) return false;
        if (plan.StructuredConditions.Length == 0 && !plan.HasFinalCurseFastProjection) return true;
        if (!plan.Bones) return Route(root, plan, plan.Selected, Beta110FastRelicCatalog.InvalidId, observation.RewardsAfterBones);
        if (plan.First != Beta110FastRelicCatalog.InvalidId && plan.Second != Beta110FastRelicCatalog.InvalidId)
            return Route(root, plan, plan.First, plan.Second, observation.RewardsAfterBones);
        bool keep = Route(root, plan, observation.BonesFirst, observation.BonesSecond, observation.RewardsAfterBones);
        // Both party routes still execute. A survivor must not hide a fault in
        // the other pickup order.
        keep |= Route(root, plan, observation.BonesSecond, observation.BonesFirst, observation.RewardsAfterBones);
        return keep;
    }

    internal static IEnumerable<(byte First, byte Second)> Routes(NeowReplayPlan plan, NeowReplayObservation observation)
    {
        if (!plan.Bones) { yield return (plan.Selected, Beta110FastRelicCatalog.InvalidId); yield break; }
        byte a = observation.BonesFirst, b = observation.BonesSecond;
        if (plan.First != Beta110FastRelicCatalog.InvalidId && plan.Second != Beta110FastRelicCatalog.InvalidId)
        {
            if ((a == plan.First && b == plan.Second) || (b == plan.First && a == plan.Second)) yield return (plan.First, plan.Second);
            yield break;
        }
        yield return (a, b);
        yield return (b, a);
    }

    internal static bool Route(ulong root, NeowReplayPlan plan, byte first, byte second, Beta110FastRng afterBones)
    {
        if (!NeowLocalOperators.RequiredStructuredSourcesPresent(plan.StructuredConditions, first, second)) return false;
        int firstAdvance = plan.AuthoredUpgrades?.Advance(first, 255) ?? 0;
        int secondAdvance = plan.AuthoredUpgrades?.Advance(second, first) ?? 0;
        return PartyRoute(root, plan, first, second, afterBones, firstAdvance, secondAdvance);
    }

    private static bool RouteAtArrival(ulong root, NeowReplayPlan plan, byte first, byte second,
        Beta110FastRng afterBones, int nicheDraws, int potionDraws, int firstAdvance, int secondAdvance)
    {
        bool rewardsNeeded = plan.NeedsRewards;
        bool nicheNeeded = plan.NeedsNicheOrKaleidoscopePools;
        bool transformationsNeeded = plan.NeedsTransformations;
        bool potionsNeeded = plan.NeedsPotions;
        // Arrival and authored burns still consume their original streams, even
        // when no local predicate reads them. Observe's checkpoint is untouched.
        var rewards = plan.Bones ? afterBones
            : rewardsNeeded ? new Beta110FastRng(unchecked(root + (ulong)plan.Authority.PlayerSlotIndex + RewardsHash)) : default;
        var niche = nicheNeeded || nicheDraws > 0 || firstAdvance > 0 || secondAdvance > 0
            ? new Beta110FastRng(unchecked(root + NicheHash)) : default;
        var transformations = transformationsNeeded
            ? new Beta110FastRng(unchecked(root + (ulong)plan.Authority.PlayerSlotIndex + TransformationsHash)) : default;
        var potions = potionsNeeded || potionDraws > 0 ? new Beta110FastRng(unchecked(root + PotionHash)) : default;
        var nonCombat = plan.Authority.UsesChildShuffle
            ? NeowFamilyReplay.NonCombatRng(unchecked(root + (ulong)plan.Authority.PlayerSlotIndex), plan) : default;
        for (int i = 0; i < nicheDraws; i++) niche.NextInt(2);
        for (int i = 0; i < potionDraws; i++) potions.NextInt(2);
        Span<byte> matched = stackalloc byte[plan.StructuredConditions.Length]; matched.Clear();
        bool nonCombatUnknown = false;
        for (int pickup = 0; pickup < 2; pickup++)
        {
            byte relic = pickup == 0 ? first : second;
            if (relic == Beta110FastRelicCatalog.InvalidId) continue;
            if (nonCombatUnknown && relic is Beta110FastRelicCatalog.Kaleidoscope or Beta110FastRelicCatalog.PhialHolster)
            {
                for (int i = 0; i < plan.StructuredConditions.Length; i++)
                    if (plan.StructuredConditions[i].SourceRelicId == relic) matched[i] = 1;
            }
            else if (!NeowPartyOperators.ExecuteRelic(relic, true, plan, plan.Authority.EffectCatalog, rewardsNeeded, nicheNeeded,
                transformationsNeeded, potionsNeeded,
                ref rewards, ref niche, ref transformations, ref potions, ref nonCombat, matched))
                throw new InvalidOperationException("NFamilyContinuationAuthorityUnavailable");
            nonCombatUnknown |= NeowCapsuleNonCombatContinuation.IsUnknown(plan, relic);
            int advance = relic == first ? firstAdvance : secondAdvance;
            for (int i = 0; i < advance; i++) niche.NextInt(2);
        }
        bool allMatched = true;
        foreach (byte match in matched) allMatched &= match != 0;
        if (!allMatched) return false;
        if (plan.HasFinalCurseFastProjection)
        {
            if (nonCombatUnknown) return true;
            var pool = plan.Authority.EffectCatalog.GeneratedCurseIds;
            ushort curse = pool[(plan.Authority.UsesChildShuffle ? ref nonCombat : ref niche).NextInt(pool.Length)];
            bool curseMatches = true;
            foreach (ushort target in plan.RequiredFinalCurseIds) curseMatches &= target == curse;
            foreach (ushort target in plan.BannedFinalCurseIds) curseMatches &= target != curse;
            return curseMatches;
        }
        return true;
    }
    private static ulong Bit(byte id) => Beta110FastRelicCatalog.Bit(id);

    private static bool PartyRoute(ulong root, NeowReplayPlan plan, byte first, byte second,
        Beta110FastRng afterBones, int firstAdvance, int secondAdvance)
    {
        if ((firstAdvance < 0 || secondAdvance < 0) && plan.CapsuleUpgradeUpperBound < 0) return true;
        if (plan.SharedArrivals.Length == 0)
            return AtArrival(plan.SharedNicheDraws, plan.SharedPotionDraws);
        foreach (var arrival in plan.SharedArrivals)
            if (AtArrival(arrival.Niche, arrival.Potions)) return true;
        return false;

        bool AtArrival(int nicheDraws, int potionDraws)
        {
            for (int da = firstAdvance < 0 ? 0 : firstAdvance; da <= (firstAdvance < 0 ? plan.CapsuleUpgradeUpperBound : firstAdvance); da++)
            for (int db = secondAdvance < 0 ? 0 : secondAdvance; db <= (secondAdvance < 0 ? plan.CapsuleUpgradeUpperBound : secondAdvance); db++)
                if (RouteAtArrival(root, plan, first, second, afterBones, nicheDraws, potionDraws, da, db)) return true;
            return false;
        }
    }
}
