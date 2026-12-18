using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.FamilyExecution;

internal static class ShionNeowOptimizationChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Require(bool condition, string name) { checks++; if (!condition) throw new InvalidDataException("ShionN." + name); }
        CheckFirstDrawHighWordBoundaries(Require);
        Require(NeowGpuOptimizations.Parse(null) == NeowGpuOptimizations.Production, "DefaultOn");
        Require(NeowGpuOptimizations.Parse("off") == default, "ExplicitOff");
        Require(NeowGpuOptimizations.Production.LeafyLocalPrefix, "LocalPrefixOwnerTrialDefaultOn");
        Require(NeowGpuOptimizations.Parse("on").LeafyLocalPrefix && NeowGpuOptimizations.Parse("").LeafyLocalPrefix &&
            NeowGpuOptimizations.Parse(" ").LeafyLocalPrefix, "LocalPrefixNormalLaunchDefaultOn");
        var localPrefix = NeowGpuOptimizations.Parse("leafy-local-prefix");
        Require(localPrefix.LeafyLocalPrefix && !localPrefix.LeafyLazy && !localPrefix.DrawIntervals &&
            !localPrefix.GpuPrefix && !localPrefix.CurseFirst, "LocalPrefixIsolatedOption");
        var combinedPrefix = NeowGpuOptimizations.Parse("on,leafy-local-prefix");
        Require(combinedPrefix == (NeowGpuOptimizations.Production with { LeafyLocalPrefix = true }), "LocalPrefixProductionComparison");
        Require(NeowGpuOptimizations.Parse("leafy-local-prefix,on") == NeowGpuOptimizations.Production, "OnRestoresProduction");
        foreach (string mode in new[] { "leafy-lazy", "draw-intervals", "gpu-prefix", "n-curse-first", "leafy-local-prefix" })
            Require(NeowGpuOptimizations.Parse(mode).Revision.Length > 0, "Identity." + mode);
        try { NeowGpuOptimizations.Parse("missing"); throw new InvalidDataException("ShionN.UnknownAccepted"); }
        catch (InvalidOperationException) { checks++; }

        // Every bucket boundary, its predecessor, duplicates, empty and complete
        // sets exercise the exact GPU integer map; no CPU binary64 substitution.
        foreach (int bound in new[] { 1, 2, 3, 7, 10, 64, 131, 4096 })
        {
            foreach (int modulus in new[] { 1, 2, 3, 7 })
            {
                Require(NeowStaticDrawGateCompiler.TryCompileRanks(bound, i => i % modulus == 0,
                    bound, out var gate), "CompileRanks");
                for (int rank = 0; rank <= bound; rank++)
                {
                    ulong boundary = NeowStaticDrawGateCompiler.Boundary(rank, bound);
                    foreach (ulong m in new[] { boundary, boundary == 0 ? 0 : boundary - 1 })
                    {
                        bool expected = m < NeowStaticDrawGateCompiler.MantissaSpace &&
                            (int)(((UInt128)m * (uint)bound) >> 53) % modulus == 0;
                        Require(gate!.Contains(m) == expected, "BoundaryMembership");
                    }
                }
            }
        }
        Require(NeowStaticDrawGateCompiler.TryCompilePool([9, 3, 9, 4, 9], 5, [9u], 3, out var duplicates)
            && duplicates!.Intervals.Count == 3, "DuplicatePoolPositions");
        Require(!NeowStaticDrawGateCompiler.TryCompilePool([9, 3, 9, 4, 9], 5, [9u], 2, out _), "ExplicitIntervalBudget");

        // Compare modern curse admission to game arithmetic at both sides of
        // every possible cut. Random visible seeds almost never hit these ties.
        const ulong space = NeowStaticDrawGateCompiler.MantissaSpace;
        var curseMeta = new uint[85];
        curseMeta[6] = 1;
        curseMeta[56] = 64;
        for (uint i = 0; i < 10; i++) curseMeta[71 + i] = i;
        var cursePlan = new NeowFamilyGpuPlan(curseMeta, [], [], [], [], [], []);
        for (int count = 1; count <= 10; count++)
        {
            curseMeta[39] = (uint)count;
            for (int target = 0; target < count; target++)
            {
                curseMeta[68] = 1u << target;
                curseMeta[69] = ((1u << count) - 1u) ^ curseMeta[68];
                bool direct = cursePlan.TryCompileTerminalCurseGate(out var gate);
                Require(direct == (count > 1), "DirectCurseRequiresDiscrimination");
                for (int cut = 0; cut <= count; cut++)
                {
                    ulong historical = NeowStaticDrawGateCompiler.Boundary(cut, count);
                    ulong first = historical > 2 ? historical - 2 : 0;
                    ulong last = Math.Min(space - 1, historical + 1);
                    for (ulong m = first; m <= last; m++)
                    {
                        int gameRank = (int)((m * (1.0 / space)) * count);
                        Require((m >= NeowStaticDrawGateCompiler.Binary64Boundary(cut, count)) == (gameRank >= cut),
                            "GameCurseCut");
                        if (direct) Require(gate!.Contains(m) == (gameRank == target), "DirectCurseRank");
                    }
                }
            }
        }
        ulong boundaryRoot = XxHash64.HashUtf8("16CBXHGL0A66", 0);
        var boundaryRng = new Xoshiro256StarStar(unchecked(boundaryRoot + XxHash64.HashUtf8("NEOW", 0)));
        ulong boundaryMantissa = boundaryRng.Clone().NextUInt64() >> 11;
        Require(boundaryRoot == 0xc57481da5a0c67b4UL && boundaryMantissa == 5404319552844595UL &&
            boundaryRng.NextInt(10) == Beta110FastRelicCatalog.NeowsSacrifice, "VisibleNeowsSacrificeBoundary");
        curseMeta[68] = 1u << Beta110FastRelicCatalog.NeowsSacrifice;
        curseMeta[69] = 1023u ^ curseMeta[68];
        Require(cursePlan.TryCompileTerminalCurseGate(out var knownGate) && knownGate!.Contains(boundaryMantissa),
            "VisibleNeowsSacrificeDirectGate");
        var directPlan = cursePlan with { DirectFirstDrawRequested = true };
        Require(NeowGpuOptimizations.Production.Applicable(directPlan, compact: false)
            is { SuffixProducts: true, FourSuffixTiles: true, LeafyStrikeCheckpoint: false },
            "TerminalDrawUsesCheckedSuffixTiles");
        Require(!NeowGpuOptimizations.Production.Applicable(directPlan, compact: true).SuffixProducts,
            "TerminalCompactKeepsOrdinalDecode");
        Require((NeowGpuOptimizations.Production with { CompatibleSeedHash = true }).Applicable(directPlan, compact: false)
            is { SuffixProducts: true, SuffixTiles: false, CompatibleSeedHash: true },
            "TerminalDrawCompatibleTable");
        curseMeta[69] &= ~(1u << Beta110FastRelicCatalog.NeowsBones);
        Require(!cursePlan.TryCompileTerminalCurseGate(out _), "IncompleteCurseGateMustReplay");

        Require(Math.Abs(TransformationAggregateProbability.SharedNamedThreeMass([1, 2, 4, 0], [1, 2, 4, 0], [1, 2, 4, 0])
            - 6d / 64) < 1e-15, "SharedTransformIdenticalOrdersCountOnce");
        Require(Math.Abs(TransformationAggregateProbability.SharedNamedThreeMass([3, 4], [3, 4], [3, 4]) - 3d / 8) < 1e-15,
            "SharedTransformRepeatedIdentityConsumesTwoTargetBits");
        Require(Math.Abs(TransformationAggregateProbability.SharedNamedThreeMass([1], [0, 2], [0, 0, 0, 4]) - 7d / 32) < 1e-15,
            "SharedTransformDifferentRankPartitionsCountOverlapOnce");

        foreach (ulong start in new[] { 0UL, 1UL, NeowPrefixHashCache.BlockSize - 7UL,
            NeowPrefixHashCache.BlockSize - 1UL, NeowPrefixHashCache.SpaceSize - (1UL << 24) })
        {
            uint[] table = NeowPrefixHashCache.BuildTable(start, 1 << 24);
            Require(table.Length <= NeowPrefixHashCache.MaximumTableWords, "BoundedTable");
            foreach (int offset in new[] { 0, 1, 6, 7, 8, 511, 512, 513, 1_336_335, 1_336_336, (1 << 24) - 1 })
            {
                ulong ordinal = start + (uint)offset;
                uint position = table[0] + (uint)offset;
                int row = (int)(position / NeowPrefixHashCache.BlockSize), at = 4 + row * 4;
                ulong prefix = table[at] | ((ulong)table[at + 1] << 32);
                ulong hash = NeowPrefixHashCache.ComputeRootHashFromPrefix(prefix,
                    NeowPrefixHashCache.EncodeTail4(position % NeowPrefixHashCache.BlockSize));
                Require(hash == XxHash64.HashUtf8(VisibleSeed(ordinal), 0), "PrefixHashFullSeedParity");
            }
        }
        Require(NeowPrefixHashCache.BuildTable(NeowPrefixHashCache.SpaceSize, 0).Length == 4, "EmptyAtEnd");
        var products = NeowPrefixHashCache.SuffixProducts.Words;
        ulong Product(uint pair)
        {
            int at = NeowPrefixHashCache.SuffixProducts.Offset + (int)pair * 2;
            return products[at] | ((ulong)products[at + 1] << 32);
        }
        // Includes the ASCII gaps, high-half carry, and each 34² crossing.
        for (uint suffix = 0; suffix < NeowPrefixHashCache.BlockSize; suffix++)
        {
            ulong actual = unchecked(Product(suffix / 1156) + (Product(suffix % 1156) << 16));
            ulong expected = unchecked(NeowPrefixHashCache.EncodeTail4(suffix) * 11400714785074694791UL);
            Require(actual == expected, "DenseSuffixProduct");
        }


        // Different invocations cover adjacent roots, then advance 64 at a time.
        // Exercise incomplete workgroups and both the two- and four-byte carries.
        foreach ((ulong start, int count) in new (ulong, int)[] {
            (0, 1), (1156 - 33, 65), (NeowPrefixHashCache.BlockSize - 63, 509),
            (NeowPrefixHashCache.SpaceSize - 1025, 1025) })
        {
            var prefixRows = NeowPrefixHashCache.BuildTable(start, count);
            var visited = new bool[count];
            int groups = (count + 511) / 512;
            for (int invocation = 0; invocation < groups * 64; invocation++)
            {
                int first = invocation / 64 * 512 + invocation % 64;
                if (first >= count) continue;
                uint position = prefixRows[0] + (uint)first;
                uint row = position / NeowPrefixHashCache.BlockSize;
                uint suffix = position % NeowPrefixHashCache.BlockSize;
                uint highPair = suffix / 1156, lowPair = suffix % 1156;
                for (int lane = 0; lane < 8 && first + lane * 64 < count; lane++)
                {
                    int ordinal = first + lane * 64;
                    Require(!visited[ordinal], "DenseHashOrdinalsUnique");
                    visited[ordinal] = true;
                    int at = 4 + (int)row * 4;
                    ulong prefix = prefixRows[at] | ((ulong)prefixRows[at + 1] << 32);
                    ulong hash = prefix ^ unchecked(Product(highPair) + (Product(lowPair) << 16));
                    hash = unchecked(System.Numerics.BitOperations.RotateLeft(hash, 23) * 14029467366897019727UL + 1609587929392839161UL);
                    hash ^= hash >> 33; hash = unchecked(hash * 14029467366897019727UL);
                    hash ^= hash >> 29; hash = unchecked(hash * 1609587929392839161UL);
                    Require((hash ^ (hash >> 32)) == XxHash64.HashUtf8(VisibleSeed(start + (uint)ordinal), 0), "DenseHashOrdinalParity");
                    lowPair += 64;
                    if (lowPair >= 1156)
                    {
                        lowPair -= 1156;
                        if (++highPair == 1156) { highPair = 0; row++; }
                    }
                }
            }
            Require(visited.All(v => v), "DenseHashOrdinalsComplete");
        }
        Require(NeowPrefixHashCache.SuffixProducts.Offset >= NeowPrefixHashCache.TableWordsFor(GpuRootWindow.Maximum),
            "LargestBatchPrefixLeavesSuffixProductsIntact");
        var meta = new uint[90];
        meta[6] = 1; meta[8] = 2; meta[12] = meta[13] = 255; meta[25] = 0; meta[26] = 1;
        meta[27] = Beta110FastRelicCatalog.NewLeaf; meta[28] = Beta110FastRelicCatalog.LeafyPoultice;
        meta[56] = 2; meta[66] = meta[67] = 1; meta[82] = 2; meta[83] = 1;
        var pools = new uint[34];
        pools[26] = 0; pools[27] = 1; pools[28] = 0; pools[29] = 0;
        pools[32] = 0; pools[33] = 2;
        var plan = new NeowFamilyGpuPlan(meta, pools, [101, 202], [], [], [meta[27], meta[28]], new uint[226]);
        var ordinaryLeafy = plan with { Meta = (uint[])meta.Clone() };
        ordinaryLeafy.Meta[56] = ordinaryLeafy.Meta[66] = 0;
        ordinaryLeafy.Meta[70] = 1;
        foreach (var numeric in new[] { NeowGpuNumericalVariant.NativeFloat64, NeowGpuNumericalVariant.IntegerUnitFloat })
        {
            var numericLeafy = ordinaryLeafy with { NumericalVariant = numeric };
            Require(localPrefix.Applicable(numericLeafy, false).Revision == ".LeafyDenseLocalPrefix.20261027.v1", "LocalPrefixDenseIdentity." + numeric);
            Require(combinedPrefix.Applicable(numericLeafy, false) ==
                (NeowGpuOptimizations.Production.Applicable(numericLeafy, false) with { LeafyLocalPrefix = true }), "LocalPrefixRetainsProduction." + numeric);
            Require(localPrefix.Applicable(numericLeafy, true) == default, "LocalPrefixCompactOff." + numeric);
            Require(combinedPrefix.Applicable(numericLeafy, true) == NeowGpuOptimizations.Production.Applicable(numericLeafy, true), "LocalPrefixCompactIdentity." + numeric);
            Require(localPrefix.Applicable(numericLeafy, false, ordinary: false) == default, "LocalPrefixCompositeOff." + numeric);
        }
        foreach (string excluded in new[] { "staged", "party", "non-leafy" })
        {
            var excludedPlan = ordinaryLeafy with { Meta = (uint[])ordinaryLeafy.Meta.Clone() };
            if (excluded == "staged") excludedPlan.Meta[66] = 1;
            if (excluded == "party") excludedPlan.Meta[6] = 2;
            if (excluded == "non-leafy") excludedPlan.Meta[70] = 0;
            Require(localPrefix.Applicable(excludedPlan, false) == default, "LocalPrefixExcluded." + excluded);
            Require(combinedPrefix.Applicable(excludedPlan, false) == NeowGpuOptimizations.Production.Applicable(excludedPlan, false), "LocalPrefixExcludedIdentity." + excluded);
        }
        var order = NeowInternalFilterOrder.Compile(plan);
        Require(order.Enabled && order.StreamAdvances.SequenceEqual(new uint[] { 1 }), "FinalCurseFixedFootprint");
        Require(order.Source.Contains("final_curse_matches", StringComparison.Ordinal), "CanonicalFinalPredicate");
        var unknown = plan with { Bones = [250, meta[28]], Meta = (uint[])meta.Clone() };
        unknown.Meta[27] = 250;
        Require(!NeowInternalFilterOrder.Compile(unknown).Enabled, "UnknownFootprintRetainsCanonical");
        var upgrades = plan with { HasAuthoredUpgrades = true, Bones = [Beta110FastRelicCatalog.SmallCapsule, meta[28]], Meta = (uint[])meta.Clone(), Conditions = new uint[226] };
        upgrades.Meta[27] = Beta110FastRelicCatalog.SmallCapsule;
        upgrades.Conditions[192] = uint.MaxValue;
        Require(!NeowInternalFilterOrder.Compile(upgrades).Enabled, "UnknownAuthoredAdvanceRetainsCanonical");
        var modern = plan with { Meta = (uint[])meta.Clone() };
        modern.Meta[56] |= 64;
        // This fixture already has a final curse. Removing it leaves just the fixed pair.
        Require(!modern.UseTerminalPair && !modern.UsePairMask, "FinalCurseKeepsPairCheckpoint");
        var identity = modern with { Meta = (uint[])modern.Meta.Clone() };
        identity.Meta[83] = 0;
        bool terminal = !string.Equals(Environment.GetEnvironmentVariable("RT2_N_TERMINAL_PAIR"), "off", StringComparison.OrdinalIgnoreCase);
        bool mask = !string.Equals(Environment.GetEnvironmentVariable("RT2_N_PAIR_MASK"), "off", StringComparison.OrdinalIgnoreCase);
        Require(identity.UseTerminalPair == terminal && identity.UsePairMask == mask, "PurePairIndependentSwitches");
        identity.Meta[12] = identity.Meta[27]; identity.Meta[13] = identity.Meta[28];
        Require(identity.UseTerminalPair == terminal && !identity.UsePairMask, "PinnedAcquisitionUsesOriginalPairOrder");
        identity.Meta[12] = identity.Meta[13] = 255;
        identity.Meta[8] = 33;
        Require(identity.UseTerminalPair == terminal && !identity.UsePairMask, "LargePoolRetainsTrackedPositions");
        identity.Meta[8] = meta[8];
        identity.Meta[NeowCapsuleRarityGate.GpuMetadataIndex] = 1;
        Require(!identity.UseTerminalPair && !identity.UsePairMask, "CapsuleRarityGateKeepsPairCheckpoint");
        identity.Meta[NeowCapsuleRarityGate.GpuMetadataIndex] = 0;
        identity.Meta[84] = 1;
        Require(!identity.UseTerminalPair && !identity.UsePairMask, "LocalEffectKeepsPairCheckpoint");
        var modernOrder = NeowInternalFilterOrder.Compile(modern);
        Require(modernOrder.Enabled && modernOrder.UsesNonCombat && modernOrder.StreamAdvances.SequenceEqual(new uint[] { 1 }),
            "ModernNewLeafUsesTransformationsAndBonesForksOnce");
        var modernCapsule = modern with { Meta = (uint[])modern.Meta.Clone(), Bones = [Beta110FastRelicCatalog.SmallCapsule, meta[28]] };
        modernCapsule.Meta[27] = Beta110FastRelicCatalog.SmallCapsule;
        Require(!NeowInternalFilterOrder.Compile(modernCapsule).Enabled, "UnknownModernCapsuleCannotGateFinalCurse");
        modernCapsule.Meta[57] = 1u << Beta110FastRelicCatalog.SmallCapsule;
        Require(NeowInternalFilterOrder.Compile(modernCapsule).Enabled, "ProvenNeutralModernCapsuleCanGateFinalCurse");
        var modernPhial = modern with { Meta = (uint[])modern.Meta.Clone(), PoolMeta = (uint[])pools.Clone(),
            Bones = [Beta110FastRelicCatalog.PhialHolster, meta[28]] };
        modernPhial.Meta[27] = Beta110FastRelicCatalog.PhialHolster;
        Require(!NeowInternalFilterOrder.Compile(modernPhial).Enabled, "IncompletePotionPoolsHaveNoFixedFootprint");
        modernPhial.PoolMeta[13] = modernPhial.PoolMeta[15] = modernPhial.PoolMeta[17] = 2;
        Require(NeowInternalFilterOrder.Compile(modernPhial).StreamAdvances.SequenceEqual(new uint[] { 5 }),
            "ModernPhialConsumesRarityAndIdentityTwiceAfterBones");
        var modernK = modern with { Meta = (uint[])modern.Meta.Clone(), PoolMeta = new uint[52],
            Bones = [Beta110FastRelicCatalog.Kaleidoscope, meta[28]] };
        modernK.Meta[27] = Beta110FastRelicCatalog.Kaleidoscope;
        modernK.Meta[9] = 3;
        Array.Copy(pools, 20, modernK.PoolMeta, 38, 14);
        Require(NeowInternalFilterOrder.Compile(modernK).StreamAdvances.SequenceEqual(new uint[] { 3 }),
            "ModernKaleidoscopeForksEachGroupRatherThanConsumingChildShuffle");
        var split = modernK with { Meta = (uint[])modernK.Meta.Clone(), Conditions = new uint[226],
            Strike = Enumerable.Range(1, 64).Select(i => (uint)i).ToArray(),
            Defend = Enumerable.Range(1, 64).Select(i => (uint)i).ToArray() };
        split.Meta[39] = 10; split.Meta[58] = split.Meta[59] = 64; split.Meta[69] = 1023u ^ (1u << 5); split.Meta[70] = 1;
        split.Conditions[20] = 2; split.Conditions[21] = 3; split.Conditions[22] = 5;
        var canonical = NeowGpuOptimizations.Parse("on,no-leafy-strike-checkpoint");
        foreach (var numeric in new[] { NeowGpuNumericalVariant.NativeFloat64, NeowGpuNumericalVariant.IntegerUnitFloat })
        {
            var body = split with { NumericalVariant = numeric };
            var dense = NeowGpuOptimizations.Production.Applicable(body, false);
            var singleTileOptions = NeowGpuOptimizations.Parse("on,no-four-suffix-tiles");
            var singleTile = singleTileOptions.Applicable(body, false);
            var linear = NeowGpuOptimizations.Parse("on,no-suffix-tiles").Applicable(body, false);
            Require(dense.FourSuffixTiles && (dense with { FourSuffixTiles = false }) == singleTile &&
                dense.Revision != singleTile.Revision, "FourTilesOnlyChangeDenseRootEnumeration." + numeric);
            Require(singleTile.SuffixTiles && (singleTile with { SuffixTiles = false }) == linear && singleTile.Revision != linear.Revision,
                "SuffixTilesOnlyChangeDenseRootEnumeration." + numeric);
            Require((NeowGpuOptimizations.Production with { CompatibleSeedHash = true }).Applicable(body, false)
                == (singleTileOptions with { CompatibleSeedHash = true }).Applicable(body, false) &&
                NeowGpuOptimizations.Production.Applicable(body, true) == singleTileOptions.Applicable(body, true),
                "FourTilesPreserveCompatibleHashAndCompactRevisions." + numeric);
            Require(linear.LeafyStrikeCheckpoint && (linear with { LeafyStrikeCheckpoint = false }) == canonical.Applicable(body, false),
                "SplitStrikeOnlyChangesDenseLeafyCheckpoint." + numeric);
            Require(dense.Revision != canonical.Applicable(body, false).Revision &&
                NeowGpuOptimizations.Production.Applicable(body, true) == canonical.Applicable(body, true),
                "SplitStrikeSeparatesDensePriceAndKeepsCompactBody." + numeric);
            string Emitted(int stage) => NeowFamilyGpuExecutor.ApplyDrawIntervals(
                NeowFamilyGpuExecutor.ShaderSource(stage, leafyPreGate: true, numericalVariant: numeric, leafyLazy: true,
                    childShuffle: true), stage, body, leafyCheckpointStage: 4);
            Require(dense.LeafyCheckpointStage == 4, "RetainFinalCurseCheckpoint." + numeric);
            string first = Emitted(0), tail = Emitted(4);
            Require(first.Contains("if (rt2_interval_leafy(root))") && first.Contains("uint approx=uint(splitmix_next(mix)>>32u)*5760u;") &&
                !first.Contains("initial_s1^initial_s2^initial_s0"), "SplitStrikeDenseFirstDrawOnly." + numeric);
            Require(tail.Contains("initial_s1^initial_s2^initial_s0") &&
                tail.Contains("if(!rt2_interval_leafy(root) || !rt2_interval_curse(root) || !internal_final_curse_gate(root))"),
                "SplitStrikeRestoresBothDrawsAndOfferBeforeCurse." + numeric);
        }
        var wide = split with { Strike = (uint[])split.Strike.Clone() };
        Array.Fill(wide.Strike, 3u, 0, 16);
        Require(!NeowGpuOptimizations.Production.Applicable(wide, false).LeafyStrikeCheckpoint,
            "WideRepeatedStrikeRetainsFullDenseGate");
        split.Meta[83] = 0;
        foreach (var numeric in new[] { NeowGpuNumericalVariant.NativeFloat64, NeowGpuNumericalVariant.IntegerUnitFloat })
        {
            var body = split with { NumericalVariant = numeric };
            var options = NeowGpuOptimizations.Production.Applicable(body, false);
            Require(options.LeafyCheckpointStage == 1 && options.Revision.Contains("LeafyStrikeAtPair") &&
                !NeowGpuOptimizations.Production.Applicable(body, true).LeafyStrikeCheckpoint, "NarrowNoCursePairDenseOnly." + numeric);
            string pair = NeowFamilyGpuExecutor.ApplyDrawIntervals(NeowFamilyGpuExecutor.ShaderSource(1, leafyPreGate: true,
                numericalVariant: numeric, leafyLazy: true, childShuffle: true), 1, body, leafyCheckpointStage: 1);
            Require(pair.Contains("initial_s1^initial_s2^initial_s0") &&
                pair.Contains("if (!rt2_interval_leafy(root) || !rt2_interval_curse(root)) continue;\n#endif\n#if N_SINGLE_BONES_CHECKPOINT"),
                "RestoreExactDrawsBeforePairIdentity." + numeric);
        }
        var both = split with { Meta = (uint[])split.Meta.Clone(), Conditions = (uint[])split.Conditions.Clone(),
            Defend = [.. split.Defend, .. Enumerable.Reverse(split.Strike)], ModernTransformGate = new(true, true, 2, true) };
        both.Meta[60] = both.Meta[61] = 64;
        both.Meta[70] = 0;
        both.Conditions[Beta110FastRelicCatalog.NewLeaf * 5 + 1] = 10;
        var union = NeowFamilyGpuExecutor.CompileTransformFirstDraw(both);
        var ranks = new[] { 2, 4, 54 }.Select(rank => new NeowStaticDrawGateCompiler.Interval(
            NeowStaticDrawGateCompiler.Boundary(rank, 64), NeowStaticDrawGateCompiler.Boundary(rank + 1, 64))).ToArray();
        Require(union is not null && union.Intervals.SequenceEqual(ranks), "AnyOrderKeepsFirstDrawFromEitherPool");
        Require(NeowFamilyGpuExecutor.CompileTransformFirstDraw(both with { ModernTransformGate = new(true, true, 1, true) }) is null &&
            NeowFamilyGpuExecutor.CompileTransformFirstDraw(both with { ModernTransformGate = new(true, true, 2, false) }) is null,
            "UnrestrictedOpeningOrderPrecludesWholeRootRejection");
        Require(NeowFamilyGpuExecutor.CompileTransformFirstDraw(both with { ModernTransformGate = new(false, true, 1, true) })?.Intervals
            .SequenceEqual(ranks[2..]) == true, "PinnedNewLeafFirstOnlyNeedsItsOwnPool");
        Require(NeowLocalObservationPacking.Unique([1, 2], [], [3]), "LocalRankReadAllowsEmptyDisjointLanes");
        Require(!NeowLocalObservationPacking.Unique([1, Beta110FastDenseId.Invalid], [], [3]), "LocalRankReadRejectsInvalidIdentity");
        Require(!NeowLocalObservationPacking.Unique([1, 1], [2], []), "LocalRankReadRejectsRepeatedIdentityWithinLane");
        Require(!NeowLocalObservationPacking.Unique([1, 2], [], [1]), "LocalRankReadRejectsRepeatedIdentityAcrossLanes");
        var directLocal = modern with { Meta = (uint[])modern.Meta.Clone() };
        directLocal.Meta[56] = 64;
        directLocal.Meta[66] = directLocal.Meta[67] = 0;
        directLocal.Meta[81] = Beta110FastRelicCatalog.HeftyTablet;
        Require(directLocal.DirectLocalSourceMask == 1L << Beta110FastRelicCatalog.HeftyTablet &&
            directLocal.LocalSourceRevision(2).Length == 0 && directLocal.LocalSourceRevision(3).Contains("DirectLocalSource", StringComparison.Ordinal),
            "LocalSourceMaskKeepsOnlyDirectSelectedStage3Source");
        Require(modern.DirectLocalSourceMask < 0 && modern.FixedPairLocalSourceMask ==
            ((1L << Beta110FastRelicCatalog.LeafyPoultice) | (1L << Beta110FastRelicCatalog.NewLeaf)), "DirectSourceMaskDoesNotNarrowBonesPair");
        Require((directLocal with { JointTransformMetaOffset = 90 }).DirectLocalSourceMask < 0,
            "DirectSourceMaskDoesNotNarrowJointTransforms");
        Require(NeowGpuOptimizations.Parse("n-curse-first").Applicable(plan, true).Revision.Length == 0, "CompactCanonicalIdentity");
        Console.WriteLine($"ShionNeowOptimization=PASS;checks={checks};gpuMappingOnly=true;nativeGpuNotRun=true");
        return 0;
    }

    private static void CheckFirstDrawHighWordBoundaries(Action<bool, string> require)
    {
        foreach (int bound in new[] { 1, 3, 7, 80, 115 })
        for (int rank = 0; rank < bound; rank++)
        {
            var interval = new NeowStaticDrawGateCompiler.Interval(
                NeowStaticDrawGateCompiler.Boundary(rank, bound), NeowStaticDrawGateCompiler.Boundary(rank + 1, bound));
            var (start, count) = XoshiroDrawHighWord.MayMatchRange(interval.LowerInclusive, interval.UpperExclusive);
            if (XoshiroDrawHighWord.DecisionRange(interval) is { } decision)
            {
                // Invert the draw at both edges and their neighbors on the
                // 53-bit ring, including ranks zero and bound-1.
                foreach (ulong edge in new[] { interval.LowerInclusive, interval.UpperExclusive })
                foreach (long offset in new long[] { -(1L << 35), -2, -1, 0, 1, 2, 1L << 35 })
                foreach (ulong residue in new[] { 0ul, 2047ul })
                {
                    ulong value = unchecked(edge + (ulong)offset) & (NeowStaticDrawGateCompiler.MantissaSpace - 1);
                    ulong draw = (value << 11) | residue;
                    ulong state = unchecked(System.Numerics.BitOperations.RotateRight(draw * 0x8e38e38e38e38e39ul, 7) * 0xcccccccccccccccdul);
                    uint distance = unchecked((uint)(state >> 32) * 5760u - decision.Start);
                    bool possible = distance < decision.Possible;
                    bool certain = unchecked(distance - XoshiroDrawHighWord.Margin) < decision.Certain;
                    bool hit = value >= interval.LowerInclusive && value < interval.UpperExclusive;
                    require((!certain || hit) && (!hit || possible), "DirectDrawHighWordBounds");
                }
            }
            else require(bound == 1, "FullDrawRangeKeepsTheExactPath");
            foreach (ulong mantissa in new[] { interval.LowerInclusive, interval.UpperExclusive - 1 })
            foreach (ulong tail in new[] { 0ul, 2047ul })
            {
                // Invert the xoshiro output permutation to exercise exact endpoints,
                // including the first bucket's wrapped high-word interval.
                ulong raw = (mantissa << 11) | tail;
                ulong state = unchecked(System.Numerics.BitOperations.RotateRight(raw * 0x8e38e38e38e38e39ul, 7) * 0xcccccccccccccccdul);
                ulong actual = unchecked(System.Numerics.BitOperations.RotateLeft(state * 5ul, 7) * 9ul);
                uint approximate = unchecked((uint)(state >> 32) * 5760u);
                require(actual == raw && unchecked(approximate - start) < count, "StrikeHighWordKeepsAcceptedEndpoint");
            }
        }
    }

    private static string VisibleSeed(ulong ordinal)
    {
        const string alphabet = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        Span<char> seed = stackalloc char[12];
        for (int i = 11; i >= 0; i--) { seed[i] = alphabet[(int)(ordinal % 34)]; ordinal /= 34; }
        return new(seed);
    }
}
