using System.Collections.Immutable;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;

namespace RolltheSpire2.Core.PredictorRuntime;

internal sealed record NextRoomParty(int Count, ImmutableHashSet<ModelKey> ExcludedRelics, int? BlitzLateFloor)
{
    // Local, already-held models only. This does not authorize obtaining
    // another copy or ignoring hooks in a seeded search or a route.
    internal ImmutableHashSet<ModelKey> ExternalInventory { get; init; } = [];
    internal ImmutableDictionary<ModelKey, int> InitialEnemies { get; init; } = ImmutableDictionary<ModelKey, int>.Empty;
}

// The current room has already consumed its encounter, entry hooks and any
// combat actions so far. Only the copied victory boundary is still pending.
internal sealed record CurrentRoomVictory(PredictorCombatEntry Entry, float GoldProportion,
    ImmutableArray<PredictorCombatRelicEffect> Lamps, bool Complete);
internal sealed record NextRoomVictory(ImmutableArray<PredictorReward> Rewards, PredictorState? After);

// A shop is an independent projection from the current run. Only the two
// combat branches share a prefix, and neither can advance the other's cursor.
internal sealed record PredictorNextRoom(PredictorContext Context, PredictorState State, PredictorEventHealthFact Health)
{
    internal CurrentRoomVictory? Current { get; init; }
    internal bool WaitingForRewards { get; init; }
    internal bool Blitz { get; init; }
    internal bool NextMonsterWeak { get; init; }

    internal ImmutableArray<PredictorShopOffer> Shop()
    {
        var preview = new PredictorRun(Context, State);
        preview.EnterShop(State.Position with { Floor = State.Position.Floor + 1 });
        return preview.ShopOffers;
    }

    internal NextRoomVictory Victory(CurrentRoomVictory room)
    {
        var preview = new PredictorRun(Context, State with { CurrentRoomIsCombat = true }) { AutomaticRewardPickup = false };
        return preview.CurrentCombatDrops(room, Health);
    }

    internal ImmutableArray<PredictorReward> Combat(PredictorCombatKind kind, PredictorState start)
    {
        var preview = new PredictorRun(Context, start) { AutomaticRewardPickup = false };
        return preview.NextCombatDrops(kind, Health, Blitz, NextMonsterWeak);
    }

    // Blitz replaces the originals, before room extras and reward modifiers.
    // White Star and Prayer Wheel still append their ordinary recipes.
    internal static ImmutableArray<PredictorRewardPlan> BlitzOriginals(bool elite, bool weak, int act)
    {
        var cards = new PredictorRewardPlan(PredictorRewardKind.Card, Odds: PredictorCardOdds.Uniform,
            IsFromCombat: true, Rarity: elite ? EffectCardRarity.Uncommon : EffectCardRarity.Common,
            NoUpgradeRoll: true) { BlitzUpgradeCount = act - 1 };
        if (elite) return [cards, new(PredictorRewardKind.Relic), new(PredictorRewardKind.Relic)];
        return weak ? [cards] : [cards, new(PredictorRewardKind.Potion)];
    }
}

// The victory job has no live references. A superseded job can only complete
// the branches of its own snapshot. Never retry a failed prefix at offset zero.
internal sealed class NextRoomTables
{
    internal PredictorNextRoom Source { get; }
    internal readonly Task<NextRoomVictory>? Current;
    // A chest badge may need the current victory of several players. Only
    // start the shelf and future fights for a panel that actually reads them.
    private Task<ImmutableArray<PredictorShopOffer>>? _shop;
    private Task<ImmutableArray<PredictorReward>>? _monster, _elite, _boss;
    internal Task<ImmutableArray<PredictorShopOffer>> Shop => _shop ??= Source.Blitz
        ? Task.FromResult(ImmutableArray<PredictorShopOffer>.Empty) : Observe(Task.Run(Source.Shop));
    internal Task<ImmutableArray<PredictorReward>> Monster => _monster ??= Observe(Next(PredictorCombatKind.Monster));
    internal Task<ImmutableArray<PredictorReward>> Elite => _elite ??= Observe(Next(PredictorCombatKind.Elite));
    internal Task<ImmutableArray<PredictorReward>> Boss => _boss ??= Observe(Next(PredictorCombatKind.Boss));
    internal bool AutomaticPurchases { get; }

    internal NextRoomTables(PredictorNextRoom source)
    {
        Source = source;
        AutomaticPurchases = PredictorSettlementEffects.Has(source.State, "LORDS_PARASOL");
        if (source.Current is { } room) Current = Observe(Task.Run(() => source.Victory(room)));
    }

    private async Task<ImmutableArray<PredictorReward>> Next(PredictorCombatKind kind)
    {
        if (Source.WaitingForRewards) return [];
        var start = Current == null ? Source.State : (await Current.ConfigureAwait(false)).After;
        if (start == null) return [];
        return await Task.Run(() => Source.Combat(kind, start)).ConfigureAwait(false);
    }

    private static Task<T> Observe<T>(Task<T> job)
    {
        _ = job.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        return job;
    }
}

internal sealed partial class PredictorRun
{
    // A deck copy is not evidence of a play. Current additions are read from
    // the room and active powers, and no extra play is assumed in a future room.
    private PredictorCombatFacts VictoryFacts(PredictorEventHealthFact health) => new(false)
    {
        VictoryHealth = health,
        CardTriggers = Working.Deck.Select(Working.Card).Where(PredictorCombatConsequences.IsTriggeredSource)
            .Select(c => new PredictorCardTrigger(c.Id, 0)).ToImmutableArray()
    };

    internal NextRoomVictory CurrentCombatDrops(CurrentRoomVictory room, PredictorEventHealthFact health)
    {
        SettleCombat(room.Entry, room.GoldProportion, VictoryFacts(health) with { RelicEffects = room.Lamps }, default);
        var rewards = Rewards;
        if (!room.Complete)
        {
            // An opaque room extra is populated after the originals but before
            // hook additions. Preserve the known prefix and fixed amounts only.
            int cards = HasRunModifier("VINTAGE") && room.Entry.Kind == PredictorCombatKind.Monster
                ? 0 : 1 + room.Entry.ExtraRewards.Count(p => p.Kind == PredictorRewardKind.Card);
            int relics = room.Entry.Kind == PredictorCombatKind.Elite ? room.Entry.ReplacementRewards == null ? 1 : 2 : 0;
            return new(rewards.Where(r => r.Kind switch
            {
                PredictorRewardKind.Card => cards-- > 0,
                PredictorRewardKind.Relic => relics-- > 0,
                _ => true
            }).ToImmutableArray(), null);
        }
        // Leaving the reward set consumes no additional draws. Retain the
        // advanced odds, relic bags, stored cards and before-offer counters.
        if (Submit(Request!, new LeaveRewards()) != PredictorInputResult.Accepted) return new(rewards, null);
        return new(rewards, Working);
    }

    internal ImmutableArray<PredictorReward> NextCombatDrops(PredictorCombatKind kind, PredictorEventHealthFact health, bool blitz, bool weak)
    {
        int act = Working.Position.Act, floor = Working.Position.Floor + 1;
        var (room, point) = kind switch
        {
            PredictorCombatKind.Boss => (PredictorRoomKind.Boss, MapPointType.Boss),
            PredictorCombatKind.Elite => (PredictorRoomKind.Elite, MapPointType.Elite),
            _ => (PredictorRoomKind.Monster, MapPointType.Monster)
        };
        // No chosen map point. In particular, do not inherit the previous
        // location's Fur Coat / Planisphere effects.
        Working = Working with { Visits = Working.Visits.Add(new(act, new(-1, -1),
            point, room, null, floor)) };
        AfterRouteRoomEntered(room);
        var entry = PrepareCombatEntry(kind, act, floor, default);
        if (blitz) entry = entry with { ReplacementRewards = PredictorNextRoom.BlitzOriginals(kind == PredictorCombatKind.Elite, weak, act) };
        SettleCombat(entry, 1f, VictoryFacts(health), default);
        return Rewards;
    }
}
