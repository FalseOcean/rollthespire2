using System.Collections.Immutable;
using RolltheSpire2.Compatibility.ModPrediction.Hextech;
using RolltheSpire2.Core.Identity;

internal static class HextechRuneAvailabilityChecks
{
    internal static int Run()
    {
        static HextechRuneRerollOption Option(string id, int rarity) => new(new("RELIC", id), rarity, false, false);
        static void Check(bool valid, string message)
        { if (!valid) throw new InvalidOperationException(message); }

        var current = Option("GOLD_SLOT", 1);
        var silver = Option("SILVER_SLOT", 0);
        var known = Option("KNOWN_GOLD", 1);
        var external = Option("EXTENSION_GOLD", 1);
        var goldPool = new HextechRuneRerollPool(1, [new(known, 1, false)]) { Unverified = [external] };
        var silverPool = new HextechRuneRerollPool(0, [new(Option("OTHER_SILVER", 0), 1, false)]);
        var state = new HextechRuneRerollState([current, silver], [0, 0], 1, ImmutableHashSet<ModelKey>.Empty,
            150, false, [goldPool, silverPool], null, 0, false, 0, null, true, null, false);
        var snapshot = new HextechRuneRerollSnapshot("test", current.Key, 0, false, true, [current.Key, silver.Key],
            false, false, true, "TEST", 0, 1, 0, "local", 0, 1, -1, [], null, null) { FullState = state };

        var direct = HextechRuneRerollPrediction.Step(snapshot, state, 0);
        var firstLayer = HextechRuneRerollSequence.Predict(snapshot, out var first, maxDepth: 1);
        Check(first.NextPanel.SequenceEqual(direct.Result.NextPanel) && firstLayer.Truncated &&
            firstLayer.Groups.Single().Orders.Single().SequenceEqual([0]),
            "the silver slot can still precede the hovered click at the depth boundary");
        var lastClick = HextechRuneRerollSequence.Predict(snapshot with
            { FullState = state with { Counts = [0, 1] } }, maxDepth: 1);
        Check(!lastClick.Truncated && !lastClick.Unknown,
            "a final legal click must not imply another reachable sequence");
        Check(direct.Result.NextPanel[0] == known.Key && direct.Result.KnownPoolOnly, "known gold replacement lost");
        Check(!HextechRuneRerollPrediction.Step(snapshot, state, 1).Result.KnownPoolOnly,
            "independent silver result marked conditional");
        Check(HextechRuneRerollPrediction.Step(snapshot, direct.State, 1).Result.KnownPoolOnly,
            "later result lost its dependency on an earlier conditional replacement");
        var seen = HextechRuneRerollPrediction.Step(snapshot, state with { Seen = state.Seen.Add(external.Key) }, 0);
        Check(!seen.Result.KnownPoolOnly, "already seen extension cannot affect a draw with a fresh known option");

        var noKnown = state with { Pools = [goldPool with { Candidates = [] }, silverPool] };
        var preview = HextechRuneRerollOperationPreview.Build(snapshot with { FullState = noKnown });
        Check(preview.Notices.Contains("UiText:operation.hextechRune.knownPool") &&
            preview.Branches.Single().Sections[0].Rows.Any(row => row.Possible && row.Models.SequenceEqual([external.Key])),
            "an entirely unverified replacement pool lost its visible candidate identities");
        var isolated = state with { Limit = 2, Pools = [goldPool, silverPool with { Issue = "Unavailable" }] };
        var sequence = HextechRuneRerollSequence.Predict(snapshot with { FullState = isolated });
        Check(sequence.Unknown && sequence.Groups.Any(group => group.Depth == 2 &&
            group.Orders.Any(order => order.SequenceEqual([0, 0]))) &&
            sequence.Groups.All(group => group.Orders.All(order => !order.Contains(1))),
            "an unknown silver prefix stopped the independently predictable second gold click");
        Console.WriteLine("HEXTECH_RUNE_AVAILABILITY known, unrelated, chained, seen and external-only slots PASS");
        return 0;
    }
}
