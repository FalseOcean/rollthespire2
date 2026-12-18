using System.Text.Json.Serialization;

namespace RolltheSpire2.Search.Contracts;

internal enum CombatRewardHitKind { Card, Potion, Drop, NoDrop, Relic }

// One positive observation used by Exact. Numbers are one-based. Player
// and Group are omitted for solo runs and single card rewards respectively.
// Retain model entries, never localized text or the full reward sequence.
internal readonly record struct CombatRewardHit(
    int Battle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Entry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Position = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Group = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Player = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CombatRewardHitKind Kind = CombatRewardHitKind.Card);
