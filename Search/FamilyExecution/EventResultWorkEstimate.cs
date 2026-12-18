using RolltheSpire2.Core.Events;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class EventResultWorkEstimate
{
    private static (double Cpu, double Gpu, string Evidence) Work(EventResultFamilyPlan plan,
        IEnumerable<EventResultSearchCondition> conditions)
    {
        var rows = conditions.ToArray();
        bool trash = rows.Any(c => c.Kind is EventResultConditionKind.TrashHeapGrabCard or EventResultConditionKind.TrashHeapDiveRelic);
        bool fake = rows.Any(c => c.Kind == EventResultConditionKind.FakeMerchantOfferedFakeRelic);
        bool color = rows.Any(c => c.Kind == EventResultConditionKind.ColorfulPhilosophersOfferedColor);
        int colors = color ? plan.Authority.ColorfulCandidates().Length : 0;
        int transforms = rows.Count(c => EventResultTransformSemantics.IsTransform(c.Kind));
        int scalar = rows.Select(c => c.Kind).Distinct().Count(k => k is EventResultConditionKind.TrialCase or
            EventResultConditionKind.TinkerTimeTypeAndRider);
        int opportunities = rows.Count(c => EventOpportunitySemantics.IsEventLocalOpportunity(c.Kind));
        // Trash shares one fact; Fake shuffles once; Color processes its actual
        // inventory. Transform predicates retain their own numerical generation.
        double cpu = 30 + (trash ? 45 : 0) + (fake ? 120 : 0) + 90 * colors +
            rows.Where(c => EventResultTransformSemantics.IsTransform(c.Kind)).Sum(c =>
                c.Kind == EventResultConditionKind.MorphicGroveGroupInitialBasicsContains ? 35 : 20) +
            20 * scalar + 160 * opportunities + 4 * Math.Max(0, rows.Length - 1);
        double gpu = .35 + (trash ? .3 : 0) + (fake ? .7 : 0) + .08 * colors +
            .25 * transforms + .15 * (scalar + opportunities) + .04 * Math.Max(0, rows.Length - 1);
        return (cpu, gpu, $"E.OperatorGroupAndWhitelistAnchors;TrashFacts={(trash ? 1 : 0)};FakeFacts={(fake ? 1 : 0)};" +
            $"ColorInventory={colors};TransformCalls={transforms};ScalarGroups={scalar};ConditionalOpportunities={opportunities};Comparisons={rows.Length};" +
            "SharedFactsOnce;NoTargetOrFullPredicateOrderKey;NoEarlyRejectDiscount");
    }

    internal static FamilyPhysicalQuote? Gpu(EventResultFamilyPlan plan, FamilyPhysicalQuoteRequest g)
    {
        if (plan.NumericalVariant == GpuNumericalVariant.NativeFloat64 &&
            plan.TransformIntervalSecondDrawReach is double secondDraw)
        {
            // Dense draws share the suffix table at both the base and larger
            // windows. Compact inputs retain their ordinal lookup. A second
            // draw can be needed for any active lane in a group of 32.
            double active = Math.Min(1, 32 * secondDraw);
            double emission = plan.Survival.SurvivalProbability ?? 1;
            bool denseTiles = !g.CompactInput;
            double first = denseTiles ? .024 : .14;
            double second = denseTiles ? .016 : .03;
            double prelude = plan.TransformIntervalPrefix == 0 ? 0 : second;
            double ns = first + prelude + second * active + .22 * emission;
            return FamilyCoarsePricing.Gpu("E.EventResult", "E.TransformIntervals", ns, plan.Capacity, g,
                (denseTiles ? "E.DenseDrawTiles.20261213" : "E.PrefixIntervalDenseCompact.20261207") +
                $";FirstNs={first};PreludeNs={prelude};SecondNs={second};SecondDrawReach={secondDraw:G17};" +
                $"Active32UpperBound={active:G17};ExpectedEmission={emission:G17};T.FixedPoolOutputAnchor", 100);
        }
        var work = Work(plan, plan.Conditions);
        return FamilyCoarsePricing.Gpu("E.EventResult", "E.OperatorFacts", work.Gpu,
            plan.Capacity, g, work.Evidence, 100);
    }

    internal static FamilyPhysicalQuote? Cpu(EventResultFamilyPlan plan, int workers, FamilyPhysicalQuoteRequest g,
        EventResultCpuPlan? compiled = null, int capacity = 65536)
    {
        if (plan.CpuTwoDrawReach is double secondDraw)
        {
            // Keep the 30 ns canonical root/output anchor. A closed two-draw
            // Grove measured 7.1–7.3 ns for rare pairs and 10.0–10.2 ns for
            // either draw. Allow one whole first-draw cost for each second draw.
            double nsPerInput = 30 + 8 * secondDraw + (g.CompactInput ? 17 : 0);
            return FamilyCoarsePricing.Cpu("E.EventResult", "E.TwoTransformDraws", nsPerInput, workers, g,
                FormattableString.Invariant($"E.CpuTwoTransformDraws;FirstDrawNs=30;SecondDrawNs=8;SecondDrawReach={secondDraw:R};NoPrefix"), capacity);
        }
        var work = Work(plan, compiled?.Remaining ?? plan.Conditions);
        double ns = work.Cpu;
        string evidence = work.Evidence;
        if (compiled is not null)
        {
            double reach = System.Numerics.BitOperations.PopCount(compiled.AllowedRemovalMask) / 4d;
            ns = 25 + reach * Math.Max(0, ns - 30);
            evidence += $";CompiledColorBase25;OwnRemainingReach={reach:G17}";
        }
        if (!plan.NumericalSupported) { ns *= 4; evidence += ";ReferenceProjectionConservativeWorkFactor=4"; }
        if (g.CompactInput) ns += 17;
        return FamilyCoarsePricing.Cpu("E.EventResult", compiled is null ? "E.OperatorFacts" : "E.CompiledColor",
            ns, workers, g, evidence, capacity);
    }
}
