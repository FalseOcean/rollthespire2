using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.World;
using RolltheSpire2.Core.World.Snapshots;

namespace RolltheSpire2.Core.Merchant;

public sealed record NormalMerchantRelicSlot(RelicSequenceKind Rarity, ModelKey? RelicKey);
public sealed record NormalMerchantRelics(int MerchantOrdinal, NormalMerchantRelicSlot Left, NormalMerchantRelicSlot Middle)
{
    internal NormalMerchantRelicQuotes? Quotes { get; init; }
}
internal sealed record NormalMerchantRelicQuotes(int? Left, int? Middle, ModelKey? RightRelic, int? Right);
public sealed record NormalMerchantRelicProjection(IReadOnlyList<NormalMerchantRelics> Merchants, string IssueCode);

/// <summary>Normal 0.113+ shelves from the selected player's bag and Shops stream.</summary>
public static class NormalMerchantRelicProjector
{
    public const int MerchantCount = Beta111NormalMerchantColorlessSequenceProjector.MerchantCount;
    private static readonly ModelKey Circlet = new("RELIC", "CIRCLET");

    public static NormalMerchantRelicProjection Project(ulong rootHash, RuntimeContextAuthoritySnapshot authority,
        RelicSequencePredictionResult initialSequences, int merchantCount = MerchantCount)
    {
        if (merchantCount is < 1 or > MerchantCount) throw new ArgumentOutOfRangeException(nameof(merchantCount));
        if (!HasInitialSeat(authority)) return new([], "NormalMerchantRelicsSeatUnavailable");
        return ProjectForSeat(rootHash, authority, initialSequences, merchantCount, null);
    }

    // An ordered roster alone cannot bind P2's Shops stream to P2's bag.
    // Check the owner here. RelicSequencePredictor verifies bag completeness.
    internal static bool HasInitialSeat(RuntimeContextAuthoritySnapshot authority) =>
        authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 &&
        (authority.PlayersCount == 1
            ? authority.PlayerSlotIndex == 0 && authority.PredictionGameMode == WorldGameMode.Singleplayer
            : authority.PredictionGameMode == WorldGameMode.Multiplayer &&
              authority.WorldAuthority?.Beta109Generation is { IsMultiplayer: true } generation &&
              generation.PlayerCount == authority.PlayersCount && generation.PersonalPlayerSlot == authority.PlayerSlotIndex &&
              generation.CharacterKey == authority.Character.CharacterKey);

    internal static bool? Eligible(RelicSequenceEntryResult entry, int players, bool? allowsLastingCandy)
        => entry.ShopEligible & StandardOpeningRelicEligibility.AllowsEarly(
            entry.RelicKey, players, allowsLastingCandy, entry.UnmodeledRunEligibility);

    internal static NormalMerchantRelicProjection ProjectForSeat(ulong rootHash, RuntimeContextAuthoritySnapshot authority,
        RelicSequencePredictionResult initialSequences, int merchantCount, Func<ModelKey, int?>? merchantCost)
    {
        if (merchantCount is < 1 or > Beta111NormalMerchantColorlessSequenceProjector.PreviewMerchantCount) throw new ArgumentOutOfRangeException(nameof(merchantCount));
        if (authority.VersionResolution.SemanticProfileId != RngSemanticProfileId.Modern113 ||
            authority.PlayerSlotIndex < 0 || authority.PlayerSlotIndex >= authority.PlayersCount)
            return new([], "NormalMerchantRelicsSeatUnavailable");

        var bags = BuildBags(initialSequences, authority.PlayersCount);
        ulong playerSeed = unchecked(rootHash + (ulong)authority.PlayerSlotIndex);
        var shops = new Xoshiro256StarStar(Beta111Profile.Instance.DeriveNamedStreamSeed(playerSeed, "shops"));
        ModelKey? Pull(RelicSequenceKind kind, int ordinal)
        {
            if (kind != RelicSequenceKind.Shop) return bags?.Pull(kind);
            var fallback = bags?.ConsumeShopSlot();
            return merchantCost is null ? fallback : KnownExclusiveSlot(initialSequences, ordinal) ?? fallback;
        }
        return ProjectShelves(authority, shops, merchantCount, Pull, merchantCost, initialSequences.IssueCode);
    }

    internal static NormalMerchantRelicProjection ProjectShelves(RuntimeContextAuthoritySnapshot authority,
        Xoshiro256StarStar shops, int merchantCount, Func<RelicSequenceKind, int, ModelKey?> pull,
        Func<ModelKey, int?>? merchantCost, string missingBagIssue)
    {
        int calls = Beta111NormalMerchantShopsContinuation.For(true).Total;
        var merchants = new List<NormalMerchantRelics>(merchantCount);
        string issue = string.Empty;
        for (int ordinal = 1; ordinal <= merchantCount; ordinal++)
        {
            // Relic rarities are the first two calls. Later ordinals also
            // require the preceding successful inventory's consumption shape.
            var start = shops.Clone();
            var left = Slot(ordinal);
            var middle = Slot(ordinal);
            // Slot three can draw Common when the Shop-only bucket runs out.
            var right = pull(RelicSequenceKind.Shop, ordinal);
            var merchant = new NormalMerchantRelics(ordinal, left, middle);
            if (merchantCost is not null)
            {
                var prices = shops.Clone();
                int? Quote(ModelKey? key)
                {
                    float roll = MerchantRelicPrice.Roll(prices);
                    return key is { } id && merchantCost(id) is int cost ? MerchantRelicPrice.Calculate(cost, roll) : null;
                }
                merchant = merchant with { Quotes = new(Quote(left.RelicKey), Quote(middle.RelicKey), right, Quote(right)) };
            }
            merchants.Add(merchant);
            if (ordinal < merchantCount && authority.EffectAuthority?.MerchantInitialInventoryShapeExact != true &&
                Beta111NormalMerchantShopsContinuation.CheckPotionStock(authority.EffectAuthority?.MerchantPotionStock, start, ordinal) is { } lost)
            {
                issue = lost;
                break;
            }
            shops.Advance(calls - 2);
        }
        return new(merchants, issue);

        NormalMerchantRelicSlot Slot(int ordinal)
        {
            float roll = shops.NextFloat();
            var rarity = roll < .5f ? RelicSequenceKind.Common :
                roll < .83f ? RelicSequenceKind.Uncommon : RelicSequenceKind.Rare;
            var key = pull(rarity, ordinal);
            if (key is null)
                issue = missingBagIssue.Length > 0 ? missingBagIssue : "NormalMerchantRelicsMissingBagEligibility";
            return new(rarity, key);
        }
    }

    // The exclusive prefix does not depend on the earlier shops' price or
    // potion RNG. When it ends, only a full inventory replay can name a fallback.
    internal static ModelKey? KnownExclusiveSlot(RelicSequencePredictionResult? sequence, int ordinal)
    {
        var entries = sequence?.GetPlayerLane(RelicSequenceKind.Shop)?.FullEntries;
        return ordinal > 0 && entries is not null && entries.Count >= ordinal &&
            entries.Take(ordinal).All(e => e.ShopEligible == true && e.Precision == PredictionPrecision.Exact)
            ? entries[ordinal - 1].RelicKey : null;
    }

    // When an entry's eligibility is unknown, the two bounds consume the most
    // and least available stock. A draw has an identity only when both reach
    // the same physical slot (including all rarity fallbacks).
    private sealed class Bags
    {
        internal readonly Stack<(int Index, ModelKey Key)>[] Possible = NewLanes();
        internal readonly Stack<(int Index, ModelKey Key)>[] Certain = NewLanes();

        private static Stack<(int, ModelKey)>[] NewLanes() => [new(), new(), new()];

        internal readonly bool[] UnknownLane = new bool[3];
        internal int PossibleShopStock;
        internal int CertainShopStock;

        internal ModelKey? ConsumeShopSlot()
        {
            if (PossibleShopStock == 0 && CertainShopStock == 0) return Pull(RelicSequenceKind.Common);
            if (PossibleShopStock > 0) PossibleShopStock--;
            else Pull(Possible, RelicSequenceKind.Common);
            if (CertainShopStock > 0) CertainShopStock--;
            else Pull(Certain, RelicSequenceKind.Common);
            return null;
        }

        internal ModelKey? Pull(RelicSequenceKind rolled)
        {
            var first = Pull(Possible, rolled);
            var last = Pull(Certain, rolled);
            return first == last ? first?.Key : null;
        }

        private (RelicSequenceKind Lane, int Index, ModelKey Key)? Pull(
            Stack<(int Index, ModelKey Key)>[] bags, RelicSequenceKind rolled)
        {
            var lane = rolled;
            while (true)
            {
                if (bags == Possible && UnknownLane[(int)lane]) return null;
                if (bags[(int)lane].TryPop(out var item)) return (lane, item.Index, item.Key);
                if (lane == RelicSequenceKind.Rare) return (lane, -1, Circlet);
                lane = lane + 1;
            }
        }
    }

    private static Bags? BuildBags(RelicSequencePredictionResult sequence, int players)
    {
        if (sequence.Status != SeedDomainEvaluationStatus.Evaluated || sequence.RngSemantics != RngSemanticProfileId.Modern113) return null;
        var stock = sequence.ShopStockCount ?? (Certain: 0, Possible: int.MaxValue);
        var bags = new Bags { CertainShopStock = stock.Certain, PossibleShopStock = stock.Possible };
        foreach (var kind in new[] { RelicSequenceKind.Common, RelicSequenceKind.Uncommon, RelicSequenceKind.Rare })
        {
            var lane = sequence.GetPlayerLane(kind);
            if (lane is null || lane.FullEntries.Count != lane.TotalCount || lane.IssueCode.Length > 0)
            {
                bags.UnknownLane[(int)kind] = true;
                continue;
            }
            foreach (var entry in lane.FullEntries)
            {
                var key = entry.RelicKey;
                bool? allowed = Eligible(entry, players, sequence.EarlyLastingCandyEligible);
                if (allowed != false) bags.Possible[(int)lane.Kind].Push((entry.Position, key));
                if (allowed == true) bags.Certain[(int)lane.Kind].Push((entry.Position, key));
            }
        }
        return bags;
    }
}
