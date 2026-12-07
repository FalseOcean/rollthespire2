using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;

ModelKey[] uncommon = Enumerable.Range(0, 32)
    .Select(index => new ModelKey("CARD", $"U_{index:D2}"))
    .ToArray();
ModelKey[] rare = [new ModelKey("CARD", "R_ONLY")];
var authority = new Beta111MerchantColorlessAuthority(
    uncommon,
    rare,
    OrderedPoolExact: true,
    PoolIdentityHooksExact: true,
    RarityIdentityHooksExact: true,
    SuccessfulInitialInventoryShapeExact: true,
    RuntimeProfileId.Beta111,
    PlayerSlotIndex: 0,
    PlayersCount: 1,
    AuthorityFingerprint: "s-expected-cost-fixture");

var earlyStrict = new MerchantColorlessSlotCondition(1, MerchantColorlessSlot.Uncommon, uncommon[0]);
var lateStrict = new MerchantColorlessSlotCondition(5, MerchantColorlessSlot.Uncommon, uncommon[0]);
var earlyAlways = new MerchantColorlessSlotCondition(1, MerchantColorlessSlot.Rare, rare[0]);
var lateAlways = new MerchantColorlessSlotCondition(5, MerchantColorlessSlot.Rare, rare[0]);

Fixture early = Project([earlyStrict, lateAlways], []);
Fixture late = Project([earlyAlways, lateStrict], []);
RequireClose(early.Expected.FullFilteringWorkUnitsPerInput, late.Expected.FullFilteringWorkUnitsPerInput,
    "early/late fixtures must have the same full structural work");
RequireClose(early.Expected.FinalSurvival!.Value, 1d / uncommon.Length, "early final survival");
RequireClose(late.Expected.FinalSurvival!.Value, 1d / uncommon.Length, "late final survival");
Require(early.Expected.ExpectedFilteringWorkUnitsPerInput!.Value <
        late.Expected.ExpectedFilteringWorkUnitsPerInput!.Value * 0.5d,
    "Merchant 1 rejection must save later Merchant replay work");
Require(late.Expected.ExpectedToFullRatio!.Value > 0.95d,
    "late rejection must retain almost all full filtering work");

RequireClose(Reach(early, "S.MerchantReplay[1].RngAdvance"), 1d,
    "Merchant 1 replay is fully paid before its slot can reject");
RequireClose(Reach(early, "S.MerchantReplay[2].RngAdvance"), 1d / uncommon.Length,
    "Merchant 2 is reached only after the Merchant 1 slot passes");
RequireClose(Reach(early, "S.Merchant[1].SlotIdentityProbe[0]"), 1d,
    "slot mismatch is tested only after Merchant 1 replay");
double earlyPlanRowScans = early.Expected.Segments
    .Where(segment => segment.Name.Contains("MaximumOrdinal", StringComparison.Ordinal) ||
                      segment.Name.Contains("PlanRowScan", StringComparison.Ordinal))
    .Sum(segment => segment.FullWorkUnits);
RequireClose(earlyPlanRowScans, 2d * (5d + 1d),
    "full cost must include one maximum-ordinal scan and repeated row scans at every reached Merchant");
Require(early.Full.Evidence.Contains("PlanRowScans=12", StringComparison.Ordinal),
    "flat S ledger must expose the repeated plan-row scan count");

var ordered = new MerchantColorlessSequenceSearchCondition(
    5,
    CombatRewardSequenceOrderMode.Ordered,
    MerchantColorlessSlot.Uncommon,
    [uncommon[0], null, uncommon[1], null, null]);
Fixture orderedFixture = Project([], [ordered]);
RequireClose(orderedFixture.Expected.FinalSurvival!.Value, 1d / uncommon.Length / uncommon.Length,
    "ordered concrete slots use replacement-draw positional probability");
for (int merchant = 1; merchant <= 5; merchant++)
    RequireClose(Reach(orderedFixture, $"S.MerchantReplay[{merchant}].RngAdvance"), 1d,
        "ordered sequence cannot reject before its declared horizon");
RequireClose(Reach(orderedFixture, "S.Merchant[5].OrderedTargetProbe[0,0]"), 1d,
    "first ordered target reach");
RequireClose(Reach(orderedFixture, "S.Merchant[5].OrderedTargetProbe[0,2]"), 1d / uncommon.Length,
    "later ordered target uses concrete-prefix reach");
Require(!orderedFixture.Expected.Segments.Any(segment => segment.Name.Contains("OrderedTargetProbe[0,1]", StringComparison.Ordinal)),
    "ordered wildcard must not add an identity-comparison segment");

var unordered = new MerchantColorlessSequenceSearchCondition(
    3,
    CombatRewardSequenceOrderMode.Unordered,
    MerchantColorlessSlot.Uncommon,
    [null, uncommon[0], uncommon[1]]);
Fixture unorderedFixture = Project([], [unordered]);
for (int merchant = 1; merchant <= 3; merchant++)
    RequireClose(Reach(unorderedFixture, $"S.MerchantReplay[{merchant}].RngAdvance"), 1d,
        "unordered sequence cannot reject before its declared horizon");
double firstTargetPass = 1d - Math.Pow((uncommon.Length - 1d) / uncommon.Length, 3d);
RequireClose(Reach(unorderedFixture, "S.Merchant[3].UnorderedMultiplicityProbe[0,2]"), firstTargetPass,
    "later unordered target uses prior multiplicity joint reach");
double marginalProduct = firstTargetPass * firstTargetPass;
Require(Math.Abs(unorderedFixture.Expected.FinalSurvival!.Value - marginalProduct) > 1e-6,
    "unordered final probability must come from the joint DP, not marginal multiplication");

Fixture reused = Project(
    [new MerchantColorlessSlotCondition(2, MerchantColorlessSlot.Uncommon, uncommon[0])],
    [new MerchantColorlessSequenceSearchCondition(
        3, CombatRewardSequenceOrderMode.Ordered, MerchantColorlessSlot.Uncommon,
        [null, null, uncommon[1]])]);
double replayAdvances = reused.Expected.Segments
    .Where(segment => segment.Operation == FamilyAnalyticalOperation.RngAdvance)
    .Sum(segment => segment.FullWorkUnits);
RequireClose(replayAdvances, 26d * 3d,
    "multiple conditions must reuse one Merchant observation replay");

Fixture empty = Project([], []);
RequireClose(empty.Expected.FullFilteringWorkUnitsPerInput, 4d, "empty full cost");
RequireClose(empty.Expected.ExpectedFilteringWorkUnitsPerInput!.Value, 4d, "empty expected cost");
RequireClose(empty.Expected.FinalSurvival!.Value, 1d, "empty final survival");
Require(empty.Expected.Segments.Count == 2, "empty shape needs only reconstruction and output segments");

FamilyExpectedFilteringCostSegment output = orderedFixture.Expected.Segments.Single(
    segment => segment.Name == "S.OutputCompaction");
RequireClose(output.ReachProbability, orderedFixture.Expected.FinalSurvival.Value,
    "output compaction reach must equal final survival");
RequireClose(output.ExpectedContribution, 3d * orderedFixture.Expected.FinalSurvival.Value,
    "output compaction contribution must be survival weighted");

Print("Merchant1EarlyReject", early.Expected);
Print("Merchant5LateReject", late.Expected);
Print("OrderedHorizon5", orderedFixture.Expected);
Print("UnorderedHorizon3", unorderedFixture.Expected);
Print("MultipleConditionsReuseReplay", reused.Expected);
Print("Empty", empty.Expected);
CheckModernPreparedPricing();
Console.WriteLine("sFamilyExpectedFilteringCostTests=PASS");
return;

void CheckModernPreparedPricing()
{
    var modern = authority with { UsesModern113 = true };
    MerchantShopColorlessCpuPlan.PreparedWork Work(
        MerchantColorlessSlotCondition[] slots, MerchantColorlessSequenceSearchCondition[] sequences,
        Beta111MerchantColorlessAuthority? capture = null)
    {
        var evaluation = ExactSearchEvaluationProjection.Empty with
        {
            MerchantColorlessConditions = slots,
            MerchantColorlessSequenceConditions = sequences
        };
        return (MerchantShopColorlessCpuPlan.TryCompile(evaluation, capture ?? modern) ??
            throw new InvalidOperationException("Modern S fixture did not compile.")).EstimatePreparedWork();
    }

    var orderedFirst = ordered with { Slots = [uncommon[0], null, null, null, null] };
    var orderedFirstAndLast = ordered with { Slots = [uncommon[0], null, null, null, uncommon[0]] };
    var sameCall = Work([earlyStrict], [orderedFirst]);
    RequireClose(sameCall.Calls, 35, "only the first uncommon slot is read even with an ordered five-shop horizon");
    RequireClose(sameCall.Observations, 1, "fixed and ordered requirements on one slot share the same draw");
    RequireClose(Work([earlyAlways], []).Calls, 38, "first rare draw follows the modern absolute call layout");
    var earlyAndLate = Work([], [orderedFirstAndLast]);
    RequireClose(earlyAndLate.Calls, 35 + 168 / 32d, "ordered misses reject before RNG for the fifth merchant");
    RequireClose(earlyAndLate.Observations, 1 + 1 / 32d, "only one lane is observed per reached merchant");
    RequireClose(Work([earlyStrict, lateStrict], []).Calls, earlyAndLate.Calls,
        "equivalent fixed positions have the same RNG work");
    var duplicatePool = modern with { UncommonPool = [.. uncommon, uncommon[0]] };
    RequireClose(Work([], [orderedFirstAndLast], duplicatePool).Calls, 35 + 168 * 2 / 33d,
        "replacement draw work retains duplicate-index weight");

    var twoAny = orderedFirstAndLast with
    {
        OrderMode = CombatRewardSequenceOrderMode.Unordered,
        Slots = [uncommon[0], null, null, null, uncommon[1]]
    };
    double fifthReach = 1 - Math.Pow(30 / 32d, 4);
    RequireClose(Work([], [twoAny]).Calls, 35 + 42 * (3 + fifthReach),
        "unordered prefix reaches merchant five when four slots contain either target");
    var fiveCopies = twoAny with { Slots = Enumerable.Repeat<ModelKey?>(uncommon[0], 5).ToArray() };
    double tailReach = Enumerable.Range(1, 4).Sum(index => Math.Pow(1 / 32d, index));
    RequireClose(Work([], [fiveCopies]).Calls, 35 + 42 * tailReach,
        "an unordered five-copy request rejects whenever a mandatory copy misses");
    var multipleUnordered = Work([], [twoAny, fiveCopies]);
    Require(multipleUnordered.FullUnorderedWork, "multiple unordered rows on one lane use the conservative envelope");
    RequireClose(multipleUnordered.Calls, 203, "unmodeled unordered reach retains the lane's last actual call");

    var geometry = new FamilyPhysicalQuoteRequest(false, false, 65536);
    FamilyPhysicalQuote Quote(MerchantShopColorlessCpuPlan.PreparedWork work, int workers,
        FamilyPhysicalQuoteRequest? request = null, bool singlePlayer = true) =>
        MerchantShopColorlessWorkEstimate.QuoteCpuPrepared(work, request ?? geometry, workers, singlePlayer)
            ?? throw new InvalidOperationException("Modern S fixture has no quote.");
    var earlyQuote = Quote(earlyAndLate, 1);
    var lateQuote = Quote(Work([lateStrict], []), 1);
    Require(earlyQuote is not null && lateQuote is not null && earlyQuote.NanosecondsPerInput < lateQuote.NanosecondsPerInput &&
        earlyQuote.Evidence.Contains("Calls=40.25;Observations=1.03125", StringComparison.Ordinal),
        "CPU quote charges modeled reached work from the prepared observation plan");
    RequireClose(Quote(sameCall, 1).NanosecondsPerInput, 66, "P1 dense first-call calibration");
    RequireClose(Quote(Work([lateStrict], []), 16).NanosecondsPerInput, 20.5, "P16 dense fifth-call calibration");
    var middle = Work([lateStrict with { MerchantOrdinal = 3 }], []);
    RequireClose(Quote(middle, 1).NanosecondsPerInput, 153, "dense third-call interpolation");
    RequireClose(Quote(middle, 16).NanosecondsPerInput, 14, "parallel dense third-call interpolation");
    double middleP8 = Quote(middle, 8).NanosecondsPerInput;
    Require(middleP8 is >= 14 and <= 153, "intermediate worker quote remains between same-shape anchors");
    RequireClose(Quote(middle, 32).NanosecondsPerInput, 14, "above P16 retains the last measured worker anchor");
    var oneShort = Quote(sameCall, 16, new(false, false, 65535));
    Require(oneShort.NanosecondsPerInput is > 7.5 and < 7.501 &&
        oneShort.Evidence.Contains("EstimatedPartitions=16", StringComparison.Ordinal),
        "65,535 roots give the same partition count and a continuous price near the measured window");
    var shortWindow = Quote(sameCall, 16, new(false, false, 4096));
    Require(shortWindow.Evidence.Contains("EstimatedPartitions=4", StringComparison.Ordinal) &&
        shortWindow.NanosecondsPerInput > oneShort.NanosecondsPerInput,
        "short dense windows price only available numerical partitions");
    var singlePartition = Quote(sameCall, 16, new(false, false, 1024));
    Require(singlePartition.Evidence.Contains("EstimatedPartitions=1", StringComparison.Ordinal) &&
        singlePartition.NanosecondsPerInput > shortWindow.NanosecondsPerInput,
        "one-partition dense windows keep the conservative single-worker price");
    Require(Quote(middle, 16, new(true, false, 65536)).Evidence.Contains("ExistingCpuCoefficients", StringComparison.Ordinal) &&
        Quote(middle, 16, singlePlayer: false).Evidence.Contains("ExistingCpuCoefficients", StringComparison.Ordinal) &&
        Quote(Work([], [twoAny]), 1).Evidence.Contains("ExistingCpuCoefficients", StringComparison.Ordinal),
        "only singleplayer dense fixed-position work uses the new reference");
    Console.WriteLine("sModernPreparedPricing=PASS");
}

Fixture Project(
    IReadOnlyList<MerchantColorlessSlotCondition> slots,
    IReadOnlyList<MerchantColorlessSequenceSearchCondition> sequences)
{
    ExactSearchEvaluationProjection evaluation = ExactSearchEvaluationProjection.Empty with
    {
        MerchantColorlessConditions = slots,
        MerchantColorlessSequenceConditions = sequences
    };
    FamilyAnalyticalCostProjection full = MerchantShopColorlessAnalyticalCost.Project(evaluation);
    FamilyExpectedFilteringCostProjection expected =
        MerchantShopColorlessExpectedFilteringCost.ProjectForTesting(evaluation, full, authority);
    Require(expected.IsResolved, "projection unexpectedly unresolved: " + expected.Evidence);
    return new Fixture(full, expected);
}

static double Reach(Fixture fixture, string segmentName) => fixture.Expected.Segments
    .Single(segment => segment.Name == segmentName)
    .ReachProbability;

static void Print(string name, FamilyExpectedFilteringCostProjection projection) => Console.WriteLine(
    $"fixture={name};full={projection.FullFilteringWorkUnitsPerInput:G17};" +
    $"expected={projection.ExpectedFilteringWorkUnitsPerInput!.Value:G17};" +
    $"survival={projection.FinalSurvival!.Value:G17};ratio={projection.ExpectedToFullRatio!.Value:G17}");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void RequireClose(double actual, double expected, string message)
{
    double scale = Math.Max(1d, Math.Max(Math.Abs(actual), Math.Abs(expected)));
    if (Math.Abs(actual - expected) > 1e-11 * scale)
        throw new InvalidOperationException($"{message}: expected={expected:G17};actual={actual:G17}");
}

internal sealed record Fixture(
    FamilyAnalyticalCostProjection Full,
    FamilyExpectedFilteringCostProjection Expected);
