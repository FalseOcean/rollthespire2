using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.World;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;
using Relics = RolltheSpire2.Core.Identity.BaseGameModelKeys.Relics;

internal static class BonesOrderReuseChecks
{
    internal static int Run()
    {
        // A disjoint pair consumes two complete ranges before the variant's offset.
        // The offset is pre-incremented once for the unobserved first SplitMix word.
        var first = FamilyFirstDraw.Compile("Event", ulong.MaxValue, 4, rank => rank is 0 or 3)!;
        var variant = FamilyFirstDraw.Compile("Variant", 1, 2, rank => rank == 1)!;
        var gate = new NeowEventFirstDrawGate(first, variant);
        uint[] expected =
        [
            41, 42, 0x7F4A7C14, 0x9E3779B9, 2,
            0, 0, 0, 0x80000, 0, 0x180000, 0, 0x200000,
            0x7F4A7C16, 0x9E3779B9, 1, 0, 0x100000, 0, 0x200000
        ];
        if (!gate.AppendTo([41, 42]).SequenceEqual(expected))
            throw new InvalidDataException("Shared first-draw range layout changed");
        const string version = "0.113.1";
        var hero = BaseGameModelKeys.Characters.Ironclad;
        var authority = Beta110FastSearchFixtureAuthority.CreateBeta111(hero, 10, 0, 1, version);
        var effects = authority.EffectAuthority!;
        var potions = effects.PotionPool!;
        authority = authority.WithEffectAuthority(effects with {
            EventCatalogParts = effects.EventCatalogParts | EventResultCatalogParts.TrashGrab,
            PotionPool = [..potions, ..potions.Select(p => p with {
                PotionKey = new("POTION", p.PotionKey.Entry + "_2"), PoolOrder = p.PoolOrder + potions.Count })]
        });
        var context = SearchContextFactory.From(RuntimeProfileId.Beta111, hero, 10, authority,
            new(version, version, "beta", "Bones order fixture", true, ""), AncientOptionConditionProfile.BroadDefault);
        var card = new ModelKey("CARD", "BENCH_CHARACTER_0");
        var coffer = new NeowStructuredEffectSearchCondition(Relics.LostCoffer, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.SelectableOfferGroups, NeowStructuredOutputKind.Card, [card]);
        var holster = new NeowStructuredEffectSearchCondition(Relics.PhialHolster, NeowStructuredConditionKind.ExactUnorderedPair,
            NeowStructuredEffectScope.GeneratedPotions, NeowStructuredOutputKind.Potion, [new("POTION", "BENCH_UNCOMMON_POTION")]);
        var curse = new NeowStructuredEffectSearchCondition(Relics.NeowsBones, NeowStructuredConditionKind.ExactSingle,
            NeowStructuredEffectScope.FinalCurse, NeowStructuredOutputKind.Curse, [BaseGameModelKeys.Cards.Guilty]);
        var newLeaf = coffer with { SourceRelicKey = Relics.NewLeaf, Scope = NeowStructuredEffectScope.TransformResults };
        bool disabled = Environment.GetEnvironmentVariable("RT2_DISABLE_NEOW_BONES_ORDER_REUSE") == "1";
        int cases = 0;
        Check(Relics.LostCoffer, Relics.PhialHolster, [coffer, holster], reuse: true, equal: true);
        Check(Relics.LostCoffer, Relics.GoldenPearl, [coffer], reuse: true, equal: true);
        Check(Relics.ArcaneScroll, Relics.LostCoffer, [coffer], reuse: false, equal: false, observesArrival: true);
        Check(Relics.ArcaneScroll, Relics.LostCoffer, [coffer], reuse: false, equal: false, pinned: true, observesArrival: true);
        Check(Relics.LostCoffer, Relics.ArcaneScroll, [coffer], reuse: false, equal: false, pinned: true, observesArrival: true);
        Check(Relics.Kaleidoscope, Relics.PhialHolster, [holster], reuse: false, equal: false);
        Check(Relics.Kaleidoscope, Relics.PhialHolster, [curse], reuse: true, equal: true);
        var offerCard = new ModelKey("CARD", "BENCH_OTHER_0_0");
        var offer = new NeowStructuredEffectSearchCondition(Relics.Kaleidoscope, NeowStructuredConditionKind.IndependentOfferGroupTargets,
            NeowStructuredEffectScope.SelectableOfferGroups, NeowStructuredOutputKind.Card, [offerCard]);
        var firstGroup = offer with { KaleidoscopeGroupOrder = KaleidoscopeGroupOrderMode.ExactOrder,
            KaleidoscopePositionalSlots = [offerCard, null] };
        var secondGroup = firstGroup with { KaleidoscopePositionalSlots = [null, offerCard] };
        Check(Relics.Kaleidoscope, Relics.SilkenTress, [firstGroup], reuse: true, equal: true, groups: 1);
        Check(Relics.Kaleidoscope, Relics.SilkenTress, [firstGroup, curse], reuse: true, equal: true, groups: 1);
        Check(Relics.Kaleidoscope, Relics.GoldenPearl, [secondGroup], reuse: true, equal: true, groups: 2);
        Check(Relics.Kaleidoscope, Relics.GoldenPearl, [offer], reuse: true, equal: true, groups: 3);
        Check(Relics.Kaleidoscope, Relics.ArcaneScroll, [firstGroup], reuse: false, equal: false);
        Check(Relics.LeafyPoultice, Relics.NewLeaf, [newLeaf], reuse: false, equal: false);
        Check(Relics.PrecariousShears, Relics.NewLeaf, [newLeaf], reuse: true, equal: true);
        Check(Relics.LostCoffer, Relics.PhialHolster, [coffer], reuse: false, equal: true, pinned: true);
        var grouped = new NeowStructuredEffectSearchCondition(Relics.NeowsBones, NeowStructuredConditionKind.ExactGroupedCapsuleMultiset,
            NeowStructuredEffectScope.NestedRelics, NeowStructuredOutputKind.Relic, [Relics.GoldenPearl]);
        foreach (var condition in new[] { grouped, curse })
        {
            var query = SearchQuery.Empty with { OpeningRoute = new(Relics.NeowsBones), StructuredOpeningEffects = [condition] };
            var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new("000000000000", 64, 1, 1));
            var plan = NeowReplayPlan.Compile((prepared.Plan ?? throw new InvalidDataException(prepared.Issue)).Model, false);
            ulong capsules = Beta110FastRelicCatalog.Bit(Beta110FastRelicCatalog.SmallCapsule) |
                Beta110FastRelicCatalog.Bit(Beta110FastRelicCatalog.LargeCapsule);
            if (plan.BonesAll != (condition == grouped ? capsules : 0))
                throw new InvalidDataException("Bones parent result inferred the wrong pickup identities");
        }
        // An open partner cannot reuse the identities or order of a fixed pair.
        foreach (var required in new[] { Relics.Kaleidoscope, Relics.LostCoffer, Relics.PhialHolster })
        {
            var query = SearchQuery.Empty with {
                OpeningRoute = new(Relics.NeowsBones),
                OpeningRouteRelicRequirement = new(Relics.NeowsBones, [required])
            };
            var request = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new("000000000000", 64, 1, 1)).Plan!;
            var plan = NeowReplayPlan.Compile(request.Model, false);
            if (!NeowFamilyGpuPlan.TryCreate(plan, out var gpu, out var issue) || gpu is not { UsesSingleBonesCheckpoint: true } ||
                gpu.ReuseBonesOrder || gpu.FixedPairLocalSourceMask >= 0 ||
                !Beta110FastRelicCatalog.TryGetId(required, out var id) || gpu.Bones[gpu.Meta[25]] != id)
                throw new InvalidDataException($"Open Bones partner for {required}: {issue}");
            var body = new NeowFamily(request.Model, plan).Describe(FilterExecutionPreferences.From(request.RunOptions));
            if (body.DensePrivateWordsAtBaseWindow != NeowFamilyGpuPlan.CurseCapacity)
                throw new InvalidDataException("Open Bones must keep every single-partner slot");
            if (GpuRootWindow.MinimumDenseStorageBytes(body, 1 << 26) > GpuRootStorageBudget.Limit ||
                GpuRootWindow.MinimumDenseStorageBytes(body, 1 << 27) <= GpuRootStorageBudget.Limit)
                throw new InvalidDataException($"Open Bones partner checkpoint budget for {required}");
        }
        CheckSharedEvent([]);
        CheckSharedEvent([curse]);
        Console.WriteLine($"BONES_ORDER_REUSE=PASS cases={cases} rootsPerCase=2048 disabled={disabled}");
        return 0;

        void CheckSharedEvent(NeowStructuredEffectSearchCondition[] conditions)
        {
            var query = SearchQuery.Empty with {
                OpeningRoute = new(Relics.NeowsBones),
                OpeningRouteRelicRequirement = new(Relics.NeowsBones, [Relics.GoldenPearl, Relics.LostCoffer]),
                StructuredOpeningEffects = conditions,
                EventResultConditions = [new(EventResultConditionKind.TrashHeapGrabCard,
                    new ModelKey("CARD", "ENTRENCH"))]
            };
            var request = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context),
                new("000000000000", 1 << 24, 30, 2, UseCompatibleSeedHash: true)).Plan
                ?? throw new InvalidDataException("Bones event fixture");
            var units = FamilyExecutionCoordinator.CreateRegisteredFamilies(request, true, true);
            var n = units.Single(body => body.FamilyId == "N.Neow");
            var e = units.Single(body => body.FamilyId == EventResultFamily.Id);
            var fusion = NeowEventFirstDrawGate.TryFusePrefix(request.Model, [n, e]);
            if (n.NeowFirstDrawSource is not { Plan.UsesStagedDense: true, Options.CompatibleSeedHash: true } ||
                fusion is null || !fusion.Body.Coverage.SequenceEqual(n.Coverage.Concat(e.Coverage)) ||
                fusion.Body.DensePrivateWordsAtBaseWindow != n.DensePrivateWordsAtBaseWindow ||
                fusion.Body.DenseGpuCheckpointBytesAtBaseWindow != n.DenseGpuCheckpointBytesAtBaseWindow ||
                NeowEventFirstDrawGate.TryFuseOrdered(request.Model, [n, e], fusion, compactInput: true) is not null)
                throw new InvalidDataException($"Staged Bones first draw: conditions={conditions.Length}, staged={n.NeowFirstDrawSource?.Plan.UsesStagedDense}, " +
                    $"compat={n.NeowFirstDrawSource?.Options.CompatibleSeedHash}, N={n.NumericRequirements}, E={e.NumericRequirements}, " +
                    $"draw={e.FirstDraw?.Group}, fusion={fusion?.Body.PhysicalRevision}");
        }

        void Check(ModelKey a, ModelKey b, NeowStructuredEffectSearchCondition[] conditions, bool reuse, bool equal,
            bool pinned = false, bool observesArrival = false, uint groups = 0)
        {
            cases++;
            var query = SearchQuery.Empty with {
                OpeningRoute = new(Relics.NeowsBones),
                OpeningRouteRelicRequirement = pinned ? new(Relics.NeowsBones, [a, b], BonesRouteOrderMode.ExactOrder)
                    : new(Relics.NeowsBones, [a, b]),
                StructuredOpeningEffects = conditions
            };
            var prepared = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, context), new("000000000000", 64, 1, 1));
            var plan = NeowReplayPlan.Compile((prepared.Plan ?? throw new InvalidDataException(prepared.Issue)).Model, false);
            string label = $"{a.Entry}+{b.Entry}/{string.Join(",", conditions.Select(c => c.SourceRelicKey.Entry))}/pinned={pinned}";
            if (!NeowFamilyGpuPlan.TryCreate(plan, out var gpu, out var issue) || gpu is null ||
                gpu.ReuseBonesOrder != (reuse && !disabled) || gpu.UsesIndependentBonesOrder(3) != (reuse && !disabled))
                throw new InvalidDataException($"{label} GPU reuse={gpu?.ReuseBonesOrder}, issue={issue}");
            if (gpu.UsesStagedDense && !gpu.UsesSingleBonesCheckpoint)
            {
                var request = prepared.Plan!;
                var body = new NeowFamily(request.Model, plan).Describe(FilterExecutionPreferences.From(request.RunOptions));
                bool borrow = !gpu.UseTerminalPair && NeowGpuOptimizations.Capture().Applicable(gpu, false).CurseFirst;
                int expected = borrow ? 1 + 3 * NeowFamilyGpuPlan.CurseCapacity : NeowFamilyGpuPlan.PairCapacity;
                if (body.DensePrivateWordsAtBaseWindow != expected)
                    throw new InvalidDataException(label + " staged private output must cover all intermediate writes");
                // The public 64M window still needs 256 MiB of output plus 192 MiB of curse records.
                if (GpuRootWindow.MinimumDenseStorageBytes(body, 1 << 26) < (448L << 20) ||
                    GpuRootWindow.MinimumDenseStorageBytes(body, 1 << 27) <= GpuRootStorageBudget.Limit)
                    throw new InvalidDataException(label + " omitted staged Bones storage");
            }
            if (!Beta110FastRelicCatalog.TryGetId(a, out var first) || !Beta110FastRelicCatalog.TryGetId(b, out var second))
                throw new InvalidDataException(label);
            if (observesArrival && (!gpu.UsesSingleBonesArrival ||
                (pinned && (gpu.Meta[12] != first || gpu.Meta[13] != second))))
                throw new InvalidDataException(label + " lost the observed pickup or its required order");
            if (reuse && (NeowBonesOrderReuse.CanShare(plan with { ExactOnly = ["UnprojectedGoal"] }, [first, second]) ||
                NeowBonesOrderReuse.CanShare(plan with { VanillaBonesOrderAuthority = false }, [first, second])))
                throw new InvalidDataException(label + " accepted an additional goal or an unverified source");
            if (a == Relics.PrecariousShears &&
                NeowBonesOrderReuse.CanShare(plan with { RemovableBasicStrikes = 1 }, [first, second]))
                throw new InvalidDataException(label + " accepted insufficient duplicate Strikes");
            int differences = 0, passed = 0;
            int offset = checked((int)gpu.Meta[NeowKaleidoscopeDrawGate.OffsetIndex]);
            if (disabled) groups = 0;
            if ((groups != 0) != (offset != 0) || offset != 0 && gpu.Conditions[offset + 4] != groups)
                throw new InvalidDataException($"{label} group draw gate admission");
            int rejected = 0;
            for (ulong root = 0; root < 2048; root++)
            {
                var rewards = new Beta110FastRng(unchecked(root + NeowSingleplayerReplay.RewardsHash));
                bool forward = NeowSingleplayerReplay.Route(root, plan, first, second, rewards);
                bool reverse = NeowSingleplayerReplay.Route(root, plan, second, first, rewards);
                if (forward != reverse) differences++;
                if (forward) passed++;
                if (offset != 0)
                {
                    bool possible = false;
                    for (int item = 0; item < 6; item++)
                    {
                        uint rarity = (uint)(rewards.NextDouble() * 4294967296.0);
                        uint rank = (uint)(rewards.NextDouble() * 4294967296.0);
                        rewards.NextDouble();
                        if ((groups & (1u << (item / 3))) != 0 && rarity >= gpu.Conditions[offset] &&
                            rarity <= gpu.Conditions[offset + 1] && rank >= gpu.Conditions[offset + 2] &&
                            rank <= gpu.Conditions[offset + 3]) possible = true;
                    }
                    if (!possible && (forward || reverse)) throw new InvalidDataException($"{label} lost {root}");
                    if (!possible) rejected++;
                }
            }
            if (offset != 0 && rejected == 0) throw new InvalidDataException(label + " draw gate rejected no roots");
            if ((differences == 0) != equal || passed is 0 or 2048)
                throw new InvalidDataException($"{label} route differences={differences} first order passed={passed}");
        }
    }
}
