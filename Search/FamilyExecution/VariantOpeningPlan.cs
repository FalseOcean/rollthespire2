using RolltheSpire2.Core.Seed;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.FamilyExecution;

// Immutable numerical inputs for V. The original request and its full branch
// relationships remain with W/Exact; this body checks necessary conditions only.
internal sealed class VariantOpeningPlan
{
    private static readonly ulong SelectionHash = XxHash64.Hash("act_selection"u8, 0);
    internal sealed record Group(int Act, bool DeterministicFirst, bool[] Allowed, bool? OverrideAllowed);
    internal Group[] Groups { get; }
    internal VariantOpeningPreparation Preparation { get; }
    internal VariantOpeningPreparation CheckedPreparation => Preparation;
    internal int UnknownPrefixCount { get; }
    internal bool UnknownJuzuAcquired { get; }
    internal bool UnknownMonster { get; }
    internal bool CoversVariants => Groups.Length > 0 || SelectionSupplied;
    internal bool SelectionSupplied { get; private init; }
    internal string VariantUnavailableReason { get; }
    internal int SelectionDraws => Groups.Count(group => !group.DeterministicFirst);
    internal int VariantComparisons => Groups.Length;
    // Independent streams permit a local short circuit. Compare the declared
    // number of primitive draws; this does not impose a global Family order.
    internal bool UnknownFirst => UnknownPrefixCount > 0 && CoversVariants && UnknownPrefixCount < SelectionDraws;

    // A forced Act 1 still consumes the random selection before overriding
    // it. Never use that output to prove a later group's selection.
    internal FamilyFirstDraw? CompileSelection()
    {
        if (VariantUnavailableReason.Length != 0) return null;
        Group? first = null;
        foreach (var group in Groups)
        {
            if (first is null && !group.DeterministicFirst)
            {
                if (group.OverrideAllowed.HasValue) return null;
                first = group;
            }
            else if (!(group.OverrideAllowed ?? (group.DeterministicFirst ? group.Allowed[0] :
                group.Allowed.All(allowed => allowed)))) return null;
        }
        if (first is null || !first.Allowed.Contains(false)) return null;
        return FamilyFirstDraw.Compile("ActSelection", SelectionHash, first.Allowed.Length, rank => first.Allowed[rank]);
    }

    internal FamilyFirstDraw? CompileFirstDraw() => UnknownPrefixCount == 0 ? CompileSelection() : null;

    internal VariantOpeningPlan ForCandidates(SearchCandidateSource source) =>
        UnknownPrefixCount > 0 && source.Family == VariantOpeningFamily.Id && source.Supplies(CompileSelection())
            ? new(Preparation, [], UnknownPrefixCount, UnknownJuzuAcquired, "", UnknownMonster) { SelectionSupplied = true }
            : this;

    private VariantOpeningPlan(VariantOpeningPreparation preparation, Group[] groups, int unknown, bool juzu, string unavailable, bool monster)
    {
        Preparation = preparation; Groups = groups; UnknownPrefixCount = unknown;
        UnknownJuzuAcquired = juzu;
        UnknownMonster = monster;
        VariantUnavailableReason = unavailable;
    }

    internal static VariantOpeningPlan? TryCompile(SearchModel request,
        VariantOpeningPreparation preparation, GpuNumericalVariant numericalVariant)
    {
        // Independent of W/event predicates and unspecified opening results.
        var unknownPlan = InitialRoomsPlan.TryCompileUnknown(request, numericalVariant);
        int unknown = unknownPlan?.UnknownPrefixCount ?? 0;
        Group[] groups = [];
        string unavailable = "";
        if (preparation.HasVariantRestrictions)
        {
            var generation = request.Authority.WorldAuthority?.Beta109Generation;
            if (preparation.AuthorityFingerprint != request.CompiledSearch.Context.WorldSnapshotFingerprint)
                unavailable = "V.PreparedAuthorityMismatch";
            else if (generation is null || generation.Profile != request.ProfileId || !generation.CanReconstructSelectedActs)
                unavailable = "V.VariantAuthorityIncomplete";
            else
            {
                var ordered = generation.ActSelectionGroups.OrderBy(group => group.Act).ToArray();
                if (preparation.Acts.Any(row => !ordered.Any(group => group.Act == row.Act)))
                    unavailable = "V.VariantSelectionGroupMissing";
                else
                {
                    int lastAct = preparation.Acts.Max(row => row.Act);
                    groups = ordered.TakeWhile(group => group.Act <= lastAct).Select((group, index) => new Group(
                        group.Act, group.SelectionMode == Beta109ActSelectionMode.DeterministicFirst,
                        group.EligibleActsInSourceOrder.Select(key => preparation.Allows(group.Act, key)).ToArray(),
                        index == 0 && generation.Act1OverrideResolvedKey is { } key
                            ? preparation.Allows(group.Act, key) : null)).ToArray();
                }
            }
        }
        if (groups.Length == 0 && unknown == 0) return null;
        // Only actually checked variant facts can participate in conditional s.
        var actual = groups.Length > 0 ? preparation : preparation with { Acts = [] };
        return new(actual, groups, unknown, unknownPlan?.UnknownJuzuAcquired == true, unavailable, unknownPlan?.UnknownMonster == true);
    }

    internal bool Matches(ulong root)
    {
        if (UnknownFirst && !InitialRoomsPlan.MatchesUnknownCategory(root, UnknownPrefixCount, UnknownJuzuAcquired, UnknownMonster)) return false;
        if (Groups.Length > 0)
        {
            var selection = new Beta110FastRng(unchecked(root + SelectionHash));
            foreach (var group in Groups)
            {
                // Even an Act1 override retains the original selection draw.
                int selected = group.DeterministicFirst ? 0 : selection.NextInt(group.Allowed.Length);
                if (!(group.OverrideAllowed ?? group.Allowed[selected])) return false;
            }
        }
        return UnknownFirst || InitialRoomsPlan.MatchesUnknownCategory(root, UnknownPrefixCount, UnknownJuzuAcquired, UnknownMonster);
    }
}
