using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

internal static class AncientOptionWorkEstimate
{
    internal static FamilyPhysicalQuote? Quote(AncientOptionPricingInput request, AncientOptionFamilyPlan plan,
        FamilyPhysicalQuoteRequest geometry, bool cpu, int workers = 1)
    {
        double ns = 0;
        var options = cpu ? plan.CpuOptionPlans : plan.OptionPlans;
        int trackedDarv = 0;
        foreach (var p in options)
        {
            if (cpu && plan.CpuTracksDarv(p))
            {
                // Rounded P1 reference for the eleven-group menu. The parent
                // advances once per group and the child checks at most one swap
                // per group. Early rejection can reduce this work.
                int groups = p.Pools.Count(pool => pool.Role == WorldFastAncientOptionPoolRole.DarvValid);
                ns += 64d * (groups + 1) / 12;
                trackedDarv++;
                continue;
            }
            double baseline = cpu ? p.Generator switch {
                WorldFastAncientOptionGeneratorKind.Darv => 275,
                WorldFastAncientOptionGeneratorKind.Nonupeipe or WorldFastAncientOptionGeneratorKind.Tanx or WorldFastAncientOptionGeneratorKind.Vakuu => 195,
                _ => 160
            } : p.Generator switch {
                WorldFastAncientOptionGeneratorKind.Darv => 1.8,
                WorldFastAncientOptionGeneratorKind.Nonupeipe or WorldFastAncientOptionGeneratorKind.Tanx => 1.35,
                WorldFastAncientOptionGeneratorKind.Tezcatara => .8,
                _ => 1.02
            };
            int referenceScratch = p.Generator switch {
                WorldFastAncientOptionGeneratorKind.Darv => 9,
                WorldFastAncientOptionGeneratorKind.Nonupeipe or WorldFastAncientOptionGeneratorKind.Tanx => 10,
                WorldFastAncientOptionGeneratorKind.Pael => 7,
                WorldFastAncientOptionGeneratorKind.Vakuu => 4,
                WorldFastAncientOptionGeneratorKind.Orobas => 2,
                _ => 3
            };
            // Source count changes can reuse the generator class without an exact
            // old pool-vector match. Summation is a conservative OR/AND envelope.
            double workScale = Math.Max(.5, (double)Math.Max(1, p.MaxScratchCount) / referenceScratch);
            ns += baseline * workScale;
            ns += p.Pools.Sum(pool => Math.Max(0, pool.Values.Length - 1)) * (cpu ? .8 : .003);
            ns += p.OtherUnlockedCharacters.Length * (cpu ? 3 : .02);
        }
        int probes = request.Evaluation.AncientBranchConditions.Sum(r => r.OptionAny.Count + r.SeaGlassTargetAny.Count) +
            request.Evaluation.AncientOptionFilters.Sum(f => f.Keys.Any.Count + f.Keys.All.Count + f.Keys.Ban.Count) +
            request.Evaluation.AncientSeaGlassTargetFilters.Sum(f => f.Keys.Any.Count + f.Keys.All.Count + f.Keys.Ban.Count);
        int referenceRows = plan.PricingReferenceRows;
        if (referenceRows > 0) ns += referenceRows * (cpu ? 640 : 4);
        if (options.Count == 0 && referenceRows == 0) ns = cpu ? 30 : .15;
        ns += probes * (cpu ? 5 : .03);
        string basis = FormattableString.Invariant($"A.AncientGenerators.20260910-FamilyCostClosure.20260913;Generators={options.Count};ReferenceRows={referenceRows};Scratch={plan.ScratchWords};Probes={probes};RuntimePoolCounts;GeneratorSumEnvelope;NoAssumedBranchReach;NumericalVariant={plan.NumericalVariant};IntegerUsesOperationEstimateNotNativeMeasurement");
        if (cpu && options.Count != plan.OptionPlans.Count) basis += $";ExcludedMenuRows={plan.OptionPlans.Count - options.Count}";
        if (trackedDarv != 0)
        {
            basis += $";DarvTrackedMenus={trackedDarv};Darv11GroupP1EstimateNs=64";
            if (geometry.CompactInput)
            {
                // A compact ordinal recovers its seed and hash once before
                // evaluating any menus. The dense menu anchor uses a bound root.
                ns += 24;
                basis += ";CompactRootRecoveryNs=24";
            }
        }
        return cpu ? FamilyCoarsePricing.Cpu("A.AncientOption", referenceRows > 0 ? "A.ReferenceRows" : "A.GeneratorWork", ns, workers, geometry, basis) :
            FamilyCoarsePricing.Gpu("A.AncientOption", "A.GeneratorWork", ns, plan.Capacity, geometry, basis, 160);
    }
}
