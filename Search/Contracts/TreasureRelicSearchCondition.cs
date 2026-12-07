using RolltheSpire2.Core.Identity;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.Contracts;

public enum TreasureRelicOrderMode { Ordered, Unordered }

/// <summary>Targets are relative to the selected window of the first two encountered chests.</summary>
public sealed record TreasureRelicSearchCondition(
    int StartOrdinal,
    int Count,
    TreasureRelicOrderMode OrderMode,
    IReadOnlyList<ModelKey?> Slots)
{
    public const int MaximumOrdinal = 2;
    internal const string ClaimSequenceRevision = ":treasure-claim-v1";
    public static TreasureRelicSearchCondition Empty { get; } = new(1, 1, TreasureRelicOrderMode.Ordered, [null, null]);
    public bool IsEmpty => !Slots.Take(Count).Any(key => key.HasValue);
    internal bool UsesPriorClaim(RngSemanticProfileId profile) =>
        RuntimeProfilePolicies.SingleplayerTreasureAwardShuffleCalls(profile) != 0 && IsValid && !IsEmpty &&
        (StartOrdinal == 2 || Count == 2 && (OrderMode == TreasureRelicOrderMode.Unordered || Slots[1].HasValue));
    // Each acquired identity supplies at most one requested slot, including duplicate targets.
    internal ModelKey?[] RemainingAfterOpening(IReadOnlyCollection<ModelKey> acquired)
    {
        var required = Slots.Take(Count).ToArray();
        var used = new HashSet<ModelKey>();
        for (int slot = 0; slot < required.Length; slot++)
            if (required[slot] is { } target && acquired.Contains(target) && used.Add(target)) required[slot] = null;
        return required;
    }

    internal bool NeedsFirstEncounter(IReadOnlyList<ModelKey?> remaining) =>
        StartOrdinal == 1 && (OrderMode == TreasureRelicOrderMode.Ordered
            ? remaining[0].HasValue : remaining.All(key => key.HasValue));

    public bool IsValid => StartOrdinal is >= 1 and <= MaximumOrdinal && Count is >= 1 and <= MaximumOrdinal &&
        StartOrdinal + Count - 1 <= MaximumOrdinal && Enum.IsDefined(OrderMode) &&
        Slots is not null && Slots.Count >= Count && Slots.Count <= MaximumOrdinal &&
        Slots.All(key => key is null || key.Value.IsValid && key.Value.Category == BaseGameModelKeys.Categories.Relic);
}
