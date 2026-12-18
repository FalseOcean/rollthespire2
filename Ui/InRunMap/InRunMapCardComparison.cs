using System.Collections.Immutable;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;

namespace RolltheSpire2.Ui.InRunMap;

// A card occurrence is an offer (including stock), not a purchase or a deck
// copy. Keep multiplicity here, before the map collapses identical icons.
internal static class InRunMapCardComparison
{
    internal readonly record struct Card(ModelKey Key, int Level, bool InShop = false)
    {
        internal static Card From(PredictorCard card) => new(card.Key, card.UpgradeLevel);
    }
    internal enum OfferKind { Reward, Optional, Multiple, Bundle, Stock, Granted }
    internal sealed record Offer(OfferKind Kind, ImmutableArray<Card> Cards, int Index = 0,
        int Limit = 0, bool Rerolled = false, bool Sacrificed = false)
    {
        internal bool PickOne => Kind is OfferKind.Reward or OfferKind.Optional || Kind == OfferKind.Multiple && Limit == 1;
    }
    internal sealed record Floor(int Number, int Row, bool Complete, ImmutableArray<Offer> Groups)
    {
        internal bool NumberRewards => Groups.Count(g => g.Kind == OfferKind.Reward) > 1;
        internal IEnumerable<Card> Cards => Groups.SelectMany(g => g.Cards);

        internal IEnumerable<Offer> Matching(HashSet<ModelKey> tracked)
        {
            foreach (var group in Groups)
            {
                var hits = group.Cards.Where(c => tracked.Contains(c.Key)).ToImmutableArray();
                if (!hits.IsEmpty) yield return group with { Cards = hits };
            }
        }
    }
    internal sealed record Line(ImmutableArray<Floor> Floors);
    internal sealed record Hit(int Floor, int Row, Card Card);
    internal sealed record Change(Hit? Before, Hit? After);
    internal sealed record Result(int Before, int After, ImmutableArray<Change> Changes,
        ImmutableArray<int> Compared, ImmutableArray<int> Pending, ImmutableArray<ChoiceRow> Choices)
    {
        internal bool Changed => !Changes.IsEmpty || Choices.Any(row => row.Side != ChoiceSide.Both);
    }
    internal enum ChoiceSide { Both, Pinned, Current, NowTogether, NowSeparate }
    internal sealed record ChoiceRow(int Floor, int Row, Offer Group, ChoiceSide Side, bool Numbered);

    internal static IEnumerable<Card> Offers(PredictorRouteNodeKnowledge node) => Groups(node).SelectMany(g => g.Cards);

    internal static IEnumerable<Offer> Groups(PredictorRouteNodeKnowledge node)
    {
        // One vanilla CardReward owns one selection. Extra rewards (Prayer
        // Wheel, Orrery) are separate, even at the same floor. A reroll
        // replaces the contents of the same reward. Never also enumerate
        // AppliedChoice.ExpectedReward or a preview of an alternative.
        List<Card> receipts = [];
        int ordinal = 0;
        foreach (var reward in node.Rewards)
        {
            bool pick = reward.Kind == PredictorRewardKind.Card;
            if (pick) ordinal++;
            if (!pick && reward.Kind != PredictorRewardKind.SpecialCard && reward.CardOptions.IsEmpty) continue;
            var value = reward.IsKnown ? reward.Value : reward.PartialOfferBinding?.Value;
            // CardOptions proves names even if an enchantment is pending.
            var cards = reward.IsKnown && value is { Kind: PredictorRewardKind.Card or PredictorRewardKind.SpecialCard }
                ? value.Cards.Select(Card.From).ToImmutableArray()
                : reward.CardOptions.Select(option => Card.From(option.Value)).ToImmutableArray();
            if (cards.IsEmpty) continue;
            yield return pick
                ? new(OfferKind.Reward, cards, ordinal, 1, value?.HasRerolled == true, reward.SacrificeCount != null)
                : new(OfferKind.Granted, cards);
            if (node.Event != null && value?.Status == PredictorRewardStatus.Taken)
            {
                int index = reward.AppliedChoice?.CardIndex ?? (cards.Length == 1 ? 0 : -1);
                if (index >= 0 && index < cards.Length) receipts.Add(cards[index]);
            }
        }
        if (node.Shop is { } shop)
        {
            var stock = shop.Offers.Where(o => o.IsKnown && o.Value?.Card != null)
                .Select(o => Card.From(o.Value!.Card!) with { InShop = true }).ToImmutableArray();
            if (!stock.IsEmpty) yield return new(OfferKind.Stock, stock);
        }
        // A picked event reward or Ancient bundle can also occur among
        // acquisitions. Discount one receipt per selected offer, never all
        // equal cards, and keep any independent copies.
        if (node.Event is { AuthoredActionsNotApplied: false, AppliedResult: { } applied })
        {
            var gained = applied.GeneratedCards.Where(c => c.IsKnown).Select(c => Card.From(c.Value))
                .Where(c => !receipts.Remove(c)).ToImmutableArray();
            if (!gained.IsEmpty) yield return new(OfferKind.Granted, gained);
        }
        if (node.Ancient is not { } ancient) yield break;
        if (ancient.OptionalCards is { } optional)
            foreach (int i in optional.SelectedIndices)
                if (i >= 0 && i < optional.Choice.Cards.Length) receipts.Add(Card.From(optional.Choice.Cards[i]));
        if (ancient.BundleChoice is { SelectedBundle: int selected } bundles &&
            selected >= 0 && selected < bundles.Choice.Bundles.Length)
            receipts.AddRange(bundles.Choice.Bundles[selected].Select(Card.From));
        var added = (ancient.Outcome?.AddedCards ?? []).Select(Card.From).Where(c => !receipts.Remove(c)).ToImmutableArray();
        if (!added.IsEmpty) yield return new(OfferKind.Granted, added);
        if (ancient.OptionalCards?.Choice is { Cards.IsEmpty: false } choice)
        {
            var kind = choice.Phase == PredictorPhase.ObtainChooseCard ? OfferKind.Optional : OfferKind.Multiple;
            yield return new(kind, choice.Cards.Select(Card.From).ToImmutableArray(), Limit: kind == OfferKind.Optional ? 1 : choice.MaximumCards);
        }
        if (ancient.BundleChoice is { } boxes)
            for (int i = 0; i < boxes.Choice.Bundles.Length; i++)
                yield return new(OfferKind.Bundle, boxes.Choice.Bundles[i].Select(Card.From).ToImmutableArray(), i + 1);
    }

    internal static bool Complete(PredictorRouteNodeKnowledge node)
    {
        if (node.Rewards.Any(r => r.Kind is PredictorRewardKind.Card or PredictorRewardKind.SpecialCard &&
                !r.IsKnown && (r.UnknownMultiplicity || r.CardOptions.IsEmpty) || r.Kind == PredictorRewardKind.Opaque) ||
            node.Shop?.Offers.Any(o => o.Kind is PredictorShopEntryKind.CharacterCard or PredictorShopEntryKind.ColorlessCard &&
                !o.IsKnown) == true ||
            node.Event is { AuthoredActionsNotApplied: true } ||
            node.Event?.AppliedResult?.GeneratedCards.Any(c => !c.IsKnown) == true ||
            node.Ancient?.OptionalCards?.Choice.PendingCauses.IsEmpty == false ||
            node.Ancient?.BundleChoice?.Choice.PendingCauses.IsEmpty == false) return false;
        // A stopped branch can still have definite, visible offers. Do not
        // interpret its missing branch effects as a known empty card list.
        if (node.Advanced) return true;
        return node.Room switch
        {
            PredictorRoomKind.Event or PredictorRoomKind.Opening or PredictorRoomKind.Ancient => false,
            PredictorRoomKind.Elite or PredictorRoomKind.Monster or PredictorRoomKind.Boss => !node.Rewards.IsEmpty,
            PredictorRoomKind.Shop => node.Shop is { Offers.IsEmpty: false },
            _ => true
        };
    }

    internal static Result Compare(Line before, Line after, HashSet<ModelKey> tracked)
    {
        var old = before.Floors.ToDictionary(f => f.Number);
        var current = after.Floors.ToDictionary(f => f.Number);
        var all = old.Keys.Union(current.Keys).Order().ToArray();
        var compared = all.Where(n => old.GetValueOrDefault(n)?.Complete == true &&
            current.GetValueOrDefault(n)?.Complete == true).ToImmutableArray();
        ChoiceRow[] Choices(Dictionary<int, Floor> line, ChoiceSide side) => compared.SelectMany(n =>
        {
            var floor = line[n];
            var matches = floor.Matching(tracked).ToArray();
            bool numbered = matches.Count(g => g.Kind == OfferKind.Reward) > 1;
            return matches.Select(g => new ChoiceRow(n, floor.Row, g, side, numbered));
        }).ToArray();
        var original = Choices(old, ChoiceSide.Pinned);
        var edited = Choices(current, ChoiceSide.Current);
        static List<Hit> Hits(ChoiceRow[] groups) => groups.SelectMany(g =>
            g.Group.Cards.Select(c => new Hit(g.Floor, g.Row, c))).ToList();
        var left = Hits(original);
        var right = Hits(edited);
        int leftCount = left.Count, rightCount = right.Count;
        List<Change> changes = [];
        // Preserve exact matches first. A surviving second copy must not
        // move just because the first copy disappeared. Then match changes
        // in upgrade or stock on the same floor, then remaining copies in floor order.
        void Pair(Func<Hit, Hit, bool> match, bool unchanged = false)
        {
            foreach (var prior in left.ToArray())
            {
                int index = right.FindIndex(hit => prior.Card.Key == hit.Card.Key && match(prior, hit));
                if (index < 0) continue;
                if (!unchanged) changes.Add(new(prior, right[index]));
                right.RemoveAt(index);
                left.Remove(prior);
            }
        }
        Pair((a, b) => a.Floor == b.Floor && a.Card == b.Card, unchanged: true);
        Pair((a, b) => a.Floor == b.Floor);
        Pair((_, _) => true);
        changes.AddRange(left.Select(hit => new Change(hit, null)));
        changes.AddRange(right.Select(hit => new Change(null, hit)));
        return new(leftCount, rightCount, changes.OrderBy(change => (change.After ?? change.Before!).Floor).ToImmutableArray(),
            compared, all.Except(compared).ToImmutableArray(), CompareChoices(original, edited));
    }

    private static ImmutableArray<ChoiceRow> CompareChoices(ChoiceRow[] original, ChoiceRow[] edited)
    {
        // Group numbers and order can change when an unrelated reward is
        // inserted. Match the actual multiset of tracked identities instead.
        static bool Relevant(ChoiceRow row) => row.Group.Kind == OfferKind.Bundle ||
            row.Numbered && row.Group.Kind == OfferKind.Reward ||
            row.Group.Cards.Length > 1 && (row.Group.PickOne || row.Group.Kind == OfferKind.Multiple);
        static bool Same(ChoiceRow a, ChoiceRow b) => a.Floor == b.Floor && a.Group.Kind == b.Group.Kind &&
            (a.Group.Kind != OfferKind.Bundle || a.Group.Index == b.Group.Index) &&
            a.Group.Cards.Length == b.Group.Cards.Length &&
            Math.Min(a.Group.Limit, a.Group.Cards.Length) == Math.Min(b.Group.Limit, b.Group.Cards.Length) &&
            a.Group.Cards.GroupBy(c => c).All(g => g.Count() == b.Group.Cards.Count(c => c == g.Key));

        // "Separate" requires a unique distribution across different pickers.
        // Extra sightings, shops and bundles must not imply two pickups.
        static bool Separate(Offer group, ChoiceRow[] own, ChoiceRow[] other)
        {
            if (!group.PickOne) return false;
            var keys = group.Cards.Select(c => c.Key).ToHashSet();
            if (own.SelectMany(row => row.Group.Cards).Count(c => keys.Contains(c.Key)) != group.Cards.Length) return false;
            var matches = other.Where(row => row.Group.Cards.Any(c => keys.Contains(c.Key))).ToArray();
            return matches.Length == group.Cards.Length &&
                matches.All(row => row.Group.PickOne && row.Group.Cards.Count(c => keys.Contains(c.Key)) == 1) &&
                group.Cards.GroupBy(c => c.Key).All(g => g.Count() == matches.Count(row => row.Group.Cards.Any(c => c.Key == g.Key)));
        }

        var rest = edited.Where(Relevant).ToList();
        var result = ImmutableArray.CreateBuilder<ChoiceRow>();
        foreach (var prior in original.Where(Relevant))
        {
            int index = rest.FindIndex(now => Same(prior, now));
            if (index < 0)
                result.Add(Separate(prior.Group, original, edited) ? prior with { Side = ChoiceSide.NowSeparate } : prior);
            else
            {
                var current = rest[index];
                result.Add(current with
                {
                    Side = ChoiceSide.Both,
                    Numbered = current.Numbered && prior.Numbered && current.Group.Index == prior.Group.Index,
                    Group = current.Group with { Rerolled = current.Group.Rerolled && prior.Group.Rerolled,
                        Sacrificed = current.Group.Sacrificed && prior.Group.Sacrificed }
                });
                rest.RemoveAt(index);
            }
        }
        foreach (var now in rest)
            result.Add(Separate(now.Group, edited, original) ? now with { Side = ChoiceSide.NowTogether } : now);
        return result.OrderBy(row => row.Side == ChoiceSide.Both).ThenBy(row => row.Floor).ToImmutableArray();
    }
}
