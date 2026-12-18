using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.World;

internal enum UnknownRoomCategory { Event, Monster, Treasure, Shop, Elite }
internal readonly record struct UnknownOddsSnapshot(float Monster, float Elite, float Treasure, float Shop);
// Prior visits since this checkpoint, or since run creation offline. On a
// tutorial run the first three visits do not spend a draw, even across Acts.
internal readonly record struct UnknownRoomCursor(int PriorVisits, Beta109RngStateSnapshot? Checkpoint = null,
    UnknownOddsSnapshot? Odds = null, bool DeadlyEvents = false, int TutorialRemaining = 0);
internal enum JuzuRoomRule { None, ExcludeMonster, ExcludeMonsterAndElite }
internal sealed record UnknownRoomObservation(int Ordinal, MapPosition? Position, UnknownRoomCategory Room,
    bool ShopBlacklisted, float? Roll, UnknownOddsSnapshot Before, UnknownOddsSnapshot After, int RngCounter);
internal sealed record UnknownRoomSequence(bool RouteBound, int PriorDraws, IReadOnlyList<UnknownRoomObservation> Steps);

/// <summary>
/// Ordinary room odds including the selected Juzu rule. A live continuation restores the
/// observed random stream and odds. Act entry resets odds and retains the stream.
/// </summary>
internal static class OrdinaryUnknownRoomPredictor
{
    internal const int TutorialCount = 3;
    internal static UnknownRoomCategory TutorialRoom(int visit) =>
        visit is 1 or 2 ? UnknownRoomCategory.Event : visit == 3 ? UnknownRoomCategory.Monster
        : throw new ArgumentOutOfRangeException(nameof(visit));

    internal static UnknownRoomSequence Baseline(string seed, int priorDraws, int count, IReadOnlySet<int>? shopBlockedAt = null)
        => Preview(seed, new UnknownRoomCursor(priorDraws), 0, count, shopBlockedAt, JuzuRoomRule.None);

    internal static JuzuRoomRule JuzuRule(bool hasJuzu, RngSemanticProfileId semantics) =>
        !hasJuzu ? JuzuRoomRule.None : semantics == RngSemanticProfileId.Modern113
            ? JuzuRoomRule.ExcludeMonsterAndElite : JuzuRoomRule.ExcludeMonster;

    internal static UnknownRoomSequence Preview(string seed, UnknownRoomCursor cursor, int visited, int count,
        IReadOnlySet<int>? shopBlockedAt, JuzuRoomRule juzu)
    {
        if (count is < 0 or > 64) throw new ArgumentOutOfRangeException(nameof(count));
        var replay = new Replay(seed, cursor);
        return new(false, replay.Counter, Array.AsReadOnly(Enumerable.Range(visited + 1, count)
            .Select(ordinal => replay.Roll(ordinal, null, shopBlockedAt?.Contains(ordinal) == true, juzu)).ToArray()));
    }

    // Search's standard Act 1 assumption: entered Unknown ordinal, fresh odds,
    // no adjacent-Shop restriction, and only explicitly declared opening Juzu.
    internal static UnknownRoomSequence ForAct1Filter(ulong rootHash, int count, bool juzuAcquired,
        RngSemanticProfileId semantics = RngSemanticProfileId.Modern110, bool deadlyEvents = false)
    {
        if (count is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(count));
        var replay = new Replay(rootHash, deadlyEvents);
        var rule = JuzuRule(juzuAcquired, semantics);
        return new(false, 0, Array.AsReadOnly(Enumerable.Range(0, count)
            .Select(i => replay.Roll(i + 1, null, false, rule)).ToArray()));
    }

    internal static int PriorDraws(MapRouteCommitment route, IReadOnlyList<MapRouteCommitment> priorActs)
    {
        if (route.Map.ActIndex is < 0 or > 2 || priorActs.Count != route.Map.ActIndex)
            throw new ArgumentException("Prior Act commitments are required for the run-global Unknown RNG.");
        int count = 0;
        for (int i = 0; i < priorActs.Count; i++)
        {
            var prior = priorActs[i];
            if (prior.Map.Seed != route.Map.Seed || prior.Map.ActIndex != i)
                throw new ArgumentException("Prior route belongs to a different seed or Act.");
            count += CountVisits(prior);
        }
        return count;
    }

    internal static int CountVisits(MapRouteCommitment route, int walked = 0)
    {
        var positions = route.Coordinates.Skip(walked).ToHashSet();
        return route.Map.Points.Count(point => point.Type == MapPointType.Unknown && positions.Contains(point.Position));
    }

    internal static UnknownRoomSequence ForRoute(MapRouteCommitment route, IReadOnlyList<MapRouteCommitment> priorActs)
        => ForRoute(route, PriorDraws(route, priorActs));

    internal static UnknownRoomSequence ForRoute(MapRouteCommitment route, int priorDraws)
        => ForRoute(route, new UnknownRoomCursor(priorDraws), JuzuRoomRule.None, 0, false);

    internal static UnknownRoomSequence ForRoute(MapRouteCommitment route, UnknownRoomCursor cursor,
        JuzuRoomRule juzu, int walked, bool previousRoomWasShop)
    {
        var replay = new Replay(route.Map.Seed, cursor);
        int priorDraws = replay.Counter;
        var nodes = route.Map.Points.ToDictionary(p => p.Position);
        var result = new List<UnknownRoomObservation>();
        int ordinal = route.Coordinates.Take(walked).Count(p => nodes[p].Type == MapPointType.Unknown);
        foreach (var coord in route.Coordinates.Skip(walked))
        {
            var node = nodes[coord];
            if (node.Type == MapPointType.Unknown)
            {
                // EnterMapCoord adds the NEW coord before EnterMapPointInternal calls this rule.
                // Thus Children belongs to the entered node; previous room comes from history.
                bool blocked = previousRoomWasShop || (node.Children.Count > 0 && node.Children.All(p => nodes[p].Type == MapPointType.Shop));
                var observation = replay.Roll(++ordinal, coord, blocked, juzu);
                result.Add(observation);
                previousRoomWasShop = observation.Room == UnknownRoomCategory.Shop;
            }
            else previousRoomWasShop = node.Type == MapPointType.Shop;
        }
        return new(true, priorDraws, Array.AsReadOnly(result.ToArray()));
    }

    internal sealed class Replay
    {
        private readonly Xoshiro256StarStar _rng;
        private readonly bool _deadlyEvents;
        private int _tutorialRemaining;
        private UnknownOddsSnapshot _odds;
        private static UnknownOddsSnapshot InitialOdds(bool deadlyEvents) =>
            new(.1f, deadlyEvents ? .1f : -1f, .02f, .03f);
        internal int Counter => _rng.CallCount;
        internal Replay(string seed, UnknownRoomCursor cursor)
        {
            if (cursor.Checkpoint is { } saved)
                _rng = Xoshiro256StarStar.FromState(saved.S0, saved.S1, saved.S2, saved.S3, saved.CallCount);
            else
            {
                var profile = Beta111Profile.Instance;
                if (!ProfileSeedRules.TryCanonicalizePredictionSeed(profile, seed, out string canonical, out string issue)) throw new ArgumentException(issue);
                _rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(profile.ComputeRootSeed(canonical), "unknown_map_point"));
            }
            _deadlyEvents = cursor.DeadlyEvents;
            _odds = cursor.Odds ?? InitialOdds(_deadlyEvents);
            int forced = Math.Min(cursor.TutorialRemaining, cursor.PriorVisits);
            _tutorialRemaining = cursor.TutorialRemaining - forced;
            _rng.Advance(cursor.PriorVisits - forced);
        }
        internal Replay(ulong rootHash, bool deadlyEvents)
        {
            _deadlyEvents = deadlyEvents;
            _odds = InitialOdds(deadlyEvents);
            _rng = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(rootHash, "unknown_map_point"));
        }
        internal UnknownRoomObservation Roll(int ordinal, MapPosition? position, bool shopBlocked, JuzuRoomRule juzu,
            bool eventOnly = false)
        {
            var before = _odds;
            if (_tutorialRemaining > 0)
            {
                var tutorial = TutorialRoom(TutorialCount - _tutorialRemaining + 1);
                _tutorialRemaining--;
                return new(ordinal, position, tutorial, shopBlocked, null, before, before, _rng.CallCount);
            }
            float roll = _rng.NextFloat();
            // Lantern Key and Golden Compass leave only Event in roomTypes.
            // Vanilla spends the roll but freezes all excluded room odds.
            if (eventOnly)
                return new(ordinal, position, UnknownRoomCategory.Event, shopBlocked, roll, before, before, _rng.CallCount);
            bool monsterBlocked = juzu != JuzuRoomRule.None;
            float total = 0;
            UnknownRoomCategory room;
            // Preserve float accumulation, inclusive thresholds and dictionary insertion order.
            bool Selected(float odds)
            {
                if (odds < 0) return false;
                total += odds;
                return roll <= total;
            }
            if (!monsterBlocked && Selected(before.Monster)) room = UnknownRoomCategory.Monster;
            else if (juzu != JuzuRoomRule.ExcludeMonsterAndElite && Selected(before.Elite)) room = UnknownRoomCategory.Elite;
            else if (Selected(before.Treasure)) room = UnknownRoomCategory.Treasure;
            else if (!shopBlocked && Selected(before.Shop)) room = UnknownRoomCategory.Shop;
            else room = UnknownRoomCategory.Event;
            _odds = new(
                room == UnknownRoomCategory.Monster ? .1f : monsterBlocked ? before.Monster : before.Monster + .1f,
                room == UnknownRoomCategory.Elite ? .1f : juzu == JuzuRoomRule.ExcludeMonsterAndElite ? before.Elite : before.Elite + (_deadlyEvents ? .1f : -1f),
                room == UnknownRoomCategory.Treasure ? .02f : before.Treasure + (_deadlyEvents ? .04f : .02f),
                room == UnknownRoomCategory.Shop ? .03f : shopBlocked ? before.Shop : before.Shop + .03f);
            return new(ordinal, position, room, shopBlocked, roll, before, _odds, _rng.CallCount);
        }
    }
}
