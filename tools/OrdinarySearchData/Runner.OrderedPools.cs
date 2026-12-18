using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Authority.Runtime;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Infrastructure.Snapshots;

public partial class Runner
{
    // The reference is the clean game's public sequences. Do not derive expected
    // gameplay pools from the same serialized template that the product reads.
    private static string VerifyOrderedPools(OrdinarySearchData data, OrdinarySearchData.Header native)
    {
        var raw = ModelDb.AllCardPools.ToDictionary(Id, pool => pool.AllCards.Select(Id).ToArray(), StringComparer.Ordinal);
        var membership = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (pool, members) in raw)
        {
            int ordinal = 0;
            foreach (var key in members)
            {
                if (!membership.TryGetValue(key, out var slots)) membership.Add(key, slots = []);
                slots.Add($"pool={pool};ordinal={ordinal++:D8}");
            }
        }
        var cards = data.RuntimeAuthority.SemanticUniverse.Single(d => d.Domain == RuntimeAuthorityDomains.Cards);
        foreach (var item in cards.Items)
        {
            var encoded = item.Fields.Single(field => field.StartsWith("orderedPools=", StringComparison.Ordinal));
            if (!membership.Remove(item.StableIdentity, out var slots)) slots = [];
            CheckOrder(item.StableIdentity + "/raw", slots.Order(StringComparer.Ordinal),
                encoded["orderedPools=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries));
        }
        if (membership.Count != 0) throw new InvalidDataException("Missing raw card " + membership.Keys.First());

        var roles = ModelDb.AllCharacters.ToDictionary(c => new ModelKey(c.Id.Category, c.Id.Entry));
        var derived = new Dictionary<string, string[]>(StringComparer.Ordinal);
        int seats = 0;
        foreach (bool party in new[] { false, true })
        {
            var constraint = party ? CardMultiplayerConstraint.MultiplayerOnly : CardMultiplayerConstraint.SingleplayerOnly;
            var byRole = roles.ToDictionary(p => p.Key, p => p.Value.CardPool.GetUnlockedCards(UnlockState.all, constraint).ToArray());
            var colorless = ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(UnlockState.all, constraint).Select(Id).ToArray();
            derived.Add(party ? "party/colorless" : "solo/colorless", colorless);
            foreach (var (role, source) in byRole)
            {
                string label = OrdinarySearchData.VariantFile(role, party);
                string[] character = source.Select(Id).ToArray();
                string[] basics = source.Where(c => c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare)
                    .Select(Id).ToArray();
                derived.Add(label + "/character", character);
                derived.Add(label + "/basic", basics);
                foreach (bool authored in new[] { false, true })
                    foreach (var target in data.InitialBasicTargets(role, party ? 2 : 1, 2, authored))
                        CheckOrder($"{label}/basic/{authored}/{target.InstanceId}", basics,
                            target.OrderedSourceCandidates?.Select(c => c.CardKey.Serialized));

                // Read every native seat, including variants whose only effect change is a new fingerprint.
                for (int n = party ? 2 : 1; n <= (party ? SeedPredictionInputLimits.MaximumPlayers : 1); n++)
                for (int a = 0; a <= SeedPredictionInputLimits.MaximumAscension; a++)
                {
                    var players = party ? data.Party(Enumerable.Repeat(role, n).ToArray(), a).Players : [data.Solo(role, a)];
                    foreach (var seat in players)
                    {
                        string path = $"{label}/{n}/{seat.PlayerSlotIndex}/A{a}";
                        var unlock = seat.SupportEvidence.Unlock;
                        if (unlock.Source != RequestFactSource.ExplicitRequest || !unlock.Complete ||
                            unlock.NumberOfRuns != native.Runs ||
                            !unlock.RevealedEpochs.ToHashSet().SetEquals(native.Epochs) ||
                            !unlock.SeenEncounters.ToHashSet().SetEquals(native.Seen))
                            throw new InvalidDataException("Ordinary seat differs from full unlocks: " + path);
                        var effects = seat.EffectAuthority ?? throw new InvalidDataException("Missing effects: " + path);
                        CheckCards(path + "/reward", character, effects.CharacterRewardPool);
                        CheckCards(path + "/transform", character, effects.TransformPool);
                        CheckCards(path + "/colorless", colorless, effects.ColorlessRewardPool);
                        CheckCards(path + "/merchant", colorless, effects.MerchantColorlessOrderedPool);
                        CheckOrder(path + "/other", roles.Keys.Where(k => k != role).Select(k => k.Serialized).Order(StringComparer.Ordinal),
                            effects.OtherCharacterPools?.Select(p => p.CharacterKey.Serialized));
                        foreach (var other in effects.OtherCharacterPools!)
                            CheckCards(path + "/" + other.CharacterKey, byRole[other.CharacterKey].Select(Id), other.Cards);
                        seats++;
                    }
                }
                Console.WriteLine($"OrderedCards {label} reward={character.Length} basic={basics.Length} colorless={colorless.Length}");
            }
        }
        Console.WriteLine($"OrderedCardPools version={data.RuntimeAuthority.GameVersion} raw={raw.Count} cards={cards.Count} seats={seats}");
        var report = new { data.GameAssemblySha256, data.RuntimeAuthority.GameVersion,
            data.RuntimeAuthority.Fingerprint.OverallSemanticHash, FullUnlockSeats = seats, Raw = raw, Derived = derived };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string Id(AbstractModel model) => new ModelKey(model.Id.Category, model.Id.Entry).Serialized;

    private static void CheckCards(string label, IEnumerable<string> expected, IReadOnlyList<NeowEffectCardSnapshot>? cards)
    {
        CheckOrder(label, expected, cards?.Select(c => c.CardKey.Serialized));
        for (int i = 0; i < cards!.Count; i++)
            if (cards[i].PoolOrder != i)
                throw new InvalidDataException($"{label} index={i} PoolOrder={cards[i].PoolOrder}");
    }

    private static void CheckOrder(string label, IEnumerable<string> expected, IEnumerable<string>? actual)
    {
        if (actual is null) throw new InvalidDataException("Missing ordered pool: " + label);
        using var left = expected.GetEnumerator();
        using var right = actual.GetEnumerator();
        for (int index = 0; ; index++)
        {
            bool hasLeft = left.MoveNext(), hasRight = right.MoveNext();
            if (!hasLeft && !hasRight) return;
            if (!hasLeft || !hasRight || left.Current != right.Current)
                throw new InvalidDataException($"{label} index={index} native={(hasLeft ? left.Current : "<end>")} package={(hasRight ? right.Current : "<end>")}");
        }
    }
}
