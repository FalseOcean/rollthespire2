using RolltheSpire2.Core.Seed;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.FamilyExecution;

internal sealed class TransformationAggregateGpuPlan
{
    internal const int WindowCapacity=1<<20;
    internal const int FullTargetCapacity=1<<24;
    internal const string FullTargetRevision="T.Gpu.FullTarget.LeafyFirst.Carry8.20260922.v2";
    internal const string GenericRevision="T.Gpu.InitialBasicsAggregate.PackedSeed12.OpeningConstant.20260929.v4";
    internal static string Experiment => Environment.GetEnvironmentVariable("RT2_T_FULL_TARGET_EXPERIMENT") ?? "";
    internal static string BonesControl
    {
        get
        {
            string mode = Environment.GetEnvironmentVariable("RT2_T_BONES_EXPERIMENT") ?? "";
            return mode is "" or "baseline" or "optimized" ? mode : throw new InvalidOperationException("UnknownTBonesControl:" + mode);
        }
    }
    // Baseline is retained for controlled comparisons; production uses the admitted
    // numerical implementation without imposing an allocation/order on the planner.
    internal static bool UsesBonesOptimization(TransformationAggregateNumericalPlan p) => BonesControl != "baseline" && p.Closed &&
        p.Condition.Opening == TransformationOpening.BonesLeafyNewLeaf && p.Neow is { } n &&
        n.Authority.BonesEligibleRelicIds.Distinct().Count() == n.Authority.BonesEligibleRelicIds.Length;
    private static bool AllDrawsRequired(TransformationAggregateNumericalPlan p) => p.Condition.Predicate == TransformationAggregatePredicate.RareCountAtLeast
        ? p.Condition.MinimumRareCount == p.Condition.OpportunityCount
        : p.Condition.TargetMultiset.Count == p.Condition.OpportunityCount;
    internal static bool UsesFullTarget(TransformationAggregateNumericalPlan p) => Experiment != "baseline" && p.Closed &&
        (p.Condition.Opening == TransformationOpening.LeafyPoultice &&
         p.Condition.Predicate == TransformationAggregatePredicate.ContainsMultiset &&
         p.Condition.TargetMultiset.Count == p.Condition.OpportunityCount || UsesBonesOptimization(p) && AllDrawsRequired(p));
    internal bool BonesOptimized { get; }
    internal bool NewLeafTracked { get; }
    internal bool ClosedBonesTracked { get; }
    internal bool EntryIdentityTracked => NewLeafTracked || ClosedBonesTracked;
    internal const string EntryIdentityRevision = ".EntryIdentityTracked.20261030.v1";
    private static bool CaptureEntryIdentity() => Environment.GetEnvironmentVariable("RT2_T_ENTRY_IDENTITY")?.Trim().ToLowerInvariant() switch {
        null or "" or "default" or "track" => true,
        "off" => false,
        var mode => throw new InvalidOperationException("T.UnknownEntryIdentityExperiment:" + mode)
    };
    internal bool FullTarget { get; }
    internal bool AncientFixedPool { get; }
    internal bool ScopedCount { get; }
    internal bool ScopedJoint { get; }
    private bool PartialRows { get; }
    private bool HasEventPrefix { get; }
    private bool RareRemainder { get; }
    private bool LimitTargetCopies { get; }
    internal bool ScopedCountInterval { get; }
    internal TransformationCountPrefix? RequiredDrawPrefix { get; private set; }
    private PackedCountShader? Frame { get; set; }
    internal bool UsesDenseTiles => RequiredDrawPrefix is not null || Frame is not null;
    internal bool UsesModern113 { get; }
    internal bool PrefixReuse { get; }
    internal const string PrefixReuseRevision = ".DensePrefixReuse.20261027.v1";
    private static bool CapturePrefixReuse() => Environment.GetEnvironmentVariable("RT2_T_GPU_PLAN_EXPERIMENT") switch {
        null or "" or "off" or "baseline" => false,
        "prefix" => true,
        var mode => throw new InvalidOperationException("T.UnknownGpuPlanExperiment:" + mode)
    };
    internal GpuNumericalVariant NumericalVariant { get; }
    internal GpuNumericRequirements NumericRequirements => Supported ? GpuIntegerNumerics.Requirements(NumericalVariant) : GpuNumericRequirements.None;
    internal string NumericalRevision => NumericalVariant == GpuNumericalVariant.IntegerRne ? ".IntegerRne.20261025.v1" : "";
    internal string Revision(bool compact) => AncientFixedPool ?
        (ScopedJoint ? (PartialRows ? "T.Gpu.ScopedJoint.NecessaryRows.20261201.v1." : "T.Gpu.ScopedJoint.20261125.v1.") : HasEventPrefix ? "T.Gpu.ScopedStreamCount.EventPrefix.20261124.v1." : ScopedCount ? "T.Gpu.ScopedStreamCount.20261124.v2." : "T.Gpu.Ancient.FixedPool.PrefixTable.20261121.v1.") +
        (RareRemainder ? (LimitTargetCopies ? "ExactCopies." : "") + "RareRemainder.20261125.v1." : "") +
        (compact ? "CompactAbi1" : "Dense") + (ScopedCountInterval ? ".ScopedCountInterval.20261206.v1" : "") +
        (Frame is not null ? ".PackedBounds.20261228.v1" : RequiredDrawPrefix is not null ? ".RequiredDrawPrefix.20261228.v3" : "") +
        (UsesDenseTiles ? compact ? ".CompactSuffixProducts.20261213.v1" : ".PairedSuffixTiles.20261213.v2" : "") +
        NumericalRevision + GpuRngRotation.Revision :
        (BonesOptimized ? "T.Gpu.BonesTracked."+(FullTarget?"TransformFirst.Carry8.AllRequired":"OpeningFirst.Generic")+".20261001.v1" :
        FullTarget?FullTargetRevision:GenericRevision)+"."+(compact?"CompactAbi1":"Dense")+".CanonicalAbi1Ready" + NumericalRevision +
        (EntryIdentityTracked ? EntryIdentityRevision : "") + (PrefixReuse ? PrefixReuseRevision : "") +
        (UsesModern113 ? ".Modern113" : "") + NeowIdentityOfferFacts.Revision + GpuRngRotation.Revision;
    internal int SeedsPerInvocation => FullTarget ? 8 : 1;
    internal int Capacity { get; } = WindowCapacity;
    internal uint[][] Buffers { get; }
    internal bool Supported { get; }
    internal TransformationAggregateGpuPlan() { Buffers = []; }
    internal TransformationAggregateGpuPlan(TransformationAncientNumericalPlan plan,
        GpuNumericalVariant numericalVariant) : this(plan.PackGpu(), numericalVariant) =>
        BindRequiredDrawPrefix(plan.CompileRequiredDrawPrefix());
    internal TransformationAggregateGpuPlan(ScopedTransformationCountPlan plan,
        GpuNumericalVariant numericalVariant, ScopedTransformationCountPlan.DrawInterval? drawInterval) : this(plan.PackGpu(), numericalVariant)
    {
        ScopedCount = true;
        HasEventPrefix = plan.HasEventPrefix;
        RareRemainder = plan.RequiresRareRemainder;
        LimitTargetCopies = plan.LimitTargetCopies;
        if (drawInterval is { } i)
        {
            Buffers[0] = [(uint)i.Required, (uint)i.Draws, (uint)i.Offset, (uint)(i.Offset >> 32),
                (uint)i.Lower, (uint)(i.Lower >> 32), (uint)i.Upper, (uint)(i.Upper >> 32)];
            ScopedCountInterval = true;
        }
        BindRequiredDrawPrefix(plan.CompileRequiredDrawPrefix());
    }
    internal TransformationAggregateGpuPlan(ScopedTransformationGeneralPlan plan,
        GpuNumericalVariant numericalVariant) : this(plan.PackGpu(), numericalVariant)
    {
        ScopedJoint = true;
        PartialRows = plan.PartialCoverage is not null;
        RareRemainder = plan.NeedsAllDraws;
        BindRequiredDrawPrefix(plan.CompileRequiredDrawPrefix());
    }
    private TransformationAggregateGpuPlan(uint[][] buffers, GpuNumericalVariant numericalVariant)
    {
        if (numericalVariant is not (GpuNumericalVariant.NativeFloat64 or GpuNumericalVariant.IntegerRne))
            throw new ArgumentOutOfRangeException(nameof(numericalVariant));
        NumericalVariant = numericalVariant;
        AncientFixedPool = true;
        PrefixReuse = true;
        UsesModern113 = true;
        Supported = true;
        Buffers = buffers;
    }
    internal TransformationAggregateGpuPlan(TransformationAggregateNumericalPlan p,
        GpuNumericalVariant numericalVariant = GpuNumericalVariant.NativeFloat64, bool? prefixReuse = null, bool? entryIdentity = null)
    {
        if (numericalVariant is not (GpuNumericalVariant.NativeFloat64 or GpuNumericalVariant.IntegerRne))
            throw new ArgumentOutOfRangeException(nameof(numericalVariant));
        NumericalVariant = numericalVariant;
        UsesModern113 = p.UsesModern113;
        var n=p.Neow; var groups=p.DrawGroups;
        BonesOptimized = UsesBonesOptimization(p);
        FullTarget = UsesFullTarget(p);
        Capacity = FullTarget && Experiment != "full1m" ? FullTargetCapacity : WindowCapacity;
        Supported=p.Closed && (n is null || n.Authority.PlayerSlotIndex == 0 && n.Authority.EligibleCurseRelicIds.Length is >0 and <=32 &&
            (!p.Condition.IsBones || n.Authority.BonesEligibleRelicIds.Length is >=2 and <=32)) && groups.Length<=7 && groups.All(g=>g.Pools.Length<=2);
        bool entryTracking = entryIdentity ?? CaptureEntryIdentity();
        bool newLeafUnique = true;
        var newLeafPositions = new List<uint>();
        ClosedBonesTracked = entryTracking && Supported && p.Condition.Opening == TransformationOpening.BonesLeafyOther &&
            n is not null && n.Authority.BonesEligibleRelicIds.Distinct().Count() == n.Authority.BonesEligibleRelicIds.Length;
        PrefixReuse = (prefixReuse ?? CapturePrefixReuse()) && Supported && !FullTarget;
        var meta=new List<uint>(new uint[32]); var data=new List<uint>();
        uint Add(IEnumerable<uint> values) { uint o=(uint)data.Count;data.AddRange(values);return o; }
        void Hash(int at,ulong hash){meta[at]=(uint)hash;meta[at+1]=(uint)(hash>>32);}
        meta[0]=p.Condition.IsBones ? 3u : (uint)p.Condition.Opening; meta[1]=(uint)p.Condition.Predicate; meta[2]=(uint)p.Condition.MinimumRareCount;
        meta[3]=(uint)p.Condition.OpportunityCount; meta[4]=(uint)p.Condition.TargetMultiset.Count;
        meta[5]=(uint)groups.Length; meta[6]=32;
        Hash(13,XxHash64.Hash("NEOW"u8,0)); Hash(15,UsesModern113 ? NeowFamilyReplay.NonCombatHash : NeowFamilyReplay.RewardsHash);
        meta[18]=Beta110FastRelicCatalog.LeafyPoultice;
        meta[19]=Beta110FastRelicCatalog.NeowsBones;meta[20]=p.Condition.IsBones && Beta110FastRelicCatalog.TryGetId(p.Condition.BonesCompanion,out byte companion) ? companion : Beta110FastRelicCatalog.NewLeaf;
        if(n is not null)
        {
            var a=n.Authority;meta[7]=(uint)a.EligibleCurseRelicIds.Length;meta[8]=Add(a.EligibleCurseRelicIds.Select(i=>(uint)i));
            meta[9]=(uint)a.BonesEligibleRelicIds.Length;meta[10]=Add(a.BonesEligibleRelicIds.Select(i=>(uint)i));
            meta[11]=(uint)meta.Count;
            foreach(byte curse in a.EligibleCurseRelicIds)
            {
                byte[] positive=a.Identity.ForCurse(curse).FixedCandidates.ToArray();
                meta.Add(Add(positive.Select(i=>(uint)i)));meta.Add((uint)positive.Length);
                // New Leaf is a fixed positive identity, never one of the three
                // two-choice append pairs. Track only its proven unique occurrence.
                newLeafUnique &= positive.Count(id => id == Beta110FastRelicCatalog.NewLeaf) <= 1;
                int position = Array.IndexOf(positive, Beta110FastRelicCatalog.NewLeaf);
                newLeafPositions.Add(position < 0 ? uint.MaxValue : (uint)position);
            }
        }
        void PackGroups((ulong Hash, int Prefix, int[][] Pools)[] draws)
        {
            foreach(var group in draws)
            {
                meta.Add((uint)group.Hash);meta.Add((uint)(group.Hash>>32));meta.Add((uint)group.Prefix);meta.Add((uint)group.Pools.Length);
                foreach(var pool in group.Pools)
                {
                    // Low bits identify target instances; bit 31 marks a legal Rare remainder.
                    meta.Add(Add(pool.Select(id=>p.Condition.Predicate==TransformationAggregatePredicate.RareCountAtLeast
                        ? (p.IsRare(id)?1u:0u) : p.TargetBits(id) | (p.Condition.RequiresRareRemainder && p.IsRare(id) ? 0x80000000u : 0u))));meta.Add((uint)pool.Length);
                }
                for(int i=group.Pools.Length;i<2;i++){meta.Add(0);meta.Add(0);}
            }
        }
        meta[6]=(uint)meta.Count;
        PackGroups(groups);
        if (p.HasTwoSharedTransformOrders)
        {
            meta[30]=(uint)meta.Count;
            PackGroups(p.Groups(true));
        }
        NewLeafTracked = entryTracking && Supported && p.Condition.Opening == TransformationOpening.NewLeaf && newLeafUnique;
        if (NewLeafTracked)
        {
            meta[27] = checked((uint)meta.Count);
            meta.AddRange(newLeafPositions);
        }
        if (ClosedBonesTracked)
        {
            int p0 = Array.IndexOf(n!.Authority.BonesEligibleRelicIds, checked((byte)meta[18]));
            int p1 = Array.IndexOf(n.Authority.BonesEligibleRelicIds, checked((byte)meta[20]));
            meta[28] = p0 < 0 ? 32u : (uint)p0;
            meta[29] = p1 < 0 ? 32u : (uint)p1;
        }
        Buffers=[meta.ToArray(),data.ToArray()];
    }
    private void BindRequiredDrawPrefix(TransformationCountPrefix? prefix)
    {
        var form = ScopedCountInterval ? CountLayout.Layout.Interval : ScopedJoint ? CountLayout.Layout.Joint :
            ScopedCount ? CountLayout.Layout.Scoped : CountLayout.Layout.Ancient;
        var counts = CountLayout.Read(Buffers, new(form, HasEventPrefix, RareRemainder, LimitTargetCopies, PartialRows));
        if (counts != null)
        {
            prefix = TransformationGate.Select(counts, prefix);
            Frame = PackedCountShader.Select(Buffers, counts, prefix);
            if (Frame is { } packed) Buffers[0] = [..Buffers[0], ..packed.Words];
        }
        RequiredDrawPrefix = prefix;
        if (prefix is not null) Buffers[0] = [..Buffers[0], ..prefix.Words];
    }

    internal string ShaderSource(bool compactOnly = false)
    {
        // Audited shared seed codec / xxHash / xoshiro body only. No E predicate
        // or N output condition is secretly executed outside the T atom.
        string source=FamilyGpuComputeUtility.LoadEmbeddedShader("Beta111GpuEventResult.comp.glsl");
        string rng=source[source.IndexOf("uint64_t s0;",StringComparison.Ordinal)..source.IndexOf("bool evaluate_event_results",StringComparison.Ordinal)];
        if (FullTarget)
        {
            // Reuse the mature N dense Carry8 codec, without N semantic predicates.
            string donor = FamilyGpuComputeUtility.LoadEmbeddedShader("NeowSingleplayerDonor.glsl");
            rng = "#define T_FULL_TARGET\n" + rng[..rng.IndexOf("uint64_t prime1()",StringComparison.Ordinal)] +
                donor[donor.IndexOf("uint alphabet_byte(",StringComparison.Ordinal)..donor.IndexOf("uint64_t identity_permutation(",StringComparison.Ordinal)];
        }
        else
        {
            // Keep the existing RNG body, using the shared canonical packed
            // visible-seed codec/xxHash instead of the loop-and-array codec.
            rng = rng[..rng.IndexOf("uint64_t prime1()",StringComparison.Ordinal)] +
                FamilyGpuComputeUtility.LoadEmbeddedShader("VisibleSeedRootHashCommon.glsl");
        }
        if (AncientFixedPool)
        {
            string ancient = FamilyGpuComputeUtility.LoadEmbeddedShader("TransformationAncientFixedPool.comp.glsl")
                .Replace("/*__RNG__*/", rng, StringComparison.Ordinal)
                .Replace("/*__SCOPED_COUNT__*/", (ScopedJoint ? "#define SCOPED_JOINT" :
                    ScopedCountInterval ? "#define SCOPED_COUNT_INTERVAL" : ScopedCount ? "#define SCOPED_COUNT" : "") +
                    (HasEventPrefix ? "\n#define EVENT_PREFIX" : "") + (RareRemainder ? "\n#define RARE_REMAINDER" : "") +
                    (LimitTargetCopies ? "\n#define LIMIT_TARGET_COPIES" : ""), StringComparison.Ordinal)
                .Replace("/*__COUNTERS__*/", (ScopedJoint ? Buffers[0][0] : ScopedCount ? 0u : Buffers[0][7]).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("/*__PREFIX__*/", FamilyGpuComputeUtility.LoadEmbeddedShader("NeowSeedPrefixTable.glsl"), StringComparison.Ordinal);
            if (ScopedCountInterval)
            {
                const string scopedCount = "#elif defined(SCOPED_COUNT)";
                if (!ancient.Contains(scopedCount, StringComparison.Ordinal))
                    throw new InvalidOperationException("T.ScopedCountIntervalShaderSeamChanged");
                string interval = FamilyGpuComputeUtility.LoadEmbeddedShader("TransformationScopedCountInterval.glsl");
                ancient = ancient.Replace(scopedCount, interval.TrimEnd() + "\n" + scopedCount, StringComparison.Ordinal);
            }
            if (Frame is { } compiled)
                ancient = compiled.Splice(ancient);
            else if (RequiredDrawPrefix is { } prefix)
            {
                string helper = prefix.Shader(Buffers[0].Length - prefix.Words.Length, "plan.v", wholeFollows: true);
                ancient = GpuIntegerNumerics.ReplaceUnique(ancient, "void main() {", helper + "\nvoid main() {", "T");
                ancient = GpuIntegerNumerics.ReplaceUnique(ancient, "if (matches(root))",
                    "if (may_supply_prefix(root) && matches(root))", "T");
            }
            if (UsesDenseTiles)
            {
                // Sparse ordinals use the same immutable two-character products
                // for both public and private input. Only dense input uses tiles.
                ancient = compactOnly
                    ? GpuIntegerNumerics.ReplaceUnique(ancient, "void main() {",
                        GpuSeedOrdinalPrefix.ProductLookup() + "\nvoid main() {", "T")
                    : GpuSeedOrdinalPrefix.WithDenseTiles(ancient, "void main() {",
                        "may_supply_prefix(root) && matches(root)", "T");
                ancient = GpuIntegerNumerics.ReplaceUnique(ancient, "prefix ^ (uint64_t(tail) * prime1())",
                    "prefix ^ (suffix_product(suffix / 1156u) + (suffix_product(suffix % 1156u) << 16u))", "T");
            }
            return NumericalVariant == GpuNumericalVariant.IntegerRne ? TransformationAggregateGpuNumericalSource.IntegerRne(ancient) : ancient;
        }
        string body=FamilyGpuComputeUtility.LoadEmbeddedShader("TransformationAggregate.comp.glsl");
        if (!FullTarget)
        {
            // The opening mode is immutable for this packed plan. Let the shader
            // compiler remove other opening bodies; pool/target values stay data.
            const string seam="uint mode=plan.v[0];";
            if (!body.Contains(seam,StringComparison.Ordinal)) throw new InvalidOperationException("T.OpeningShaderSeam");
            body=body.Replace(seam,"uint mode="+Buffers[0][0].ToString(System.Globalization.CultureInfo.InvariantCulture)+"u;",StringComparison.Ordinal);
        }
        string defines = BonesOptimized || ClosedBonesTracked ? "\n#define T_BONES_TRACKED" : "";
        if (ClosedBonesTracked) defines += "\n#define T_BONES_ENTRY_PREPARED";
        if (NewLeafTracked) defines += "\n#define T_NEWLEAF_TRACKED";
        if (BonesOptimized && FullTarget && Buffers[0][1] == 0) defines += "\n#define T_ALL_RARE";
        if (UsesModern113) defines += "\n#define T_MODERN113";
        if (Buffers[0][30] != 0) defines += "\n#define T_TWO_TRANSFORM_ORDERS";
        body = body.Replace("#version 450", "#version 450" + defines, StringComparison.Ordinal);
        string assembled = body.Replace("/*__RNG__*/",rng,StringComparison.Ordinal);
        if (PrefixReuse) assembled = TransformationAggregateGpuPrefixSource.Apply(assembled);
        return NumericalVariant == GpuNumericalVariant.IntegerRne ? TransformationAggregateGpuNumericalSource.IntegerRne(assembled) : assembled;
    }
}
