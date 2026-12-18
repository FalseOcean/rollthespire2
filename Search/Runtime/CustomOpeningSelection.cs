using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Search.Runtime;

internal sealed record OpeningCardGroup(string Source, PredictorCard[] Cards, int Picks, int Copies);

internal static class CustomOpeningSelection
{
    // Draft, Sealed Deck and Insanity are mutually exclusive in the native lobby.
    // Only one source can have a decision. All other awards are fixed.
    internal static bool TryChoose(IReadOnlyList<OpeningCardGroup> groups, CustomOpeningCardGoal[] goals,
        IReadOnlySet<ModelKey> rares, CancellationToken token, out List<PredictorCard> obtained)
    {
        var fixedAwards = groups.Where(g => g.Picks == 0).ToArray();
        var choices = groups.Where(g => g.Picks > 0).ToArray();
        obtained = [];
        var need = new Dictionary<ModelKey, int>();
        int rareNeed = 0;
        foreach (var goal in goals)
        {
            var observed = goal.CandidatesOnly
                ? groups.Where(g => g.Source == goal.Source).SelectMany(g => g.Cards).ToArray()
                : fixedAwards.Where(g => goal.Source == null || goal.Source == g.Source)
                    .SelectMany(g => g.Cards.SelectMany(c => Enumerable.Repeat(c, g.Copies))).ToArray();
            bool canChoose = !goal.CandidatesOnly && choices.Length > 0 &&
                (goal.Source == null || goal.Source == choices[0].Source);
            foreach (var minimum in goal.Cards)
            {
                int deficit = minimum.Minimum - observed.Count(c => c.Key == minimum.Card);
                if (deficit <= 0) continue;
                if (!canChoose) return false;
                int copies = choices[0].Copies;
                need[minimum.Card] = Math.Max(need.GetValueOrDefault(minimum.Card), 1 + (deficit - 1) / copies);
            }
            if (goal.MinimumRare == 0) continue;
            int rareDeficit = goal.MinimumRare - observed.Count(c => rares.Contains(c.Key));
            if (rareDeficit <= 0) continue;
            if (!canChoose) return false;
            rareNeed = Math.Max(rareNeed, 1 + (rareDeficit - 1) / choices[0].Copies);
        }
        var selected = new List<PredictorCard>();
        bool ok = choices.Length switch
        {
            0 => true,
            1 => ChooseGrid(choices[0], need, rareNeed, rares, selected),
            _ => ChooseRounds(0, rareNeed)
        };

        bool ChooseRounds(int round, int raresLeft)
        {
            token.ThrowIfCancellationRequested();
            // The ordinary search tries the first offered card in each
            // remaining round once all acquisition requirements are met.
            long requiredPicks = need.Values.Sum(x => (long)x);
            if (raresLeft <= 0 && requiredPicks == 0)
            {
                if (Array.Exists(choices, g => g.Cards.Length == 0)) return false;
                for (int i = round; i < choices.Length; i++) selected.Add(choices[i].Cards[0]);
                return true;
            }
            int left = choices.Length - round;
            if (raresLeft > left || requiredPicks > left ||
                need.Any(p => p.Value > 0 && choices.Skip(round).Count(g => g.Cards.Any(c => c.Key == p.Key)) < p.Value)) return false;
            if (round == choices.Length) return true;
            bool spentOrdinary = false, spentRare = false;
            foreach (var card in choices[round].Cards.OrderByDescending(c => need.GetValueOrDefault(c.Key) > 0))
            {
                bool required = need.GetValueOrDefault(card.Key) > 0;
                bool rare = rares.Contains(card.Key);
                if (!required)
                {
                    if (rare ? spentRare : spentOrdinary) continue;
                    if (rare) spentRare = true; else spentOrdinary = true;
                }
                if (required) need[card.Key]--;
                selected.Add(card);
                if (ChooseRounds(round + 1, raresLeft - (rare ? 1 : 0))) return true;
                selected.RemoveAt(selected.Count - 1);
                if (required) need[card.Key]++;
            }
            return false;
        }
        if (!ok) return false;
        // Restore the actual opening-action order for the saved witness and the
        // next room, including a forced choice before Specialized or All Star.
        int pick = 0;
        foreach (var group in groups)
        {
            int count = group.Picks == 0 ? group.Cards.Length : group.Picks;
            for (int i = 0; i < count; i++)
            {
                var card = group.Picks == 0 ? group.Cards[i] : selected[pick++];
                for (int copy = 0; copy < group.Copies; copy++) obtained.Add(card);
            }
        }
        return true;
    }

    private static bool ChooseGrid(OpeningCardGroup group, Dictionary<ModelKey, int> need, int rareNeed,
        IReadOnlySet<ModelKey> rares, List<PredictorCard> selected)
    {
        var remaining = new List<PredictorCard>();
        foreach (var card in group.Cards)
        {
            if (need.GetValueOrDefault(card.Key) == 0) remaining.Add(card);
            else
            {
                selected.Add(card);
                need[card.Key]--;
            }
        }
        if (need.Values.Any(n => n > 0) || selected.Count > group.Picks) return false;
        selected.AddRange(remaining.OrderByDescending(c => rares.Contains(c.Key)).Take(group.Picks - selected.Count));
        return selected.Count == group.Picks && selected.Count(c => rares.Contains(c.Key)) >= rareNeed;
    }
}
