using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Merchant;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Search.Semantics;

/// <summary>Any of three initial bottles in the inclusive normal-shop window. All rows must hold.</summary>
public sealed record MerchantPotionCondition(int FirstMerchant, int LastMerchant, ModelKey TargetPotionKey)
{
    internal const string Domain = "MerchantPotion";
}

internal static class MerchantPotionQueryEvaluator
{
    internal static string StockFingerprint(RuntimeContextAuthoritySnapshot authority) =>
        NormalMerchantPotionProjector.Stock(authority) is { } stock
            ? OrderedPartyAuthority.Hash(string.Join("|", stock.Select(p =>
                p.PotionKey.Serialized + ":" + p.Rarity + ":" + p.MerchantCloneRuleExact)))
            : "unobserved";

    internal static ModelKey? MissingTarget(IReadOnlyList<MerchantPotionCondition> rows, RuntimeContextAuthoritySnapshot authority)
    {
        if (NormalMerchantPotionProjector.Stock(authority) is not { } stock) return null;
        foreach (var row in rows)
            if (!stock.Any(p => p.PotionKey == row.TargetPotionKey &&
                p.Rarity is EffectPotionRarity.Common or EffectPotionRarity.Uncommon or EffectPotionRarity.Rare))
                return row.TargetPotionKey;
        return null;
    }

    internal static SearchQueryEvaluation Evaluate(IReadOnlyList<MerchantPotionCondition> rows, SearchContext context, ulong rootHash)
    {
        var authority = context.Authority;
        if (rows.Count == 0) return SearchQueryEvaluation.Match();
        int count = rows.Max(row => row.LastMerchant);
        var projection = NormalMerchantPotionProjector.Project(rootHash, authority, count,
            CustomWorldRules.HasMerchantCardStock(context.AppliedCustomRun, authority));
        var evidence = new List<SearchMatchEvidence>();
        bool unresolved = false;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            bool found = false;
            for (int ordinal = row.FirstMerchant; ordinal <= Math.Min(row.LastMerchant, projection.Merchants.Count); ordinal++)
            {
                var shop = projection.Merchants[ordinal - 1];
                if (!shop.Slots.Any(s => s.Key == row.TargetPotionKey)) continue;
                evidence.Add(new("MerchantPotion.Offered", row.TargetPotionKey, ProfileId: authority.ProfileId,
                    StreamDomain: "Shops", AuthorityFingerprint: authority.EffectSnapshotFingerprint,
                    Ordinal: ordinal, ConditionId: "merchant-potion-" + i));
                found = true;
                break;
            }
            if (found) continue;
            if (row.LastMerchant <= projection.Merchants.Count) return SearchQueryEvaluation.NoMatch("MerchantPotion.Rejected:" + i);
            unresolved = true;
        }
        if (!unresolved) return SearchQueryEvaluation.Match(evidence);
        return MissingTarget(rows, authority) is { } key
            ? SearchQueryEvaluation.NoMatch("MerchantPotion.Unavailable:" + key)
            : SearchQueryEvaluation.Unknown("MerchantPotion.Incomplete:" + projection.IssueCode);
    }
}
