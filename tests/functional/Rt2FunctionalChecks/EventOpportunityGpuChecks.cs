using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;

internal static class EventOpportunityGpuChecks
{
    internal static int Run()
    {
        using var device = RenderingServer.CreateLocalRenderingDevice() ?? throw new InvalidOperationException("EventOpportunity.NoGpu");
        var dense = FamilyCandidateSet.Dense(new SearchBatch(1UL << 40, 2053));
        var sparse = FamilyCandidateSet.FromSortedAbi1(new SearchBatch((1UL << 40) + 2053, 1 << 20),
            Enumerable.Range(0, 517).Select(i => (ulong)i * 2017).ToArray());
        int cases = 0, dispatches = 0;
        foreach (var (version, slot, players) in new[] { ("0.114.0", 0, 1), ("0.114.0", 2, 3), ("0.111.0", 1, 2) })
        {
            var hero = BaseGameModelKeys.Characters.Ironclad;
            var authority = Beta110FastSearchFixtureAuthority.CreateBeta111(hero, 10, slot, players, version);
            var context = new SearchContext(RuntimeProfileId.Beta111, hero, 10, authority,
                new(version, version, "beta", "opportunity-gpu-fixture", true, ""), SearchEvaluationAssumptions.BroadDefault);
            foreach (var row in Conditions(context))
            {
                var query = SearchQuery.Empty with { EventResultConditions = row };
                var compiled = SearchCompiler.CompilePlayer(query, context);
                var request = SearchPreparationCompiler.Compile(compiled, new("000000000000", 2053, 10, 1));
                if (request.Plan is null) throw new InvalidOperationException(request.Issue);
                var model = request.Plan.Model;
                var reference = new EventResultFamilyPlan(model, prepareGpu: false);
                string description = $"{version}/{slot}/" + string.Join('+', row.Select(c => $"{c.Kind}.{c.RelicRarityBranch}.{c.RelicRaritySelection}"));
                var samples = new[] { dense, sparse }.Select(input => (Input: input, Expected: input.EnumerateLogicalOrdinals()
                    .Where(i => reference.Reference(Beta111Profile.Instance.ComputeRootSeed(Beta110SeedCodec.FormatOrdinal(input.Batch.GlobalCandidate(i)))))
                    .ToArray())).ToArray();
                if (samples.Any(s => s.Expected.Length == 0 || s.Expected.Length == s.Input.Count))
                    throw new InvalidOperationException("EventOpportunity.MissingWitness:" + description);
                foreach (var variant in new[] { GpuNumericalVariant.NativeFloat64, GpuNumericalVariant.IntegerRne })
                {
                    var plan = new EventResultFamilyPlan(model, numericalVariant: variant);
                    if (!plan.GpuSupported || plan.Conditions.Length != row.Length)
                        throw new InvalidOperationException($"EventOpportunity.IncompleteGpuPlan:{description}:{variant}:{plan.GpuPreparationFailureDetail}");
                    using var gpu = new EventResultFamilyGpuExecutor(device, plan);
                    foreach (var sample in samples)
                    {
                        var result = gpu.Execute(sample.Input, default, out var metrics);
                        if (metrics.Dispatches == 0 || !result.EnumerateLogicalOrdinals().SequenceEqual(sample.Expected))
                            throw new InvalidOperationException($"EventOpportunity.GpuMismatch:{description}:{variant}:dense={sample.Input.IsDense}");
                        dispatches += metrics.Dispatches;
                    }
                }
                Console.WriteLine($"OPPORTUNITY_GPU_CASE {description};dense={samples[0].Expected.Length};compact={samples[1].Expected.Length}");
                cases++;
            }
        }
        Console.WriteLine($"EVENT_OPPORTUNITY_GPU_PASS cases={cases};actualDispatches={dispatches};device={device.GetDeviceName()};nativeFloat64AndIntegerRne=true");
        return 0;
    }

    private static IEnumerable<EventResultSearchCondition[]> Conditions(SearchContext context)
    {
        var randomDoll = new EventResultSearchCondition(EventResultConditionKind.DollRoomRandomRelic, EventOpportunityCatalog.Dolls[2]);
        var twoDolls = randomDoll with { Kind = EventResultConditionKind.DollRoomTakeSomeTimeRelic };
        yield return [randomDoll];
        yield return [twoDolls];
        if (context.Authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113) yield break;
        yield return [new(EventResultConditionKind.MuseumOfTortureOfferedRelic, EventOpportunityCatalog.MuseumRelics[1])];
        yield return [new(EventResultConditionKind.ThermaeNonupeipeDrinkRelic, EventOpportunityCatalog.ThermaeRelics[8])];
        foreach (var branch in EventOpportunityCatalog.RarityBranches)
        foreach (var selection in Enum.GetValues<EventRelicRaritySelection>())
        {
            var row = new EventResultSearchCondition(EventResultConditionKind.EventRelicRarityRoll, branch.EventKey)
            { RelicRarityBranch = branch.Branch, RelicRaritySelection = selection, RelicRarity = EffectRelicRarity.Common };
            if (row.IsValid) yield return [row];
        }

        var starter = new MorphicGroveCard(new("CARD", "STRIKE_IRONCLAD"), "IRONCLAD", "Attack", "Basic", 0, 1, true, true, null);
        var choices = new[] { starter with { CardKey = new("CARD", "ANGER"), Rarity = "Common" },
            starter with { CardKey = new("CARD", "OFFERING"), Rarity = "Rare" } };
        var scenario = new MorphicGroveScenario(context.Authority, new("Two authored initial basics in Morphic Grove", true, false, null),
            [new("basic:0", starter, choices), new("basic:1", starter, choices)]);
        yield return [new(EventResultConditionKind.MorphicGroveGroupInitialBasicsContains, choices[0].CardKey)
            { MorphicGroveScenario = scenario, MorphicGroveSecondCard = choices[1].CardKey }, twoDolls];
    }
}
