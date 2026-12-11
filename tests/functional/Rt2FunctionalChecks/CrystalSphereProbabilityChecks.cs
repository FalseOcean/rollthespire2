using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;

internal static class CrystalSphereProbabilityChecks
{
    internal static void Run(SearchContext context, Action<bool, string> check)
    {
        static bool Near(double? value, double observed) => value is { } p && Math.Abs(p - observed) <= observed * 0.10;
        var original = context.Authority.EffectAuthority!;
        var input = SearchSelectivityInput.From(SearchCompiler.Compile(SearchQuery.Empty, context));
        var crystal = new EventResultSearchCondition(EventResultConditionKind.CrystalSphereRewards, new("EVENT", "CRYSTAL_SPHERE"))
            { CrystalDivinations = 3, CrystalTargetCards = [new("CARD", "OFFERING")] };
        var first = EventResultProbabilityEstimator.EstimateSingle(input, crystal);
        check(Near(first.Probability, 747186d / 1048576) && first.PricingClass == SearchSelectivityPricingClass.ModeledPriced,
            "modeled Offering estimate against the observed entry frequency");
        var eligibleRares = CrystalSphereSearchSemantics.Pool(original, 1, CrystalSphereSearchRelics.None, context.CharacterKey)!
            .Where(card => card.Rarity == EffectCardRarity.Rare).Select(card => card.CardKey).ToArray();
        SearchSelectivityEstimate WithLocked(params ModelKey[] locked)
        {
            var subset = original with { CharacterRewardPool = original.CharacterRewardPool!.Select(card =>
                locked.Contains(card.CardKey) ? card with { IsUnlockedInCapturedPool = false } : card).ToArray() };
            var ctx = context with { Authority = context.Authority.WithEffectAuthority(subset) };
            return EventResultProbabilityEstimator.EstimateSingle(SearchSelectivityInput.From(SearchCompiler.Compile(SearchQuery.Empty, ctx)), crystal);
        }
        check(Near(WithLocked(eligibleRares[..5]).Probability, 839593d / 1048576) &&
            WithLocked(eligibleRares[..5]).Probability > WithLocked(eligibleRares[^5..]).Probability &&
            Near(WithLocked(eligibleRares[^5..]).Probability, 792312d / 1048576),
            "same 20-card pool size, different live positions of Offering, same million boards");
        check(WithLocked(crystal.CrystalTargetCards![0]).Probability == 0, "locked target is absent from its actual pool");
        ModelKey newId = new("CARD", "MOD_REPLACES_OFFERING");
        var renamed = original with { CharacterRewardPool = original.CharacterRewardPool!.Select(c =>
            c.CardKey == crystal.CrystalTargetCards![0] ? c with { CardKey = newId, SourceModId = "PoolFixture" } : c).ToArray() };
        var renamedInput = SearchSelectivityInput.From(SearchCompiler.Compile(SearchQuery.Empty,
            context with { Authority = context.Authority.WithEffectAuthority(renamed) }));
        check(EventResultProbabilityEstimator.EstimateSingle(renamedInput, crystal with { CrystalTargetCards = [newId] }).Probability == first.Probability,
            "a mod card in the same position has the same modeled probability");
        var template = original.CharacterRewardPool!.First(c => c.EligibleForPostCombatRewardByPoolMembership && c.IsUnlockedInCapturedPool);
        NeowEffectCardSnapshot[] Pool(string id, int u, int r) => Enumerable.Range(0, u + r).Select(i => template with
        {
            CardKey = new("CARD", id + "_" + i), PoolOrder = i, IsMultiplayerOnly = false,
            Rarity = i < u ? EffectCardRarity.Uncommon : EffectCardRarity.Rare, SourceModId = "CrystalProbabilityFixture"
        }).ToArray();
        var own = Pool("NEW_CHARACTER", 39, 29);
        var other = Pool("OTHER_CHARACTER", 6, 15);
        var colorless = Pool("COLORLESS", 3, 13);
        ModelKey addedCharacter = new("CHARACTER", "NEW_CHARACTER");
        var effects = original with
        {
            CharacterRewardPool = own, CharacterRewardIdentityPoolExact = true,
            OtherCharacterPools = [new(addedCharacter, "added", 0, other)], OtherCharacterIdentityPoolsExact = true,
            NativeCharacterPoolOrder = [addedCharacter, context.CharacterKey], ColorlessRewardIdentityPoolExact = true,
            ColorlessRewardPool = [..colorless, own[^1], template with { IsUnlockedInCapturedPool = false }]
        };
        var live = context with { Authority = context.Authority.WithEffectAuthority(effects) };
        EventResultSearchCondition Query(int moves, CrystalSphereSearchRelics gear, EffectRelicRarity? tier, params ModelKey[] cards) =>
            crystal with { CrystalDivinations = moves, CrystalRelics = gear, RelicRarity = tier, CrystalTargetCards = cards };
        double? Estimate(params EventResultSearchCondition[] rows)
        {
            var compiled = SearchCompiler.Compile(SearchQuery.Empty with { EventResultConditions = rows }, live);
            return JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(compiled)).Probability;
        }
        const CrystalSphereSearchRelics none = CrystalSphereSearchRelics.None, gem = CrystalSphereSearchRelics.PrismaticGem,
            rug = CrystalSphereSearchRelics.DingyRug, wood = CrystalSphereSearchRelics.Driftwood;
        // verify_full_replay independently recounts the original receipts for the packaged snapshots.
        check(Near(Estimate(Query(3, none, null, own[^1].CardKey)), 538224d / 1048576), "modified character pool");
        check(Near(Estimate(Query(3, rug, null, colorless[^1].CardKey)), 403092d / 1048576), "expanded colorless pool and duplicate removal");
        check(Near(Estimate(Query(3, gem, null, other[6].CardKey)), 388890d / 1048576), "Prismatic uses other character in native order");
        var joint = Query(6, gem | rug, EffectRelicRarity.Rare, other[0].CardKey, colorless[^1].CardKey);
        check(Near(Estimate(joint), 5136d / 73728), "two named cards and a relic tier on one six-flip path");
        var u = Query(6, wood | rug, null, colorless[2].CardKey);
        var r = Query(6, wood | rug, EffectRelicRarity.Rare, colorless[^1].CardKey);
        check(Near(Estimate(u, r, r), 10880d / 73728) && Estimate(u, r) == Estimate(u, r, r), "Driftwood, same-branch conjunction and repeated rows");
        var three = Query(3, none, null, own[^1].CardKey);
        check(Estimate(three, three with { CrystalDivinations = 6 }) == Estimate(three), "the same target in six flips is implied by three");
        var mixed = CrystalSphereProbability.Estimate(SearchSelectivityInput.From(SearchCompiler.Compile(SearchQuery.Empty, live)),
            [three, Query(6, rug, EffectRelicRarity.Rare, colorless[^1].CardKey)], out var interval);
        check(mixed.Probability is null && interval is { } range && range.Low <= 26250d / 73728 && range.High >= 26250d / 73728,
            "distinct entry premises bound their shared-seed intersection without assuming independence");
        check(Estimate(Query(3, none, null, other[6].CardKey)) == 0, "foreign target requires its pool");
        var missing = live with { Authority = live.Authority.WithEffectAuthority(effects with { NativeCharacterPoolOrder = null }) };
        input = SearchSelectivityInput.From(SearchCompiler.Compile(SearchQuery.Empty, missing));
        check(EventResultProbabilityEstimator.EstimateSingle(input, Query(6, gem, null, other[6].CardKey)).Probability is null &&
            EventResultProbabilityEstimator.EstimateSingle(input, Query(6, gem, EffectRelicRarity.Rare)).Probability > 0,
            "missing Prismatic pool only affects named cards");

        var remote = effects.OtherCharacterPools![0];
        var gemGoal = Query(6, gem, null, other[6].CardKey);
        var independent = new EventResultSearchCondition(EventResultConditionKind.TrashHeapGrabCard, new("CARD", "ENTRENCH"));
        void RepeatedPool(IReadOnlyList<NeowEffectCardSnapshot> second, double? expected)
        {
            var duplicate = effects with { OtherCharacterPools = [remote, remote with { Cards = second }] };
            var source = live with { Authority = live.Authority.WithEffectAuthority(duplicate) };
            var compiled = SearchCompiler.Compile(SearchQuery.Empty with { EventResultConditions = [three, gemGoal, independent] }, source);
            var preview = RolltheSpire2.Ui.Pages.Search.WorkbenchProbabilityPreview.Compute(compiled, 1, 1, cpuOnly: true);
            check(preview.Events.Single(row => row.Key.CrystalRelics == gem).Value.Estimate.Probability == expected &&
                preview.Events.Single(row => row.Key.CrystalDivinations == 3).Value.Estimate.Probability > 0 &&
                preview.Events.Single(row => row.Key.Kind == independent.Kind).Value.Estimate.Probability == 0.1,
                "workbench retains independent results with a repeated Prismatic pool");
        }
        RepeatedPool(other.Select(card => card with { SourceAssembly = "SecondCapture" }).ToArray(), Estimate(gemGoal));
        RepeatedPool(Enumerable.Reverse(other).ToArray(), null);
    }
}
