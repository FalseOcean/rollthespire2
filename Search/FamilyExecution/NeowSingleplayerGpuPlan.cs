using RolltheSpire2.Core.Seed;
namespace RolltheSpire2.Search.FamilyExecution;

// Singleplayer GPU admission and immutable parameter packing.
internal static class NeowSingleplayerGpuPlan
{
    internal static bool TryCreate(NeowReplayPlan plan, out NeowFamilyGpuPlan? gpu, out string issue)
    {
        gpu = null; issue = "";
        var a = plan.Authority; var c = a.EffectCatalog;
        plan.ValidateExecutionScope();
        if (a.PlayersCount != 1 || a.PlayerSlotIndex != 0) throw new InvalidOperationException("N.SingleplayerGpuScope");
        if (a.EligibleCurseRelicIds.Length > 10 || a.BonesEligibleRelicIds.Length > 64 || c.OtherCharacterPools.Length > 16)
        { issue = "DonorLocalArrayCapacity"; return false; }
        bool rewards = plan.NeedsRewards;
        bool niche = plan.NeedsNicheOrKaleidoscopePools;
        bool transform = plan.NeedsTransformations;
        bool potion = plan.NeedsPotions;
        // Require only pools read by a possible acquired source. Direct local
        // predicates must not depend on unrelated card/transform/potion authority.
        byte[] sources = !plan.Bones ? [plan.Selected] : plan.First != 255 && plan.Second != 255
            ? [plan.First, plan.Second] : a.BonesEligibleRelicIds.Where(id =>
                (plan.BonesBan & Beta110FastRelicCatalog.Bit(id)) == 0 &&
                (System.Numerics.BitOperations.PopCount(plan.BonesAll) != 2 ||
                    (plan.BonesAll & Beta110FastRelicCatalog.Bit(id)) != 0)).ToArray();
        foreach (byte source in sources)
        {
            bool ready = source switch
            {
                Beta110FastRelicCatalog.ArcaneScroll when rewards => c.CharacterRewardAuthorityExact && c.CharacterRewardPool.Rare.Length > 0,
                Beta110FastRelicCatalog.HeftyTablet when rewards => c.CharacterRewardAuthorityExact && c.CharacterRewardPool.Rare.Length >= 3,
                Beta110FastRelicCatalog.LeadPaperweight when rewards => c.ColorlessRewardAuthorityExact && c.ColorlessRewardPool.TotalCount >= 2,
                Beta110FastRelicCatalog.LostCoffer when rewards => c.CharacterRewardAuthorityExact && c.CharacterRewardPool.TotalCount >= 3 && c.PotionAuthorityExact && c.PotionPool.HasAtLeastPerRarity(1),
                Beta110FastRelicCatalog.ScrollBoxes when rewards => c.CharacterCardAuthorityExact && c.CharacterRewardPool.Common.Length >= 4 && c.CharacterRewardPool.Uncommon.Length >= 2,
                Beta110FastRelicCatalog.Kaleidoscope when rewards || niche => c.OtherCharacterCardAuthorityExact && c.OtherCharacterPools.Length >= 3 &&
                    (!rewards || c.OtherCharacterPools.All(pool => pool.TotalCount > 0)),
                Beta110FastRelicCatalog.NewLeaf when (a.UsesChildShuffle ? transform : niche) => c.NewLeafTransformAuthorityExact && c.NewLeafTransformPool.Length > 0,
                Beta110FastRelicCatalog.LeafyPoultice when transform => c.LeafyTransformAuthorityExact && c.LeafyStrikeTransformPool.Length > 0 && c.LeafyDefendTransformPool.Length > 0,
                Beta110FastRelicCatalog.PhialHolster when potion => c.PotionAuthorityExact && c.PotionPool.HasAtLeastPerRarity(2),
                _ => true
            };
            if (!ready) { issue = "DonorContinuationAuthorityUnavailable:Source" + source; return false; }
        }
        uint[] continuationData = plan.CapsuleNicheContinuation?.Pack() ?? [];
        int continuationOffset = 32 * 5 + (plan.AuthoredUpgrades is null ? 0 : 66);
        var rows = new uint[continuationOffset + continuationData.Length];
        continuationData.CopyTo(rows,continuationOffset);
        if (plan.AuthoredUpgrades is { } upgrades)
            for (int i = 0; i < upgrades.Advances.Length; i++) rows[160 + i] = unchecked((uint)upgrades.Advances[i]);
        for (int i = 0; i < 32; i++) { rows[i * 5 + 1] = rows[i * 5 + 2] = rows[i * 5 + 3] = uint.MaxValue; }
        foreach (var group in plan.StructuredConditions.GroupBy(x => x.SourceRelicId))
        {
            int o = group.Key * 5; var conditions = group.ToArray();
            if (conditions.Length > 1 && group.Key is not Beta110FastRelicCatalog.LostCoffer and not Beta110FastRelicCatalog.ScrollBoxes)
            { issue = "DonorMultipleLocalPredicates"; return false; }
            rows[o + 4] = 0x80000000;
            foreach (var condition in conditions)
            {
                if (group.Key == Beta110FastRelicCatalog.LostCoffer)
                {
                    bool card = condition.Kind == Beta110FastStructuredConditionKind.LostCofferCardOffer;
                    int slot = o + (card ? 1 : 2);
                    if (rows[slot] != uint.MaxValue) { issue = "DonorMultipleLostCofferTargets"; return false; }
                    rows[slot] = condition.Target0; rows[o] |= card ? 1u : 2u;
                }
                else if (condition.Kind == Beta110FastStructuredConditionKind.ScrollBoxesTripleClaw) rows[o + 4] |= 2;
                else
                {
                    if (rows[o] != 0) { issue = "DonorMultipleScrollTargets"; return false; }
                    rows[o] = condition.TargetCount; rows[o + 1] = condition.Target0;
                    rows[o + 2] = condition.Target1; rows[o + 3] = condition.Target2;
                    if (condition.OrderedKaleidoscope)
                    {
                        rows[o + 4] |= 4;
                        rows[o + 1] = condition.KaleidoscopeFirstTarget == Beta110FastDenseId.Invalid ? uint.MaxValue : condition.KaleidoscopeFirstTarget;
                        rows[o + 2] = condition.KaleidoscopeSecondTarget == Beta110FastDenseId.Invalid ? uint.MaxValue : condition.KaleidoscopeSecondTarget;
                    }
                    if (group.Key == Beta110FastRelicCatalog.ScrollBoxes) rows[o + 4] |= 1;
                }
            }
        }
        uint[] meta = new uint[85 + plan.StructuredConditions.Length];
        meta[5] = 0; meta[6] = 1; meta[7] = (uint)a.Ascension;
        meta[8] = (uint)a.BonesEligibleRelicIds.Length; meta[9] = (uint)c.OtherCharacterPools.Length;
        meta[12] = plan.First; meta[13] = plan.Second;
        meta[NeowCapsuleRarityGate.GpuMetadataIndex] = plan.HasCapsuleRarityGate ? 1u : 0u;
        // Adopt P9's immutable first-draw proof. A top-only acceptance skips
        // positives, never the independent Bones/local continuation below it.
        var topGate = NeowNumericCompilation.BuildCurseFirstDrawGateP9(a,
            plan.TopAny, plan.TopAll, plan.TopBan, plan.Selected == 255 ? 0 : Beta110FastRelicCatalog.Bit(plan.Selected),
            plan.RequireBones || plan.Bones, false, false);
        meta[68] = topGate.AcceptedCurseOrdinalMask; meta[69] = topGate.RejectedCurseOrdinalMask;
        // P2 tracks the two required identities instead of a complete Bones array.
        // A proved pair also supplies both local continuation sources.
        ulong requiredPair = plan.BonesAll;
        if (plan.First != 255 && plan.Second != 255)
            requiredPair |= Beta110FastRelicCatalog.Bit(plan.First) | Beta110FastRelicCatalog.Bit(plan.Second);
        byte[] tracked = a.BonesEligibleRelicIds.Where(id => (requiredPair & Beta110FastRelicCatalog.Bit(id)) != 0).ToArray();
        int bonesOrdinal = Array.IndexOf(a.EligibleCurseRelicIds, Beta110FastRelicCatalog.NeowsBones);
        bool bonesFirstDraw = bonesOrdinal >= 0 && topGate.AcceptedCurseOrdinalMask == (1u << bonesOrdinal) &&
            (topGate.AcceptedCurseOrdinalMask | topGate.RejectedCurseOrdinalMask) == (1u << a.EligibleCurseRelicIds.Length) - 1u;
        if (plan.Bones && System.Numerics.BitOperations.PopCount(requiredPair) == 2 && tracked.Length == 2)
        {
            meta[67] = 1;
            meta[25] = (uint)Array.IndexOf(a.BonesEligibleRelicIds, tracked[0]);
            meta[26] = (uint)Array.IndexOf(a.BonesEligibleRelicIds, tracked[1]);
            meta[27] = tracked[0]; meta[28] = tracked[1];
            // Tiny synthetic/unusual pools are dense at the pair checkpoint;
            // use the full-capacity fused physical instead of predictable overflow.
            if (a.BonesEligibleRelicIds.Length >= 16 && bonesFirstDraw)
                meta[66] = 1;
        }
        // A single required identity proves no partner. Compact references to the
        // Bones entry checkpoint, then replay its actual pair only for survivors.
        ulong singleRequired = plan.BonesAll != 0 ? plan.BonesAll : plan.BonesAny;
        if (plan.Bones && bonesFirstDraw && a.UsesChildShuffle && plan.AuditedModern113IdentityReplay &&
            a.BonesEligibleRelicIds.Length >= 2 && a.EligibleCurseRelicIds.Length >= 5 &&
            System.Numerics.BitOperations.PopCount(singleRequired) == 1 &&
            (plan.BonesAny == 0 || (plan.BonesAny & singleRequired) != 0) && plan.BonesBan == 0 &&
            plan.First == 255 && plan.Second == 255 &&
            (!plan.HasFinalCurseFastProjection || plan.EnabledDomains == Beta110FastDomain.FinalCurse && plan.StructuredConditions.Length == 0))
        {
            int id = System.Numerics.BitOperations.TrailingZeroCount(singleRequired);
            int pos = Array.IndexOf(a.BonesEligibleRelicIds, (byte)id);
            if (pos >= 0 && Array.LastIndexOf(a.BonesEligibleRelicIds, (byte)id) == pos)
            {
                meta[66] = 2;
                meta[25] = (uint)pos;
            }
        }
        void U64(int at, ulong value) { meta[at] = (uint)value; meta[at + 1] = (uint)(value >> 32); }
        U64(31, XxHash64.Hash("NEOW"u8, 0)); U64(33, NeowSingleplayerReplay.RewardsHash);
        U64(35, XxHash64.Hash("niche"u8, 0)); U64(37, XxHash64.Hash("transformations"u8, 0));
        U64(62, XxHash64.Hash("combat_potion_generation"u8, 0));
        U64(54, NeowFamilyReplay.NonCombatHash);
        meta[39] = (uint)a.EligibleCurseRelicIds.Length;
        U64(40, plan.TopAny); U64(42, plan.TopAll); U64(44, plan.TopBan);
        U64(46, plan.Selected == 255 ? 0 : Beta110FastRelicCatalog.Bit(plan.Selected));
        U64(48, plan.BonesAny); U64(50, plan.BonesAll); U64(52, plan.BonesBan);
        meta[56] = (plan.RequireBones ? 1u : 0) | (plan.Bones ? 2u : 0) | (a.AllCharacterCardPoolsUnlocked ? 4u : 0) |
            (a.ScrollBoxesAllowed ? 8u : 0) | (a.UsesDefectScrollBoxesRule ? 32u : 0) | (a.UsesChildShuffle ? 64u : 0);
        meta[NeowCapsuleNonCombatContinuation.GpuMetadataIndex] = plan.CapsulesWithKnownZeroNonCombatAdvance;
        meta[NeowCapsuleNonCombatContinuation.GpuSmallAdvancesIndex] = plan.SmallCapsuleNonCombatAdvances;
        meta[NeowCapsuleNonCombatContinuation.GpuLargeAdvancesIndex] = plan.LargeCapsuleNonCombatAdvances;
        meta[NeowCapsuleNonCombatContinuation.GpuDualAdvancesIndex] = plan.DualCapsuleNonCombatAdvances;
        meta[58] = (uint)c.LeafyStrikeTransformPool.Length; meta[59] = meta[60] = (uint)c.LeafyDefendTransformPool.Length;
        meta[61] = (uint)c.NewLeafTransformPool.Length;
        for (int i = 0; i < a.EligibleCurseRelicIds.Length; i++) meta[71 + i] = a.EligibleCurseRelicIds[i];
        meta[81] = plan.Selected; meta[82] = (rewards ? 1u : 0) | (niche ? 2u : 0) | (transform ? 4u : 0) | (potion ? 8u : 0);
        meta[83] = plan.HasFinalCurseFastProjection ? 1u : 0; meta[84] = (uint)plan.StructuredConditions.Length;
        for (int i = 0; i < plan.StructuredConditions.Length; i++) meta[85 + i] = plan.StructuredConditions[i].SourceRelicId;
        Beta110FastStructuredCondition[] leafy = plan.StructuredConditions.Where(x =>
            x.SourceRelicId == Beta110FastRelicCatalog.LeafyPoultice &&
            x.Kind == Beta110FastStructuredConditionKind.LeafyPoulticeTransforms).ToArray();
        bool fixedLeafyFirst = plan.Bones && plan.First == Beta110FastRelicCatalog.LeafyPoultice &&
            plan.Second != Beta110FastRelicCatalog.InvalidId && plan.Second != plan.First;
        ulong leafyGolden = Beta110FastRelicCatalog.Bit(Beta110FastRelicCatalog.LeafyPoultice) |
            Beta110FastRelicCatalog.Bit(Beta110FastRelicCatalog.GoldenPearl);
        bool exactLeafyGoldenPair = plan.Bones && requiredPair == leafyGolden;
        bool routeSafe = !plan.Bones
            ? plan.Selected == Beta110FastRelicCatalog.LeafyPoultice
            : plan.LeafyBonesInitialTransformInvariant || fixedLeafyFirst || exactLeafyGoldenPair;
        // Transformations is root-derived, but Exact transforms the current first
        // basic Strike/Defend. Bones can hoist only when the captured same-source
        // starter multiplicity survives every mapped vanilla companion, or for
        // a direct Leafy-first / proven deck-neutral GoldenPearl route.
        // 1/1024 is a private physical heuristic, not semantic probability authority.
        if (plan.ModernTransformGate is null && c.LeafyTransformAuthorityExact && leafy.Length == 1 && leafy[0].TargetCount == 2 && routeSafe)
        {
            long matching = 0;
            foreach (ushort strike in c.LeafyStrikeTransformPool)
            foreach (ushort defend in c.LeafyDefendTransformPool)
                if ((strike == leafy[0].Target0 && defend == leafy[0].Target1) ||
                    (strike == leafy[0].Target1 && defend == leafy[0].Target0)) matching++;
            long outcomes = (long)c.LeafyStrikeTransformPool.Length * c.LeafyDefendTransformPool.Length;
            if (matching > 0 && matching * 1024 <= outcomes) meta[70] = 1;
        }
        // Retain the donor card/potion/curse layout, omitting every Relic Bag field.
        int trailer = 20 + c.OtherCharacterPools.Length * 6;
        uint[] poolMeta = new uint[trailer + 15]; var cards = new List<uint>();
        void Append(ushort[] ids, int index) { poolMeta[index] = (uint)cards.Count; poolMeta[index + 1] = (uint)ids.Length; cards.AddRange(ids.Select(x => (uint)x)); }
        void Pool(Beta110FastCardPool pool, int index) { Append(pool.Common, index); Append(pool.Uncommon, index + 2); Append(pool.Rare, index + 4); }
        Pool(c.CharacterRewardPool, 0); Pool(c.ColorlessRewardPool, 6);
        Append(c.PotionPool.Common, 12); Append(c.PotionPool.Uncommon, 14); Append(c.PotionPool.Rare, 16); Append(c.PotionPool.AllAllowed, 18);
        for (int i = 0; i < c.OtherCharacterPools.Length; i++) Pool(c.OtherCharacterPools[i], 20 + i * 6);
        Append(plan.RequiredFinalCurseIds, trailer + 6); Append(plan.BannedFinalCurseIds, trailer + 8);
        Append(c.GeneratedCurseIds, trailer + 12);
        rows = NeowLocalObservationPacking.Apply(plan, sources, meta, rows);
        int companionOffset = -1;
        bool shareOrder = meta[67] == 1 && NeowBonesOrderReuse.CanShare(plan, tracked);
        // A fixed partner may shift the observed pickup's RNG even when only
        // one reward was requested. Use the same arrival proof as an open pair.
        bool fixedObserved = meta[67] == 1 && !shareOrder && plan.AuthoredUpgrades is null &&
            plan.CapsuleNicheContinuation is null && plan.StructuredConditions is [var row, ..] &&
            tracked.Contains(row.SourceRelicId);
        byte observation = meta[66] == 2 ? a.BonesEligibleRelicIds[(int)meta[25]]
            : fixedObserved ? plan.StructuredConditions[0].SourceRelicId : Beta110FastRelicCatalog.InvalidId;
        if (observation != Beta110FastRelicCatalog.InvalidId && NeowSingleBonesArrival.TryPack(plan, observation, sources, out var companions))
        {
            companionOffset = rows.Length;
            rows = [..rows, ..companions];
        }
        gpu = new(meta, poolMeta, cards.ToArray(), c.LeafyStrikeTransformPool.Select(x => (uint)x).ToArray(),
            c.LeafyDefendTransformPool.Concat(c.NewLeafTransformPool).Select(x => (uint)x).ToArray(),
            a.BonesEligibleRelicIds.Select(x => (uint)x).ToArray(), rows) {
                DirectFirstDrawRequested = !string.Equals(Environment.GetEnvironmentVariable(NeowFamilyGpuPlan.DirectFirstDrawVariable), "off", StringComparison.OrdinalIgnoreCase),
                // Choosing Bones requires its offer. Only predicates on the acquired
                // items or their effects need the subsequent shuffle.
                BonesDrawUnobserved = plan.Bones && plan.AuditedModern113IdentityReplay &&
                    (plan.BonesAny | plan.BonesAll | plan.BonesBan) == 0 && plan.Filter.RequiredBonesAcquisitionOrder.Count == 0 &&
                    plan.First == Beta110FastRelicCatalog.InvalidId && plan.Second == Beta110FastRelicCatalog.InvalidId &&
                    plan.EnabledDomains == Beta110FastDomain.None && plan.StructuredConditions.Length == 0 && plan.FilterRemainders.Length == 0,
                SingleBonesArrivalOffset = companionOffset,
                HasAuthoredUpgrades = plan.AuthoredUpgrades is not null,
                ReuseBonesOrder = shareOrder,
                HasSingleKaleidoscopeWithLeafy = plan.StructuredConditions.Length == 2 && leafy.Length == 1 &&
                    plan.StructuredConditions.Any(x => x.SourceRelicId == Beta110FastRelicCatalog.Kaleidoscope &&
                        x.Kind == Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets &&
                        x.TargetCount == 1 && !x.OrderedKaleidoscope),
                ModernTransformGate = plan.ModernTransformGate,
                CapsuleNicheMetaOffset = continuationData.Length==0 ? -1 : continuationOffset };
        string mode = Environment.GetEnvironmentVariable("RT2_N_DIRECT_EXPERIMENT") ?? "default";
        int selectedMode = mode switch { "default" => -1, "baseline" => 0, "replay" => 1, "continue" => 2, "both" => 3, "local" => 4,
            "new-replay" => 5, "new-pass" => 6, "scroll-first" => 7, "scroll-local" => 8,
            "identity-direct" => 9,
            "lost-local" => 10, "lost-replay" => 11, "lost-continue" => 12, "lost-potion-first" => 13, "lost-direct" => 14,
            "lead-local" => 20, "lead-first" => 21, "lead-direct" => 22,
            "arcane-first" => 30, "arcane-index-first" => 31, "arcane-direct" => 32, "arcane-index-local" => 33,
            "phial-first" => 40, "phial-local" => 41, "phial-direct" => 42,
            _ => throw new InvalidOperationException("UnknownNDirectExperiment:" + mode) };
        // Entry identity already uses the captured unlock-dependent pool. Local
        // operators need only their own exact pools checked above; unrelated
        // locked characters do not change Arcane, New Leaf, or potion draws.
        bool direct = plan.AuditedIdentityReplay && !plan.Bones && !plan.RequireBones && !plan.HasFinalCurseFastProjection &&
            plan.ExactOnly.Length == 0 && !plan.StructuredConditions.Any(c => c.OrderedKaleidoscope);
        // Common falls through to Uncommon before Rare. A sufficient
        // Uncommon pool keeps either initial lower rarity from reaching Rare,
        // including in the colorless pool that starts at Uncommon.
        static bool PreventsRareFallback(Beta110FastCardPool pool, int draws) =>
            pool.Uncommon.Distinct().Count() >= draws;
        bool RareKaleidoscopeTarget(ushort id) => c.OtherCharacterPools.All(pool =>
            !pool.Common.Contains(id) && !pool.Uncommon.Contains(id));
        if (direct && a.AllCharacterCardPoolsUnlocked &&
            plan.Selected == Beta110FastRelicCatalog.Kaleidoscope && plan.StructuredConditions.Length == 1 &&
            plan.StructuredConditions[0] is var k && k.Kind == Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets &&
            k.TargetCount == 2 && RareKaleidoscopeTarget(k.Target0) && RareKaleidoscopeTarget(k.Target1))
        {
            bool canGateRare = !a.UsesChildShuffle || c.OtherCharacterPools.All(pool => PreventsRareFallback(pool, 1));
            gpu = gpu with { DirectNestedMode = selectedMode switch {
                -1 => canGateRare ? 3 : 9,
                >= 1 and <= 3 when canGateRare => selectedMode,
                4 or 9 => selectedMode,
                _ => 0
            } };
        }
        if (direct && selectedMode == -1 && plan.Selected == Beta110FastRelicCatalog.Kaleidoscope &&
            plan.StructuredConditions is [var offers] && offers.TargetCount == 2 &&
            offers.Kind == Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets &&
            NeowKaleidoscopeDrawGate.TryPack(c.OtherCharacterPools, a.Ascension, offers.Target0, offers.Target1, out var bounds))
        {
            meta[NeowKaleidoscopeDrawGate.OffsetIndex] = (uint)gpu.Conditions.Length;
            gpu = gpu with { DirectNestedMode = 50, Conditions = [..gpu.Conditions, ..bounds] };
        }
        if (direct && plan.StructuredConditions.Length == 1)
        {
            var condition=plan.StructuredConditions[0];
            if(plan.Selected==Beta110FastRelicCatalog.NewLeaf && condition.Kind==Beta110FastStructuredConditionKind.NewLeafTransform && selectedMode is -1 or 5 or 6)
                gpu=gpu with {DirectNestedMode=selectedMode == -1 ? 6 : selectedMode};
            if(plan.Selected==Beta110FastRelicCatalog.ScrollBoxes && a.UsesDefectScrollBoxesRule &&
                condition.Kind==Beta110FastStructuredConditionKind.ScrollBoxesTripleClaw && selectedMode is -1 or 7 or 8)
                gpu=gpu with {DirectNestedMode=selectedMode == -1 ? 7 : selectedMode};
        }
        // Bounded direct reward scheduling; controls remain available for same-build A/B.
        if (direct)
        {
            var conditions = plan.StructuredConditions;
            if (plan.Selected == Beta110FastRelicCatalog.LostCoffer && conditions.Length is 1 or 2 &&
                conditions.All(x => x.Kind is Beta110FastStructuredConditionKind.LostCofferCardOffer or Beta110FastStructuredConditionKind.LostCofferPotion))
            {
                bool rareCard = (!a.UsesChildShuffle || PreventsRareFallback(c.CharacterRewardPool, 3)) &&
                    conditions.Any(x => x.Kind == Beta110FastStructuredConditionKind.LostCofferCardOffer && c.CardRarityByDenseId[x.Target0] == 3);
                bool rarePotionOnly = conditions.Length == 1 && conditions[0].Kind == Beta110FastStructuredConditionKind.LostCofferPotion && c.PotionPool.Rare.Contains(conditions[0].Target0);
                if (selectedMode == -1)
                    gpu = gpu with { DirectNestedMode = rareCard ? 11 : 10 };
                else if (selectedMode is 10 or 14 || rareCard && selectedMode is 11 or 12 || rarePotionOnly && selectedMode == 13)
                    gpu = gpu with { DirectNestedMode = selectedMode };
            }
            if (conditions.Length == 1)
            {
                var condition = conditions[0];
                bool leadRare = condition.Kind == Beta110FastStructuredConditionKind.LeadPaperweightColorlessOffer &&
                    c.CardRarityByDenseId[condition.Target0] == 3 &&
                    (!a.UsesChildShuffle || PreventsRareFallback(c.ColorlessRewardPool, 2));
                if (selectedMode == -1)
                {
                    if (plan.Selected == Beta110FastRelicCatalog.LeadPaperweight && condition.Kind == Beta110FastStructuredConditionKind.LeadPaperweightColorlessOffer)
                        gpu = gpu with { DirectNestedMode = leadRare ? 21 : 22 };
                    if (plan.Selected == Beta110FastRelicCatalog.ArcaneScroll && condition.Kind == Beta110FastStructuredConditionKind.ArcaneScrollGeneratedCard)
                        gpu = gpu with { DirectNestedMode = 31 };
                    if (plan.Selected == Beta110FastRelicCatalog.PhialHolster && condition.Kind == Beta110FastStructuredConditionKind.PhialHolsterPotions)
                        gpu = gpu with { DirectNestedMode = condition.TargetCount == 2 && c.PotionPool.Rare.Contains(condition.Target0) && c.PotionPool.Rare.Contains(condition.Target1) ? 40 : 42 };
                }
                if (plan.Selected == Beta110FastRelicCatalog.LeadPaperweight && condition.Kind == Beta110FastStructuredConditionKind.LeadPaperweightColorlessOffer &&
                    (selectedMode == 22 || leadRare && selectedMode is 20 or 21))
                    gpu = gpu with { DirectNestedMode = selectedMode };
                if (plan.Selected == Beta110FastRelicCatalog.ArcaneScroll && condition.Kind == Beta110FastStructuredConditionKind.ArcaneScrollGeneratedCard && selectedMode is >= 30 and <= 33)
                    gpu = gpu with { DirectNestedMode = selectedMode };
                if (plan.Selected == Beta110FastRelicCatalog.PhialHolster && condition.Kind == Beta110FastStructuredConditionKind.PhialHolsterPotions &&
                    (selectedMode == 42 || c.PotionPool.Rare.Contains(condition.Target0) &&
                     (condition.TargetCount == 1 || c.PotionPool.Rare.Contains(condition.Target1)) && selectedMode is 40 or 41))
                    gpu = gpu with { DirectNestedMode = selectedMode };
            }
        }
        string bonesMode = Environment.GetEnvironmentVariable("RT2_N_BONES_EXPERIMENT") ?? "";
        if (bonesMode is not ("" or "baseline" or "early-accept" or "rare-local" or "pair-local"))
            throw new InvalidOperationException("UnknownNBonesExperiment:" + bonesMode);
        // The measured staged pair keeps Stage 0 optimizations and shortens cold setup.
        if ((bonesMode == "pair-local" || bonesMode.Length == 0 && meta[66] != 0) &&
            plan.AuditedModern113IdentityReplay && a.UsesChildShuffle && a.AllCharacterCardPoolsUnlocked &&
            meta[67] == 1 && tracked.Contains(Beta110FastRelicCatalog.Kaleidoscope) &&
            tracked.Contains(Beta110FastRelicCatalog.PhialHolster) && plan.ExactOnly.Length == 0 &&
            plan.StructuredConditions.Length > 0 && !plan.HasCapsuleRarityGate && !plan.HasFinalCurseFastProjection &&
            plan.StructuredConditions.All(x => x.Kind is Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets or
                Beta110FastStructuredConditionKind.PhialHolsterPotions))
            gpu = gpu with { DirectNestedMode = 103 };
        // Fixed-pair controls; only independent K + Phial concrete operators are
        // a default. No stateful pickup, Capsule, Final Curse or identity-only tax.
        if ((bonesMode is "" or "early-accept" or "rare-local" or "pair-local") && !a.UsesChildShuffle && plan.DirectNestedVanilla111 &&
            plan.Bones  && a.AllCharacterCardPoolsUnlocked &&
            !plan.StructuredConditions.Any(c => c.OrderedKaleidoscope) &&
            plan.ExactOnly.Length == 0 && plan.StructuredConditions.Length > 0 && !plan.HasFinalCurseFastProjection && meta[67] == 1 &&
            tracked.Contains(Beta110FastRelicCatalog.Kaleidoscope) &&
            tracked.All(id => id is Beta110FastRelicCatalog.Kaleidoscope or Beta110FastRelicCatalog.PhialHolster or
                Beta110FastRelicCatalog.ArcaneScroll or Beta110FastRelicCatalog.NewLeaf))
        {
            bool rareK = plan.StructuredConditions.Any(x => x.SourceRelicId == Beta110FastRelicCatalog.Kaleidoscope &&
                x.Kind == Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets &&
                RareKaleidoscopeTarget(x.Target0) && (x.TargetCount == 1 || RareKaleidoscopeTarget(x.Target1)));
            if (bonesMode == "early-accept" || bonesMode == "rare-local" && rareK)
                gpu = gpu with { DirectNestedMode = bonesMode == "early-accept" ? 100 : 101 };
            if (bonesMode is "" or "pair-local")
                gpu = gpu with { DirectNestedMode = tracked.Contains(Beta110FastRelicCatalog.PhialHolster) &&
                    plan.StructuredConditions.All(x => x.Kind is Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets or
                        Beta110FastStructuredConditionKind.PhialHolsterPotions) ? 102 : 0 };
        }
        gpu = NeowEntryIdentityOptimization.Apply(plan, gpu, NeowEntryIdentityOptimization.Capture());
        if(plan.CapsuleNicheContinuation is not null)
        {
            // Ordinary direct/local shortcuts predate Capsule-dependent Niche.
            // The shared route owns every dependent predicate in this body.
            uint[] continuationMeta=(uint[])gpu.Meta.Clone(); continuationMeta[70]=0;
            gpu=gpu with { Meta=continuationMeta, DirectNestedMode=0 };
        }
        gpu = NeowDynamicBonesCurse.Apply(plan, gpu);
        // The shared-order proof for this row establishes a partner that leaves
        // both Kaleidoscope streams alone. Modern Bones itself forks NonCombat.
        if (gpu.UsesStagedDense && gpu.UsesIndependentBonesOrder(2) &&
            plan.StructuredConditions is [{ Kind: Beta110FastStructuredConditionKind.KaleidoscopeIndependentOfferTargets,
                TargetCount: 1 } singleOffer] && a.AllCharacterCardPoolsUnlocked && c.OtherCharacterCardAuthorityExact &&
            NeowKaleidoscopeDrawGate.TryPack(c.OtherCharacterPools, a.Ascension, [singleOffer.Target0], out var singleBounds))
        {
            uint groups = !singleOffer.OrderedKaleidoscope ? 3u :
                singleOffer.KaleidoscopeFirstTarget != Beta110FastDenseId.Invalid ? 1u : 2u;
            gpu.Meta[NeowKaleidoscopeDrawGate.OffsetIndex] = (uint)gpu.Conditions.Length;
            gpu = gpu with { Conditions = [..gpu.Conditions, ..singleBounds, groups] };
        }
        return true;
    }
}
