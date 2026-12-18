using RolltheSpire2.Core.Identity;
using RolltheSpire2.Ui.Persistence;

namespace RolltheSpire2.Ui.Workspace;

// Only the opening identity and ordered pickups cross the storage boundary.
// The current prediction still supplies offers, card pools and continuation.
internal sealed record RecordedRewardOpening(ModelKey Relic, ModelKey[] Pickups)
{
    internal static RecordedRewardOpening? ForSeat(IReadOnlyList<CombatRewardOpeningChoice>? openings, int? player)
    {
        if (openings is null) return null;
        CombatRewardOpeningChoice? item = null;
        foreach (var entry in openings)
        {
            if (entry is null || entry.Player != player) continue;
            if (item is not null) return null;
            item = entry;
        }
        if (item is null || !TryRelic(item.Relic, out var relic)) return null;
        if (relic != BaseGameModelKeys.Relics.NeowsBones) return new(relic, [relic]);
        if (item.Order is not [var a, var b] || !TryRelic(a, out var first) || !TryRelic(b, out var second) ||
            first == second || first == relic || second == relic) return null;
        return new(relic, [first, second]);

        static bool TryRelic(string value, out ModelKey key) =>
            ModelKey.TryParseExact(value, out key) && key.Category == BaseGameModelKeys.Categories.Relic;
    }
}
