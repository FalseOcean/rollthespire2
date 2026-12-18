using System.Collections.Immutable;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Rewards;

namespace RolltheSpire2.Core.PredictorRuntime;

internal enum PredictorShopEntryKind { CharacterCard, ColorlessCard, Relic, Potion, CardRemoval }
internal sealed record PredictorShopRelicOption(ModelKey Key, string Rarity, int MerchantCost, bool IsAllowedInShops);
internal sealed record PredictorShopEntry(long Id, PredictorShopEntryKind Kind, ModelKey? Key,
    PredictorCard? Card, int BaseCost, bool IsOnSale, bool Stocked, int Revision)
{
    internal bool IdentityOnly { get; init; }
    internal string? RefillIssue { get; init; }
    internal PredictorOperationShopRefill? OperationRefill { get; init; }
}
internal sealed record PredictorOperationShopRefill(ImmutableArray<NeowEffectCardSnapshot> Pool,
    EffectCardType? Type, EffectCardRarity? Rarity);
internal sealed record PredictorShopOffer(long EntryId, PredictorShopEntryKind Kind, ModelKey? Key,
    PredictorCard? Card, int Cost, bool IsOnSale, bool Stocked, bool Affordable, bool Selectable);
internal sealed record BuyShopEntry(long EntryId, int InventoryRevision) : PredictorInput;
internal sealed record BeginShopCardRemoval(long EntryId, int InventoryRevision) : PredictorInput;
internal sealed record ChooseShopRemovalCard(long CardId) : PredictorInput;
internal sealed record CancelShopCardRemoval : PredictorInput;
internal sealed record OpenShopInventory : PredictorInput;
internal sealed record CloseShopInventory : PredictorInput;
internal sealed record LeaveShop : PredictorInput;

// The live inventory belongs to one open MerchantRoom. Its RNG and bag draws
// have already been committed to Working when the room is entered.
internal sealed partial class PredictorRun
{
    private ImmutableArray<PredictorShopEntry> _shopEntries = [];
    private long? _shopRemovalEntry;
    private int _shopRemovalQuotedCost;
    private int _shopRevision;
    private long? _shopPendingRelicEntry;
    private int _shopPendingGoldBefore;
    private bool _shopPendingRelicIgnoreCost;
    private bool _parasolActive;
    private int _parasolCursor;
    private bool _advancingParasol;
    private bool _shopInventoryOpen;

    internal ImmutableArray<PredictorShopEntry> ShopEntries => _shopEntries;
    internal bool ShopInventoryOpen => _shopInventoryOpen;
    internal bool CanUseFoulPotionInShop => Phase == PredictorPhase.Shop && !_shopInventoryOpen &&
        !_parasolActive && _shopRemovalEntry == null;
    internal void ApplyFoulPotionInShop(long potionId)
    {
        if (!CanUseFoulPotionInShop) throw new InvalidOperationException("PredictorFoulPotionShopTargetUnavailable");
        int before = Working.GoldBudget;
        Working = PredictorSettlementEffects.TakeGold(Working, 100);
        Accept(new("FoulPotionShopGold", potionId, [], before, Working.GoldBudget));
    }
    internal ImmutableArray<PredictorShopOffer> ShopOffers => _shopEntries.Select(e =>
    {
        int cost = ShopCost(e);
        bool selectable = Phase == PredictorPhase.Shop && _shopInventoryOpen && !_parasolActive &&
            _shopRemovalEntry == null && e.Stocked && !e.IdentityOnly &&
            Working.GoldBudget >= cost && (e.Kind != PredictorShopEntryKind.CardRemoval ||
                Working.Deck.Any(id => Working.Card(id).Removable));
        return new PredictorShopOffer(e.Id, e.Kind, e.Key, e.Card, cost, e.IsOnSale,
            e.Stocked, Working.GoldBudget >= cost, selectable);
    }).ToImmutableArray();
    internal int ShopInventoryRevision => _shopRevision;
    internal bool ShopParasolActive => _parasolActive;
    internal int ShopParasolCursor => _parasolCursor;
    internal ImmutableArray<long> ShopRemovalCandidates => _shopRemovalEntry == null ? [] :
        Working.Deck.Where(id => Working.Card(id).Removable).ToImmutableArray();

    internal void ResetShop()
    {
        _shopEntries = [];
        _shopRemovalEntry = null;
        _shopRemovalQuotedCost = 0;
        _shopRevision = 0;
        _shopPendingRelicEntry = null;
        _shopPendingGoldBefore = 0;
        _shopPendingRelicIgnoreCost = false;
        _parasolActive = false;
        _parasolCursor = 0;
        _advancingParasol = false;
        _shopInventoryOpen = false;
    }

    internal void EnterShop(PredictorPosition position)
    {
        RequireRouteSimulation();
        if (Phase != PredictorPhase.Complete || !Working.OpeningCompleted)
            throw new InvalidOperationException("PredictorShopEntryInvalid");
        if (Context.Catalog?.ShopRelics.IsDefaultOrEmpty != false)
            throw new InvalidOperationException("PredictorShopRelicCatalogMissing");
        var state = Working with { Position = position };
        // Since 0.113 the inventory constructor rolls relics and potions before
        // Setup populates any cards. AllEntries and Parasol still visit cards first.
        var entries = ImmutableArray.CreateBuilder<PredictorShopEntry>(14);
        bool modern = Context.UsesNonCombatGeneration;
        var supplies = modern ? GenerateShopSupplies(ref state) : null;
        int sale = -1;
        if (!modern) (sale, state) = state.Draw(PredictorStream.Shops, 0, 5);
        long nextId = state.NextInstanceId;
        Span<EffectCardRarity> rarities = stackalloc EffectCardRarity[5];
        for (int i = 0; i < 5; i++)
        {
            var type = i switch { 0 or 1 => EffectCardType.Attack, 2 or 3 => EffectCardType.Skill, _ => EffectCardType.Power };
            (var card, rarities[i], state) = ShopCard(state, Context.Catalog.CharacterCards, entries, type, null);
            (int cost, state) = PriceCard(state, rarities[i], false);
            entries.Add(new(nextId++, PredictorShopEntryKind.CharacterCard, card.Key, card, cost, false, true, 0));
            if (i == sale) SetOnSale(i, rarities[i]);
        }
        foreach (var rarity in new[] { EffectCardRarity.Uncommon, EffectCardRarity.Rare })
        {
            (var card, _, state) = ShopCard(state, Context.Catalog.ColorlessCards, entries, null, rarity);
            (int cost, state) = PriceCard(state, rarity, true);
            entries.Add(new(nextId++, PredictorShopEntryKind.ColorlessCard, card.Key, card, cost, false, true, 0));
        }
        if (modern)
        {
            (sale, state) = state.Draw(PredictorStream.Shops, 0, 5);
            SetOnSale(sale, rarities[sale]);
        }
        foreach (var (kind, key, cost) in supplies ?? GenerateShopSupplies(ref state))
            entries.Add(new(nextId++, kind, key, null, cost, false, true, 0));
        int removeCost = RemovalBaseCost + RemovalIncrease * state.CardShopRemovalsUsed;
        entries.Add(new(nextId++, PredictorShopEntryKind.CardRemoval, null, null, removeCost, false,
            !Context.HasRunModifier("HOARDER"), 0));
        state = state with { NextInstanceId = nextId };
        state.Validate();
        Working = state;
        ResetShop();
        _shopEntries = entries.MoveToImmutable();
        _inputs = [];
        Rewards = [];
        Phase = PredictorPhase.Shop;
        _requestId++;

        // SetOnSale rolls the price again, even when the first quote was just generated.
        void SetOnSale(int slot, EffectCardRarity rarity)
        {
            var entry = entries[slot];
            (int cost, state) = PriceCard(state, rarity, false);
            entries[slot] = entry with { BaseCost = cost / 2, IsOnSale = true };
        }
    }

    private List<(PredictorShopEntryKind Kind, ModelKey Key, int Cost)> GenerateShopSupplies(ref PredictorState state)
    {
        var supplies = new List<(PredictorShopEntryKind, ModelKey, int)>(6);
        string[] rarities = new string[3];
        for (int i = 0; i < 2; i++) (rarities[i], state) = RollShopRelicRarity(state);
        rarities[2] = "Shop";
        foreach (string rarity in rarities)
        {
            (var key, state) = ShopRelic(state, rarity, []);
            (int cost, state) = PriceMerchantRelic(state, key);
            supplies.Add((PredictorShopEntryKind.Relic, key, cost));
        }
        var potions = PredictorRewardGeneration.GeneratePotions(Context, ref state, 3, PredictorStream.Shops);
        foreach (var potion in potions)
        {
            (int cost, state) = PricePotion(state, potion);
            supplies.Add((PredictorShopEntryKind.Potion, potion, cost));
        }
        return supplies;
    }

    private int RemovalBaseCost => Context.Ascension >= 6 ? 100 : 75;
    private int RemovalIncrease => Context.Ascension >= 6 ? 50 : 25;

    // Called by the room-entry hook traversal after its synchronous listeners
    // have returned. Vanilla starts this task, yields for a UI frame, then
    // purchases entries in inventory order; the caller owns that placement.
    internal void BeginShopParasol(CancellationToken token = default)
    {
        if (Phase != PredictorPhase.Shop || _parasolActive ||
            !PredictorSettlementEffects.Has(Working, "LORDS_PARASOL"))
            throw new InvalidOperationException("PredictorShopParasolEntryInvalid");
        _parasolActive = true;
        _parasolCursor = 0;
        ContinueShopParasol(token);
    }

    private void ContinueShopParasol(CancellationToken token)
    {
        if (!_parasolActive || _advancingParasol) return;
        _advancingParasol = true;
        try
        {
            while (_parasolCursor < _shopEntries.Length - 1)
            {
                token.ThrowIfCancellationRequested();
                int slot = _parasolCursor;
                if (_preview.ShopAutomaticPurchaseAllowed?.Invoke(slot) == false) return;
                _parasolCursor++;
                if (!_shopEntries[slot].Stocked) continue;
                var result = BuyShop(slot, ShopCost(_shopEntries[slot]), token, ignoreCost: true);
                if (Phase != PredictorPhase.Shop || result == PredictorInputResult.Invalid)
                    return; // A relic's nested obtain owns the next choice.
                // Vanilla continues after failed potion procurement too.
            }
            var removal = _shopEntries[^1];
            if (_preview.ShopAutomaticPurchaseAllowed?.Invoke(_shopEntries.Length - 1) == false) return;
            if (!removal.Stocked)
            {
                _parasolActive = false;
                return;
            }
            if (Working.Deck.All(id => !Working.Card(id).Removable))
            {
                // FromDeckForRemoval returns an empty selection before opening
                // a picker. The merchant removal wrapper then returns false;
                // the entry remains stocked and Parasol's task ends.
                _parasolActive = false;
                return;
            }
            _shopRemovalEntry = removal.Id;
            _shopRemovalQuotedCost = 0;
            Accept(new("ParasolBeginRemoval", removal.Id, [], Working.GoldBudget, null));
        }
        finally { _advancingParasol = false; }
    }

    internal PredictorInputResult TrySubmitShop(PredictorInput input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Phase != PredictorPhase.Shop) return PredictorInputResult.Invalid;
        if (input is OpenShopInventory && !_shopInventoryOpen && !_parasolActive && _shopRemovalEntry == null)
        {
            _shopInventoryOpen = true;
            Accept(new("OpenShopInventory", 0, [], null, null));
            return PredictorInputResult.Accepted;
        }
        if (input is CloseShopInventory && _shopInventoryOpen && !_parasolActive && _shopRemovalEntry == null)
        {
            _shopInventoryOpen = false;
            Accept(new("CloseShopInventory", 0, [], null, null));
            return PredictorInputResult.Accepted;
        }
        if (_shopRemovalEntry != null)
        {
            if (input is CancelShopCardRemoval && !_parasolActive)
            {
                _shopRemovalEntry = null;
                Accept(new("CancelShopCardRemoval", 0, [], null, null));
                return PredictorInputResult.Accepted;
            }
            if (input is not ChooseShopRemovalCard choose || !ShopRemovalCandidates.Contains(choose.CardId))
                return PredictorInputResult.Invalid;
            int before = Working.GoldBudget;
            if (before < _shopRemovalQuotedCost && Context.Operation == null) return PredictorInputResult.Invalid;
            Working = Working with { GoldBudget = Math.Max(0, before - _shopRemovalQuotedCost) };
            ApplySpoilsMapBeforeRemoved(choose.CardId);
            RemoveCards([choose.CardId]);
            Working = Working with { CardShopRemovalsUsed = Working.CardShopRemovalsUsed + 1 };
            int index = _shopEntries.FindIndex(e => e.Id == _shopRemovalEntry.Value);
            _shopEntries = _shopEntries.SetItem(index, _shopEntries[index] with { Stocked = false, Revision = ++_shopRevision });
            _shopRemovalEntry = null;
            ShopAfterPurchase(_shopRemovalQuotedCost);
            RefreshShopCards();
            Accept(new(_parasolActive ? "ParasolChooseRemovalCard" : "ChooseShopRemovalCard",
                choose.CardId, [], before, Working.GoldBudget));
            if (_parasolActive) _parasolActive = false;
            return PredictorInputResult.Accepted;
        }
        if (_parasolActive) return PredictorInputResult.Invalid;
        if (input is LeaveShop)
        {
            if (_shopInventoryOpen) return PredictorInputResult.NotAllowed;
            Accept(new("LeaveShop", 0, [], null, null));
            ResetShop();
            CompleteNode();
            return PredictorInputResult.Accepted;
        }
        if (!_shopInventoryOpen) return PredictorInputResult.NotAllowed;
        long id; int revision;
        if (input is BeginShopCardRemoval begin) { id = begin.EntryId; revision = begin.InventoryRevision; }
        else if (input is BuyShopEntry buy) { id = buy.EntryId; revision = buy.InventoryRevision; }
        else return PredictorInputResult.Invalid;
        if (revision != _shopRevision) return PredictorInputResult.Stale;
        int slot = _shopEntries.FindIndex(e => e.Id == id);
        if (slot < 0 || !_shopEntries[slot].Stocked || _shopEntries[slot].IdentityOnly) return PredictorInputResult.Invalid;
        var entry = _shopEntries[slot];
        int price = ShopCost(entry);
        if (Working.GoldBudget < price) return PredictorInputResult.Invalid;
        if (entry.Kind == PredictorShopEntryKind.CardRemoval)
        {
            if (input is not BeginShopCardRemoval || Working.Deck.All(cardId => !Working.Card(cardId).Removable)) return PredictorInputResult.Invalid;
            _shopRemovalEntry = id;
            _shopRemovalQuotedCost = price;
            Accept(new("BeginShopCardRemoval", id, [], Working.GoldBudget, null));
            return PredictorInputResult.Accepted;
        }
        if (input is not BuyShopEntry) return PredictorInputResult.Invalid;
        return BuyShop(slot, price, token, ignoreCost: false);
    }

    private PredictorInputResult BuyShop(int slot, int quotedPrice, CancellationToken token, bool ignoreCost)
    {
        var entry = _shopEntries[slot];
        int before = Working.GoldBudget;
        switch (entry.Kind)
        {
            case PredictorShopEntryKind.CharacterCard or PredictorShopEntryKind.ColorlessCard:
                Working = AcquireShopCard(Working, entry.Card!);
                if (!ignoreCost) Working = Working with { GoldBudget = Working.GoldBudget - ShopCost(entry) };
                break;
            case PredictorShopEntryKind.Relic:
                if (!ignoreCost) Working = Working with { GoldBudget = Working.GoldBudget - quotedPrice };
                _shopPendingRelicEntry = entry.Id;
                _shopPendingGoldBefore = before;
                _shopPendingRelicIgnoreCost = ignoreCost;
                if (!BeginObtainRelic(entry.Key!.Value, null, PredictorObtainReturn.Shop, entry.Id, token))
                {
                    Accept(new(ignoreCost ? "ParasolBeginRelicObtain" : "BeginShopRelicObtain", entry.Id,
                        [], before, Working.GoldBudget));
                    return PredictorInputResult.Accepted;
                }
                return ResumeShopAfterRelicObtain(entry.Id);
            case PredictorShopEntryKind.Potion:
                if (PredictorSettlementEffects.Has(Working, "SOZU")) return PredictorInputResult.NotAllowed;
                int empty = Working.PotionSlots.FindIndex(p => p == null);
                if (empty < 0) return PredictorInputResult.TooFull;
                long instanceId = Working.NextInstanceId;
                Working = Working with { NextInstanceId = instanceId + 1,
                    PotionSlots = Working.PotionSlots.SetItem(empty, new(instanceId, entry.Key!.Value)) };
                if (!ignoreCost) Working = Working with { GoldBudget = Working.GoldBudget - ShopCost(entry) };
                break;
            default: return PredictorInputResult.Invalid;
        }
        FinishShopPurchase(slot, before, entry.Id, ignoreCost);
        return PredictorInputResult.Accepted;
    }

    internal PredictorInputResult ResumeShopAfterRelicObtain(long entryId)
    {
        if (_shopPendingRelicEntry != entryId) throw new InvalidOperationException("PredictorShopRelicContinuationInvalid");
        int slot = _shopEntries.FindIndex(e => e.Id == entryId);
        if (slot < 0) throw new InvalidOperationException("PredictorShopRelicEntryMissing");
        int before = _shopPendingGoldBefore;
        bool ignoreCost = _shopPendingRelicIgnoreCost;
        _shopPendingRelicEntry = null;
        _shopPendingRelicIgnoreCost = false;
        // Direct obtain pickers return through Rewards. The suspended merchant
        // transaction owns the return phase, including Parasol's next purchase.
        Phase = PredictorPhase.Shop;
        FinishShopPurchase(slot, before, entryId, ignoreCost);
        if (_parasolActive) ContinueShopParasol(default);
        return PredictorInputResult.Accepted;
    }

    private void FinishShopPurchase(int slot, int before, long entryId, bool ignoreCost)
    {
        var entry = _shopEntries[slot];
        // Vanilla returns a fresh Cost read after acquisition. For a newly
        // obtained discount relic this may differ from the amount just paid.
        int goldSpent = ignoreCost ? 0 : ShopCost(entry);
        bool restock = OperationShopPriceHooksApply && PredictorSettlementEffects.Has(Working, "THE_COURIER");
        if (restock) RestockShop(slot);
        else _shopEntries = _shopEntries.SetItem(slot, entry with { Stocked = false, Card = null, Key = null, Revision = _shopRevision + 1 });
        _shopRevision++;
        ShopAfterPurchase(goldSpent);
        // Each purchased entry notifies the inventory. Existing card results are
        // modified again, but their canonical identity and base price stay put.
        RefreshShopCards();
        Working.Validate();
        Accept(new(ignoreCost ? "ParasolBuyShopEntry" : "BuyShopEntry", entryId, [], before, Working.GoldBudget));
    }

    private PredictorState AcquireShopCard(PredictorState state, PredictorCard prototype)
    {
        var card = prototype;
        // CardPileCmd.Add runs TryModifyCardBeingAddedToDeck after the
        // merchant creation-result pass. An Egg may upgrade the same card
        // again at this distinct hook site.
        foreach (var relic in state.Relics.Where(r => !r.Melted))
        {
            card = PredictorRewardGeneration.UpgradeOnDeckAddWithEgg(card, relic.Key.Entry);
            if (relic.Key.Entry == "FRESNEL_LENS" && card.Enchantment == null &&
                card.Type is EffectCardType.Attack or EffectCardType.Skill or EffectCardType.Power &&
                ShopGainsBlock(card))
                card = card with { Enchantment = new("ENCHANTMENT", "NIMBLE"), EnchantmentAmount = 2 };
        }
        card = card with { Id = state.NextInstanceId, FloorAdded = state.Position.Floor };
        return state with { NextInstanceId = state.NextInstanceId + 1,
            Cards = state.Cards.Add(card), Deck = state.Deck.Add(card.Id) };
    }

    private void ShopAfterPurchase(int spent)
    {
        if (spent > 0)
        {
            int maw = Working.Relics.FindIndex(r => !r.Melted && !r.MawBankSpent && r.Key.Entry == "MAW_BANK");
            if (maw >= 0) Working = Working with { Relics = Working.Relics.SetItem(maw, Working.Relics[maw] with { MawBankSpent = true }) };
        }
    }

    private int ShopCost(PredictorShopEntry entry)
    {
        if (!OperationShopPriceHooksApply) return entry.BaseCost;
        decimal price = entry.BaseCost;
        if (PredictorSettlementEffects.Has(Working, "MEMBERSHIP_CARD")) price *= .5m;
        if (PredictorSettlementEffects.Has(Working, "THE_COURIER")) price *= .8m;
        return (int)price;
    }

    // The native shop deck pickers affect the deck, and may trigger copy/gold
    // effects. None change the relic bag, price multipliers or refill streams.
    // Price this slot from the already-paid state without accepting a deck choice.
    internal static PredictorShopOffer PreviewRelicRefill(PredictorOperationSnapshot snapshot,
        PredictorOperationShopScene scene, PredictorOperationResult paid, long entryId)
    {
        var known = new OperationKnownResults();
        var context = snapshot.Context with { Operation = snapshot.Context.Operation! with { KnownResults = known } };
        var run = new PredictorRun(context, paid.State);
        scene.Restore(run);
        int slot = run._shopEntries.FindIndex(entry => entry.Id == entryId && entry.Kind == PredictorShopEntryKind.Relic);
        try
        {
            run.RestockShop(slot);
            return run.ShopOffers[slot];
        }
        catch (Exception error) when (error is not OperationCanceledException && known.Sections.Count > 0)
        { throw known.Interrupt(error); }
    }

    private void RestockShop(int slot)
    {
        var old = _shopEntries[slot];
        if (old.RefillIssue is { } issue) throw new InvalidOperationException(issue);
        var state = Working;
        PredictorShopEntry replacement;
        switch (old.Kind)
        {
            case PredictorShopEntryKind.CharacterCard or PredictorShopEntryKind.ColorlessCard:
                var pool = old.Kind == PredictorShopEntryKind.CharacterCard ? Context.Catalog!.CharacterCards : Context.Catalog!.ColorlessCards;
                EffectCardType? type = old.Kind == PredictorShopEntryKind.CharacterCard ? old.Card!.Type : null;
                EffectCardRarity? rarity = old.OperationRefill == null && old.Kind == PredictorShopEntryKind.ColorlessCard ?
                    Context.Catalog!.ColorlessCards.Single(c => c.CardKey == old.Key).Rarity : null;
                if (Context.Operation != null && old.OperationRefill is { } actual)
                {
                    pool = actual.Pool;
                    type = actual.Type;
                    rarity = actual.Rarity;
                }
                (var card, var cardRarity, state) = ShopCard(state, pool, _shopEntries, type, rarity);
                RecordRestockIdentity(card.Key, card);
                (int cardPrice, state) = PriceCard(state, cardRarity, old.Kind == PredictorShopEntryKind.ColorlessCard);
                replacement = old with { Key = card.Key, Card = card, BaseCost = cardPrice, IsOnSale = false, Revision = _shopRevision + 1 };
                break;
            case PredictorShopEntryKind.Relic:
                (string relicRarity, state) = RollShopRelicRarity(state);
                var blacklist = _shopEntries.Where(e => e.Kind == PredictorShopEntryKind.Relic && e.Key != null).Select(e => e.Key!.Value).ToImmutableHashSet();
                (var key, state) = ShopRelic(state, relicRarity, blacklist);
                RecordRestockIdentity(key, null);
                (int relicPrice, state) = PriceMerchantRelic(state, key);
                replacement = old with { Key = key, BaseCost = relicPrice, Revision = _shopRevision + 1 };
                break;
            case PredictorShopEntryKind.Potion:
                var potion = PredictorRewardGeneration.GeneratePotions(Context, ref state, 1, PredictorStream.Shops)[0];
                RecordRestockIdentity(potion, null);
                (int potionPrice, state) = PricePotion(state, potion);
                replacement = old with { Key = potion, BaseCost = potionPrice, Revision = _shopRevision + 1 };
                break;
            default: throw new InvalidOperationException("PredictorShopRestockInvalid");
        }
        Working = state;
        _shopEntries = _shopEntries.SetItem(slot, replacement);
        if (Context.Operation?.KnownResults is { } known)
        {
            var section = known.Sections[^1];
            known.Sections[^1] = section with { Rows = [section.Rows[0] with { Price = ShopCost(replacement) }] };
        }
    }

    private void RecordRestockIdentity(ModelKey key, PredictorCard? card)
    {
        if (Context.Operation?.KnownResults is not { } known) return;
        var row = card == null ? new OperationOutcome(OperationOutcomeAction.Restock, [key], [], false)
            : new OperationOutcome(OperationOutcomeAction.Restock, [], [card], false);
        known.Sections.Add(new(new("RELIC", "THE_COURIER"), [row], [])
            { Category = OperationOutcomeCategory.ShopRestock, FeatureId = "shop:restock" });
    }

    private void RefreshShopCards()
    {
        for (int i = 0; i < _shopEntries.Length; i++)
        {
            var entry = _shopEntries[i];
            if (!entry.Stocked || entry.Card == null) continue;
            // Reapplying result hooks does not replace this stock occurrence.
            // The card payload still records any real hook change; inventory
            // command freshness belongs to the separate global revision.
            _shopEntries = _shopEntries.SetItem(i, entry with { Card = ApplyMerchantCardResults(entry.Card) });
        }
    }

    private PredictorCard ApplyMerchantCardResults(PredictorCard card)
    {
        foreach (var relic in Working.Relics.Where(r => !r.Melted))
        {
            card = PredictorRewardGeneration.UpgradeWithEgg(card, relic.Key.Entry);
            if (relic.Key.Entry == "FRESNEL_LENS" && card.Enchantment == null &&
                card.Type is EffectCardType.Attack or EffectCardType.Skill or EffectCardType.Power &&
                ShopGainsBlock(card))
                card = card with { Enchantment = new("ENCHANTMENT", "NIMBLE"), EnchantmentAmount = 2 };
        }
        return card;
    }

    private (PredictorCard Card, EffectCardRarity Rarity, PredictorState State) ShopCard(PredictorState state,
        ImmutableArray<NeowEffectCardSnapshot> initialPool, IEnumerable<PredictorShopEntry> current,
        EffectCardType? type, EffectCardRarity? fixedRarity)
    {
        var excluded = current.Where(e => e.Key.HasValue && e.Kind is PredictorShopEntryKind.CharacterCard or PredictorShopEntryKind.ColorlessCard).Select(e => e.Key!.Value).ToImmutableHashSet();
        bool modern = Context.UsesNonCombatGeneration;
        var pool = (modern ? initialPool : initialPool.Where(c => !excluded.Contains(c.CardKey))).ToList();
        var currentCharacterCards = Context.Catalog!.CharacterCards.Select(c => c.CardKey).ToImmutableHashSet();
        foreach (var modifier in Context.Modifiers.Where(m => m.Key.Entry == "CHARACTER_CARDS"))
        {
            if (modifier.Character is not { } character)
                throw new InvalidOperationException("PredictorCharacterCardsModifierTargetMissing");
            if (pool.Any(c => !currentCharacterCards.Contains(c.CardKey))) continue;
            var target = Context.Catalog.CharacterPools.Single(p => p.Character == character).Cards;
            foreach (var key in target)
                pool.Add(Context.Catalog.AllCharacterCards.First(c => c.CardKey == key));
        }
        if (modern) pool = pool.Where(c => !excluded.Contains(c.CardKey)).DistinctBy(c => c.CardKey).ToList();
        pool = pool.Where(c => c.Rarity is not (EffectCardRarity.Basic or EffectCardRarity.Ancient) &&
            c.IsUnlockedInCapturedPool && (Context.Operation?.PlayerCount > 1 || !c.IsMultiplayerOnly)).ToList();
        var rng = state.Streams.Single(s => s.Stream == PredictorStream.Shops).Restore();
        var stream = ShopRarityStream;
        var rolls = stream == PredictorStream.Shops ? rng : state.Streams.Single(s => s.Stream == stream).Restore();
        EffectCardRarity rarity;
        if (fixedRarity is { } fixedValue) rarity = fixedValue;
        else
        {
            rarity = CardRarityRules.EvaluateWithOffset(rolls.NextFloat(), CardBaseOddsType.Shop,
                Context.Ascension, state.Odds.CardRarityOffset).Rarity;
            var first = rarity;
            while (!pool.Any(c => c.Rarity == rarity && c.CardType == type))
            {
                rarity = rarity switch { EffectCardRarity.Common => EffectCardRarity.Uncommon,
                    EffectCardRarity.Uncommon => EffectCardRarity.Rare, _ => EffectCardRarity.Common };
                if (rarity == first) throw new InvalidOperationException("PredictorShopCardPoolDepleted");
            }
        }
        var options = pool.Where(c => c.Rarity == rarity && (type == null || c.CardType == type)).ToArray();
        if (options.Length == 0) throw new InvalidOperationException("PredictorShopCardPoolDepleted");
        var selected = options[rng.NextInt(options.Length)];
        rolls.NextFloat(); // Merchant cards still consume a zero-chance upgrade roll.
        state = state.WithRng(PredictorStream.Shops, rng);
        if (stream != PredictorStream.Shops) state = state.WithRng(stream, rolls);
        var card = ApplyMerchantCardResults(PredictorInitialization.ToCard(selected));
        return (card, selected.Rarity, state);
    }

    private static (int Cost, PredictorState State) PriceCard(PredictorState state, EffectCardRarity rarity, bool colorless)
    {
        var rng = state.Streams.Single(s => s.Stream == PredictorStream.Shops).Restore();
        int price = MerchantCardPrice.Calculate(rarity, colorless, rng.NextDouble());
        return (price, state.WithRng(PredictorStream.Shops, rng));
    }

    private PredictorStream ShopRarityStream => Context.UsesNonCombatGeneration ? PredictorStream.Shops : PredictorStream.Rewards;

    private (string Rarity, PredictorState State) RollShopRelicRarity(PredictorState state)
    {
        var stream = ShopRarityStream;
        var rng = state.Streams.Single(s => s.Stream == stream).Restore();
        float roll = rng.NextFloat();
        return (roll < .5f ? "Common" : roll < .83f ? "Uncommon" : "Rare", state.WithRng(stream, rng));
    }

    private (ModelKey Key, PredictorState State) ShopRelic(PredictorState state, string rarity, ImmutableHashSet<ModelKey> blacklist)
    {
        var catalog = Context.Catalog!.ShopRelics;
        // Only run-wide disallowance prunes the bag. Unsellable relics and
        // entries blocked by this refill stay available for future rewards.
        var pulled = state.PersonalBag.Pull(rarity, true,
            k => PredictorRewardGeneration.RelicAllowed(Context, state, k),
            k => !blacklist.Contains(k) && catalog.Any(r => r.Key == k && r.IsAllowedInShops));
        var key = pulled.Key ?? new ModelKey("RELIC", "CIRCLET");
        return (key, state with { PersonalBag = pulled.Bag, SharedBag = state.SharedBag.Remove(key) });
    }

    internal (int Cost, PredictorState State) PriceMerchantRelic(PredictorState state, ModelKey key)
    {
        var option = Context.Catalog!.ShopRelics.Single(r => r.Key == key);
        var rng = state.Streams.Single(s => s.Stream == PredictorStream.Shops).Restore();
        int cost = MerchantRelicPrice.Calculate(option.MerchantCost, MerchantRelicPrice.Roll(rng));
        return (cost, state.WithRng(PredictorStream.Shops, rng));
    }

    private (int Cost, PredictorState State) PricePotion(PredictorState state, ModelKey key)
    {
        var option = Context.PotionPool.First(p => p.Key == key);
        var rarity = option.Rarity switch
        {
            PredictorPotionRarity.Rare => EffectPotionRarity.Rare,
            PredictorPotionRarity.Uncommon => EffectPotionRarity.Uncommon,
            _ => EffectPotionRarity.Common
        };
        var rng = state.Streams.Single(s => s.Stream == PredictorStream.Shops).Restore();
        int cost = NormalMerchantPotionProjector.Price(rarity, rng);
        return (cost, state.WithRng(PredictorStream.Shops, rng));
    }

    private bool ShopGainsBlock(PredictorCard card) =>
        PredictorObtainSources.GainsBlockForFresnel(Context, card);
}
