using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Compatibility;

namespace RolltheSpire2.Search.Contracts;

public enum TreasureRelicOrderMode { Ordered, Unordered, PartyAll }

/// <summary>Ordered/Unordered count encounters. PartyAll counts distinct goals in one shared row.</summary>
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
    // Preserve the original single-target wire shape, including the empty second slot.
    // Never reinterpret a single-player two-chest window as two goals in one row.
    internal bool IsPartyFirstChest => IsValid && (OrderMode == TreasureRelicOrderMode.PartyAll ||
        StartOrdinal == 1 && Count == 1 && OrderMode == TreasureRelicOrderMode.Ordered && Slots.Skip(1).All(k => !k.HasValue));

    internal static TreasureRelicSearchCondition? SharedRow(IEnumerable<ModelKey?> slots)
    {
        var targets = slots.Where(k => k.HasValue).ToArray();
        return targets.Length switch
        {
            0 => null,
            1 => new(1, 1, TreasureRelicOrderMode.Ordered, [targets[0], null]),
            _ => new(1, targets.Length, TreasureRelicOrderMode.PartyAll, targets)
        };
    }

    internal bool UsesPriorClaim(RngSemanticProfileId profile) =>
        OrderMode != TreasureRelicOrderMode.PartyAll &&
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

    // Slot indices are relative to the requested window. Claim each actual
    // chest once, including when both identities in an unordered request agree.
    internal TreasureRelicEntryResult? Claim(IReadOnlyList<TreasureRelicEntryResult> entries, int slot, HashSet<int> used)
    {
        if (Slots[slot] is not { } target) return null;
        foreach (var entry in entries)
            if (entry.RelicKey == target && entry.EncounterOrdinal >= StartOrdinal &&
                entry.EncounterOrdinal < StartOrdinal + Count &&
                (OrderMode == TreasureRelicOrderMode.Unordered || entry.EncounterOrdinal == StartOrdinal + slot) &&
                used.Add(entry.EncounterOrdinal))
                return entry;
        return null;
    }

    internal bool NeedsFirstEncounter(IReadOnlyList<ModelKey?> remaining) =>
        StartOrdinal == 1 && (OrderMode == TreasureRelicOrderMode.Ordered
            ? remaining[0].HasValue : remaining.All(key => key.HasValue));

    public bool IsValid => OrderMode == TreasureRelicOrderMode.PartyAll
        ? StartOrdinal == 1 && Count is >= 2 and <= 4 && Slots?.Count == Count &&
          Slots.All(key => key is { IsValid: true, Category: BaseGameModelKeys.Categories.Relic }) &&
          Slots.Distinct().Count() == Count
        : StartOrdinal is >= 1 and <= MaximumOrdinal && Count is >= 1 and <= MaximumOrdinal &&
        StartOrdinal + Count - 1 <= MaximumOrdinal && Enum.IsDefined(OrderMode) &&
        Slots is not null && Slots.Count >= Count && Slots.Count <= MaximumOrdinal &&
        Slots.All(key => key is null || key.Value.IsValid && key.Value.Category == BaseGameModelKeys.Categories.Relic);
}
