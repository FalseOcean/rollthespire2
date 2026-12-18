using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed record CrystalSphereOrigin(long Run, long Event, long Player);
internal sealed record CrystalEntryTerms(int Price, int Paid, int DebtCards, int DebtGold, int DebtMaxHp, bool CanPay, bool CanBorrow)
{
    internal bool Available(string mode) => mode switch { "Three" => CanPay, "Six" => CanBorrow, _ => true };
}
internal sealed record CrystalSphereLiveSnapshot(string Fingerprint, string Seed,
    ImmutableArray<(string Mode, PredictorCrystalSnapshot Snapshot)> Branches)
{
    internal CrystalSphereOrigin? Origin { get; init; }
    internal long? BoardId { get; init; }
    internal int? OpeningCount { get; init; }
    internal CrystalEntryTerms? Entry { get; init; }

    internal bool SameSeatAndEvent(int branch, CrystalSphereLiveSnapshot current)
    {
        if (Origin == null || Origin != current.Origin || Seed != current.Seed || current.BoardId == null ||
            current.Branches.Length != 1 || current.Branches[0].Mode != "Remaining") return false;
        var previous = Branches[branch].Snapshot;
        var next = current.Branches[0].Snapshot;
        return previous.Context.Character == next.Context.Character && previous.State.Position == next.State.Position &&
            previous.Context.Crystal is { } a && next.Context.Crystal is { } b &&
            a.PlayerNetId == b.PlayerNetId && a.PlayerSlot == b.PlayerSlot;
    }

    internal bool CanContinueBoard(int branch, CrystalSphereLiveSnapshot current)
    {
        if (!SameSeatAndEvent(branch, current)) return false;
        var (mode, previous) = Branches[branch];
        var next = current.Branches[0].Snapshot;
        if (next.Remaining <= 0 || next.Remaining > previous.Remaining) return false;
        // A preview can be closed through payment and several reveals. The
        // two payment options can generate the same layout, even when fewer
        // than three moves remain. Never infer a branch from layout alone.
        if (mode == "Remaining")
        {
            if (BoardId != current.BoardId) return false;
        }
        else if (mode is not ("Three" or "Six") || previous.Remaining != current.OpeningCount ||
            next.Remaining == previous.Remaining) return false;
        if (previous.PlacedAllItems != next.PlacedAllItems || previous.Items.Length != next.Items.Length ||
            !previous.Occupancy.SequenceEqual(next.Occupancy) || previous.Hidden.Length != next.Hidden.Length ||
            !next.Revealed.AsSpan().StartsWith(previous.Revealed.AsSpan())) return false;
        for (int i = 0; i < previous.Items.Length; i++)
            if (previous.Items[i] with { Revealed = next.Items[i].Revealed } != next.Items[i]) return false;
        for (int i = 0; i < previous.Hidden.Length; i++)
            if (!previous.Hidden[i] && next.Hidden[i]) return false;
        return true;
    }
}

// Capture only; no native reward generation, mutable copies of RunState,
// vanilla constructors for minigames, or calls that advance a native RNG.
internal static class CrystalSphereLiveCapture
{
    private static readonly JsonSerializerOptions FingerprintJson = new() { IncludeFields = true };
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    // Snapshots outlive the native controls. Keep only detached instance IDs:
    // a reload can recreate the same seed, player ID, floor and exact board.
    private sealed class InstanceId
    {
        private static long _next;
        internal readonly long Value = Interlocked.Increment(ref _next);
    }
    private static readonly ConditionalWeakTable<object, InstanceId> Instances = new();
    private static long Id(object value) => Instances.GetOrCreateValue(value).Value;
    private sealed class Pending(int openingCount)
    {
        internal readonly int OpeningCount = openingCount;
        internal readonly List<Task> Tasks = [];
    }
    private static readonly ConditionalWeakTable<CrystalSphereMinigame, Pending> PendingClicks = new();
    internal static void Install(StartupPatchInstallation group) => group.Patch(
        StartupPatchInstallation.RequiredMethod(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.CellClicked)),
        postfix: new HarmonyMethod(typeof(CrystalSphereLiveCapture), nameof(ObserveClick)));
    private static void ObserveClick(CrystalSphereMinigame __instance, Task __result)
    {
        // CellClicked consumes one divination synchronously before its first await.
        var pending = PendingClicks.GetValue(__instance, static game => new(game.DivinationCount + 1));
        pending.Tasks.RemoveAll(t => t.IsCompleted); pending.Tasks.Add(__result);
    }
    internal static bool IsClickPending(CrystalSphereMinigame game) =>
        PendingClicks.TryGetValue(game, out var pending) && pending.Tasks.Any(t => !t.IsCompleted);
    private static T Read<T>(object owner, string field) =>
        (T)(owner.GetType().GetField(field, Fields)?.GetValue(owner) ?? throw new InvalidOperationException("CrystalCaptureField:" + field));
    private static int Counter(object owner, string property) => (int)(owner.GetType().GetProperty(property, Fields)?.GetValue(owner)
        ?? throw new InvalidOperationException("CrystalCaptureCounter:" + property));
    private static ModelKey Key(AbstractModel model) => new(model.Id.Category, model.Id.Entry);
    internal static PredictorStreamState RngState(PredictorStream stream, Rng rng)
    {
        var r = rng.ToSerializable(); return new(stream, r.state0, r.state1, r.state2, r.state3, r.counter);
    }
    internal static CrystalSphereMinigame? FindGame(Node root)
    {
        if (root is NCrystalSphereScreen screen && screen.IsInsideTree())
            return typeof(NCrystalSphereScreen).GetField("_entity", Fields)?.GetValue(screen) as CrystalSphereMinigame
                ?? throw new InvalidOperationException("CrystalCaptureField:_entity");
        foreach (Node child in root.GetChildren()) if (FindGame(child) is { } game) return game;
        return null;
    }
    private static (Player Player, EventModel Event, CrystalSphereMinigame? Game) Scene(IRunState run, Node root)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var player = CurrentPlayer(run);
        if (run.CurrentRoom is not EventRoom room || room.CanonicalEvent.Id.Entry != "CRYSTAL_SPHERE")
            throw new InvalidOperationException("CrystalNotCurrentScene");
        var ev = room.LocalMutableEvent;
        var game = FindGame(root);
        if (!ReferenceEquals(ev.Owner, player) || game != null && !ReferenceEquals(Read<Player>(game, "_owner"), player))
            throw new InvalidOperationException("CrystalPlayerMismatch");
        if (game != null && (game.IsFinished || IsClickPending(game)))
            throw new InvalidOperationException("CrystalSceneBusy");
        if (game == null && (typeof(EventModel).GetField("_currentOptions", Fields)?.GetValue(ev)
            is not List<MegaCrit.Sts2.Core.Events.EventOption> options || options.Count == 0 || options.Any(o => o.WasChosen)))
            throw new InvalidOperationException("CrystalSceneBusy");
        if (ev.IsFinished) throw new InvalidOperationException("CrystalSceneFinished");
        return (player, ev, game);
    }
    internal static Player CurrentPlayer(IRunState run) => LocalContext.GetMe(run)
        ?? throw new InvalidOperationException("CrystalLocalPlayerMissing");
    // The event's appearance gate (100 gold for every player) is not a
    // payment lock. Inspect the live choices without calling their handlers.
    private static (int Price, bool CanPay, bool CanBorrow) EntryOptions(EventModel ev)
    {
        var options = typeof(EventModel).GetField("_currentOptions", Fields)?.GetValue(ev)
            as List<MegaCrit.Sts2.Core.Events.EventOption>;
        bool Offered(string key) => options?.Count(o => o.TextKey == key && !o.IsLocked && !o.IsProceed && !o.WasChosen) == 1;
        return (ev.DynamicVars["UncoverFutureCost"].IntValue,
            Offered("CRYSTAL_SPHERE.pages.INITIAL.options.UNCOVER_FUTURE"),
            Offered("CRYSTAL_SPHERE.pages.INITIAL.options.PAYMENT_PLAN"));
    }
    internal static string Fingerprint(IRunState run, Node root)
    {
        var (player, ev, game) = Scene(run, root);
        return SceneFingerprint(run, player, ev, game);
    }
    internal static string SceneFingerprint(IRunState run, Player player, EventModel ev, CrystalSphereMinigame? game)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        var parts = new StringBuilder();
        parts.Append(run.Rng.StringSeed).Append('/').Append(run.TotalFloor).Append('/').Append(Id(run))
            .Append('/').Append(Id(ev)).Append('/').Append(Id(player)).Append('/').Append(game == null ? 0 : Id(game));
        parts.Append(JsonSerializer.Serialize(player.ToSerializable(), FingerprintJson));
        // Current-player snapshot policy: partner Niche/shared-bag changes are
        // not a reason to discard this player's board/identity/upgrade plan.
        parts.Append('/').Append(player.NetId).Append('/').Append(run.GetPlayerSlotIndex(player)).Append('/').Append(run.Players.Count);
        parts.Append(JsonSerializer.Serialize(ev.Rng.ToSerializable(), FingerprintJson));
        if (game == null) parts.Append('/').Append(EntryOptions(ev));
        parts.Append(JsonSerializer.Serialize(Bag(player.RelicGrabBag), FingerprintJson));
        foreach (var modifier in run.Modifiers)
        {
            parts.Append(modifier.Id);
            if (modifier is MegaCrit.Sts2.Core.Models.Modifiers.CharacterCards characterCards) parts.Append(characterCards.CharacterModel);
        }
        foreach (var relic in player.Relics)
            if (relic.Id.Entry == "SILKEN_TRESS") parts.Append(Read<bool>(relic, "_isUsed"));
        if (game != null)
        {
            // Selecting Small/Big is free; every witness explicitly chooses its
            // tool before each reveal. A tool toggle does not invalidate results.
            parts.Append(game.DivinationCount).Append('/');
            foreach (var cell in game.cells) parts.Append(cell.IsHidden ? '1' : '0');
            foreach (var item in Read<List<CrystalSphereItem>>(game, "_revealed")) parts.Append(game.Items.ToList().IndexOf(item)).Append(',');
            foreach (var item in game.Items) parts.Append(item.Position).Append(JsonSerializer.Serialize(item.ToSerializable(), FingerprintJson));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(parts.ToString())));
    }
    internal static CrystalSphereLiveSnapshot Capture(IRunState run, Node root, string version)
    {
        var (player, ev, game) = Scene(run, root);
        return CaptureScene(run, player, ev, game, version);
    }
    internal static CrystalSphereLiveSnapshot CaptureScene(IRunState run, Player player, EventModel ev,
        CrystalSphereMinigame? game, string version)
    {
        RuntimeSnapshotThreadGuard.RequireMainThread();
        if (!run.Players.Contains(player) || !ReferenceEquals(ev.Owner, player) ||
            game != null && !ReferenceEquals(Read<Player>(game, "_owner"), player))
            throw new InvalidOperationException("CrystalPlayerMismatch");
        string before = SceneFingerprint(run, player, ev, game);
        var unlock = player.UnlockState.ToSerializable();
        var discovered = run.Acts.Select(Key).ToImmutableArray();
        var personalBag = Bag(player.RelicGrabBag);
        var (catalog, unmodeled) = CrystalSphereCatalogCapture.Capture(run, player);
        var relicModels = ModelDb.AllRelics.ToDictionary(Key);
        var relicKeys = relicModels.Keys.Concat(personalBag.Original.Select(r=>r.Key))
            .Concat(personalBag.Buckets.SelectMany(b=>b.Entries)).Concat(personalBag.MultiplayerFallback).Distinct().ToArray();
        bool UnmodeledRelic(ModelKey key) => !relicModels.TryGetValue(key,out var relic) || relic.GetType().Assembly != typeof(RelicModel).Assembly;
        var eligible = relicKeys.Where(k=>UnmodeledRelic(k) || relicModels[k].IsAllowed(run)).ToImmutableHashSet();
        unmodeled = unmodeled.Concat(relicKeys.Where(UnmodeledRelic))
            .Distinct().ToImmutableArray();
        string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, FingerprintJson))));
        var context = new PredictorContext(run.Rng.StringSeed, version, Key(player.Character), run.AscensionLevel,
            Hash(catalog), Hash(unlock), unlock.UnlockedEpochs.ToImmutableArray(),
            unlock.EncountersSeen.Select(k => new ModelKey(k.Category, k.Entry)).ToImmutableArray(), discovered, unlock.NumberOfRuns)
        {
            Catalog = catalog,
            Crystal = new(run.Players.Count, run.GetPlayerSlotIndex(player), player.NetId, eligible) { UnmodeledSources = unmodeled }
        };
        if (!unmodeled.IsEmpty) RolltheSpire2.Bootstrap.RuntimeLog.Info("crystalUnmodeledSources=" + string.Join(',', unmodeled.Select(k => k.Serialized)) + ";policy=base-properties-only;no-custom-hooks");
        context = context with { Modifiers = run.Modifiers.Select(m => new PredictorRunModifier(Key(m),
            m is MegaCrit.Sts2.Core.Models.Modifiers.CharacterCards characterCards
                ? new ModelKey(characterCards.CharacterModel.Category, characterCards.CharacterModel.Entry) : null)).ToImmutableArray() };
        long id = 1;
        var cards = player.Deck.Cards.Select(c =>
        {
            var card = new PredictorCard(id++, Key(c),
                Enum.TryParse<RolltheSpire2.Core.Effects.Snapshots.EffectCardType>(c.Type.ToString(), out var cardType) ? cardType : RolltheSpire2.Core.Effects.Snapshots.EffectCardType.Other,
                c.CurrentUpgradeLevel, c.MaxUpgradeLevel, c.IsRemovable, c.FloorAddedToDeck ?? 0,
                c.Enchantment == null ? null : Key(c.Enchantment), c.Enchantment?.Amount ?? 0);
            if (!context.UsesNonCombatGeneration || c.GetType().Assembly != typeof(CardModel).Assembly) return card;
            var observed = PredictorLiveRunCapture.Card(c, catalog, captureSort: true);
            return card with
            {
                Affliction = observed.Affliction, ObservedSort = observed.ObservedSort,
                PermanentCostOverride = observed.PermanentCostOverride,
                IncreasedBlock = observed.IncreasedBlock, IncreasedDamage = observed.IncreasedDamage
            };
        }).ToImmutableArray();
        var relics = player.Relics.Select(r => new PredictorRelic(id++, Key(r), r.FloorAddedToDeck, r.IsMelted)
        {
            IsWax = r.IsWax,
            RewardsSacrificed = r.Id.Entry == "PAELS_WING" ? Counter(r, "RewardsSacrificed") : 0,
            RewardUpgradeUses = r.Id.Entry == "SILVER_CRUCIBLE" ? Counter(r, "TimesUsed") : 0,
            TreasureRoomsEntered = r.Id.Entry == "SILVER_CRUCIBLE" ? Counter(r, "TreasureRoomsEntered") : 0,
            SilkenUsed = r.Id.Entry == "SILKEN_TRESS" && Read<bool>(r, "_isUsed"),
            BookOfFiveRingsCardsAdded = r.Id.Entry == "BOOK_OF_FIVE_RINGS" ? Counter(r, "CardsAdded") : 0,
            MawBankSpent = r.Id.Entry == "MAW_BANK" && r.IsUsedUp
        }).ToImmutableArray();
        var potions = player.PotionSlots.Select(p => p == null ? null : new PredictorPotion(id++, Key(p))).ToImmutableArray();
        var odds = player.PlayerOdds.ToSerializable();
        var streams = PredictorOperationCapture.CaptureStreams(run, player, context);
        context = context with { PotionPool = MegaCrit.Sts2.Core.Factories.PotionFactory.GetPotionOptions(player)
            .Select(p => new PredictorPotionOption(Key(p), Enum.Parse<PredictorPotionRarity>(p.Rarity.ToString()), p.CanBeGeneratedInCombat)).ToImmutableArray() };
        var state = new PredictorState(id, new(run.CurrentActIndex + 1, run.TotalFloor, "live:crystal"), player.Gold,
            cards, cards.Select(c => c.Id).ToImmutableArray(), relics, potions, streams,
            new(odds.CardRarityOddsValue, odds.PotionRewardOddsValue), personalBag, Bag(run.SharedRelicGrabBag));
        state.Validate();
        var rng = RngState(PredictorStream.Rewards, ev.Rng);
        var branches = ImmutableArray.CreateBuilder<(string, PredictorCrystalSnapshot)>();
        CrystalEntryTerms? entry = null;
        if (game != null) branches.Add(("Remaining", CaptureBoard(context, state, game)));
        else
        {
            var (price, canPay, canBorrow) = EntryOptions(ev);
            var paid = PredictorRun.CreateCrystalBranch(context, state, rng, false, price);
            var debt = PredictorRun.CreateCrystalBranch(context, state, rng, true, price);
            branches.Add(("Three", paid));
            branches.Add(("Six", debt));
            // Count new copies, not all Debt cards in the existing deck.
            static int Debts(PredictorState s) => s.Deck.Count(id => s.Card(id).Key == new ModelKey("CARD", "DEBT"));
            entry = new(price, state.GoldBudget - paid.State.GoldBudget, Debts(debt.State) - Debts(state),
                debt.State.GoldBudget - state.GoldBudget,
                debt.State.CurrentHealthEffects.Sum(effect => effect.MaxHpDelta) - state.CurrentHealthEffects.Sum(effect => effect.MaxHpDelta),
                canPay, canBorrow);
        }
        if (SceneFingerprint(run, player, ev, game) != before) throw new InvalidOperationException("CrystalSnapshotChanged");
        return new(before, run.Rng.StringSeed, branches.ToImmutable())
        {
            Entry = entry,
            // Both native choices pass this event's RNG directly to the board.
            // An overlapping screen with the right owner alone cannot bind it.
            Origin = game == null || ReferenceEquals(game.Rng, ev.Rng) ? new(Id(run), Id(ev), Id(player)) : null,
            BoardId = game == null ? null : Id(game),
            OpeningCount = game != null && PendingClicks.TryGetValue(game, out var clicks) ? clicks.OpeningCount : null
        };
    }
    internal static PredictorCrystalSnapshot CaptureBoard(PredictorContext context, PredictorState state, CrystalSphereMinigame game)
    {
        var items = game.Items.ToList();
        var revealed = Read<List<CrystalSphereItem>>(game, "_revealed").Select(item => items.IndexOf(item)).ToImmutableArray();
        var entries = items.Select((item, i) =>
        {
            var info = item.ToSerializable();
            string kind = info.type.ToString() switch
            {
                "CardReward" => "CARD_" + info.cardRarity.ToString().ToUpperInvariant(),
                "Potion" => "POTION_" + info.potionRarity.ToString().ToUpperInvariant(),
                "Gold" => info.isBigGold ? "GOLD_BIG" : "GOLD_SMALL", "Curse" => "CURSE", "Relic" => "RELIC",
                _ => throw new InvalidOperationException("CrystalItemUnknown")
            };
            bool placed = game.cells.Cast<CrystalSphereCell>().Any(c => ReferenceEquals(c.Item, item));
            var callbacks = (Delegate?)typeof(CrystalSphereItem).GetField("Revealed", Fields)?.GetValue(item);
            int subscriptions = callbacks?.GetInvocationList().Count(d => ReferenceEquals(d.Target, game)) ?? 0;
            return new PredictorCrystalItem(kind, item.Size.X, item.Size.Y, placed ? item.Position.X : -1,
                placed ? item.Position.Y : -1, subscriptions, revealed.Contains(i));
        }).ToImmutableArray();
        return new(context, state, RngState(PredictorStream.Rewards, game.Rng), game.DivinationCount,
            game.CrystalSphereTool == CrystalSphereMinigame.CrystalSphereToolType.Small ? PredictorCrystalTool.Small : PredictorCrystalTool.Big,
            game.PlacedAllItems, game.cells.Cast<CrystalSphereCell>().Select(c => c.IsHidden).ToImmutableArray(),
            game.cells.Cast<CrystalSphereCell>().Select(c => c.Item == null ? -1 : items.IndexOf(c.Item)).ToImmutableArray(), entries, revealed);
    }
    private static PredictorRelicBag Bag(RelicGrabBag bag)
    {
        // Vanilla FromSerializable restores deques but intentionally leaves
        // the optional refill catalog null (and disables refresh).
        var originalField = typeof(RelicGrabBag).GetField("_originalRelics", Fields)
            ?? throw new InvalidOperationException("CrystalCaptureField:_originalRelics");
        var originals = (List<RelicModel>?)originalField.GetValue(bag);
        var fallback = Read<List<RelicModel>>(bag, "_mpFallbackDequeue");
        var deques = Read<Dictionary<RelicRarity, List<RelicModel>>>(bag, "_deques");
        return new(Read<bool>(bag, "_refreshAllowed"), (originals ?? []).Select(r => new PredictorBagEntry(Key(r), r.Rarity.ToString())).ToImmutableArray(),
            deques.Select(d => new PredictorBagBucket(d.Key.ToString(), d.Value.Select(Key).ToImmutableArray())).ToImmutableArray(),
            fallback.Select(Key).ToImmutableArray()) { HasOriginalCatalog = originals != null };
    }
}
