using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed record RewardSearchGoal(SearchQuery Query, int Count, RecordedRewardOpening? Witness)
{
    internal static RewardSearchGoal? From(SearchQuery source, RecordedRewardOpening? witness)
    {
        // An archived editor can contain untouched six-slot pickers. Retain
        // only authored rows, with their original gaps and order modes.
        var query = SearchQuery.Empty with
        {
            OpeningRoute = source.OpeningRoute,
            OpeningRouteRelicRequirement = source.OpeningRouteRelicRequirement,
            CombatCardRewards = source.CombatCardRewards is { IsEmpty: false } cards ? cards : null,
            CombatPotionRewards = source.CombatPotionRewards is { IsEmpty: false } pots ? pots : null,
            CombatRelicRewards = source.CombatRelicRewards is { } relics && relics.Slots.Take(relics.Count).Any(k => k.HasValue)
                ? relics : null,
            CombatCardExclusion = source.CombatCardExclusion is { IsEmpty: false } collection ? collection : null,
            LegacyCombatRewardConstraints = source.LegacyCombatRewardConstraints.Where(c => !c.IsEmpty).ToArray()
        };
        int count = CustomCombatSearch.BattleCount(query);
        return count > 0 ? new(query, Math.Min(6, count), witness) : null;
    }
}

internal sealed partial class AnalysisPage
{
    private string RewardOpeningReminder(RewardSearchGoal source)
    {
        string Relic(ModelKey key) => _contentNames!.Resolve(key, GameContentKind.Relic);
        if (source.Witness is { } proof)
        {
            // Compare actual selected identities in pickup order. A recorded
            // Bones pair in reverse order is a different opening.
            var routeNow = FindOpeningRoute(_preferredOpeningRouteId, _preferredOpeningChoiceSlotIndex);
            if (_searchGoals.Verdict == SearchDisposition.Match && routeNow?.RootRelicKey == proof.Relic &&
                (proof.Relic != BaseGameModelKeys.Relics.NeowsBones ||
                    routeNow.AcquisitionOrder.SequenceEqual(proof.Pickups))) return "";
            var order = new List<string> { Relic(proof.Relic) };
            if (proof.Relic == BaseGameModelKeys.Relics.NeowsBones)
                order.AddRange(proof.Pickups.Select(Relic));
            return "  " + _uiText!.Format("predictor.reward_search.original", string.Join(" → ", order));
        }
        if (source.Query.OpeningRoute is not { IsValid: true } route)
            return !HasCustomCombatRewards && _searchGoals.Verdict == SearchDisposition.Match
                ? "  " + Text("predictor.reward_search.missing_opening") : "";
        string label = Relic(route.RouteRelicKey);
        if (source.Query.OpeningRouteRelicRequirement is { IsEmpty: false } req)
            label += " · " + string.Join(req.OrderMode == BonesRouteOrderMode.ExactOrder ? " → " : " + ",
                req.RequiredRelicKeys.Select(Relic));
        return "  " + _uiText!.Format("predictor.reward_search.requested", label);
    }

    // Compare the visible opening only. Each note describes a local predicate,
    // not the overall verdict or the opening saved with the original result.
    private bool ShowRewardGoals(IReadOnlyList<DisplayedRewardRow> list, RewardSearchGoal source, bool custom)
    {
        var route = custom ? null : LastFacts!.CombatRewards?.Routes.FirstOrDefault(r => r.RouteGroupId == _preferredRewardRouteGroupId);
        if (!custom && route is null) return false;
        var offers = custom ? _customBattles.Select(b => b.Offer()).ToArray() : [];
        var window = custom ? new CombatRewardWindow(offers) : CombatRewardWindow.From(route!);
        var notes = new Dictionary<int, List<string>>();
        var query = source.Query;
        if (query.CombatCardRewards is { } cards)
            Sequence(cards.Count, cards.OrderMode, cards.Slots, static k => k.HasValue,
                k => Name(k!.Value, GameContentKind.Card), (k, b) => b.Card(k!.Value), window.Cards(cards), k => k);
        if (query.CombatPotionRewards is { } potions)
            Sequence(potions.Count, potions.OrderMode, potions.Slots, static p => !p.IsNeutral,
                p => p.PotionKey is { } potion ? Name(potion, GameContentKind.Potion) : Drop(p.Requirement == CombatPotionSlotRequirement.DropAny),
                (p, b) => b.Potion(p), window.Potions(potions));
        if (query.CombatRelicRewards is { } relics)
            Sequence(relics.Count, relics.OrderMode, relics.Slots, static k => k.HasValue,
                k => Name(k!.Value, GameContentKind.Relic), (k, b) => b.Relic(k!.Value), window.Relics(relics));

        foreach (var row in query.LegacyCombatRewardConstraints)
        {
            var conditions = new List<string>();
            Set(row.Cards, GameContentKind.Card);
            Set(row.Potions, GameContentKind.Potion);
            if (row.PotionRequirement != NormalCombatPotionRequirement.Any)
                conditions.Add(Drop(row.PotionRequirement == NormalCombatPotionRequirement.MustDrop));
            if (row.MinimumGold is { } low) conditions.Add(_uiText!.Format(Ui1TextKey.AnalysisCombatRewardGoldShort, "≥ " + low));
            if (row.MaximumGold is { } high) conditions.Add(_uiText!.Format(Ui1TextKey.AnalysisCombatRewardGoldShort, "≤ " + high));
            var status = window.Legacy(row, out int ordinal);
            string goal = string.Join(" + ", conditions);
            if (row.BattleOrdinal == 0)
                Add(3, Text("predictor.reward_search.same") + " · " + goal + " → " +
                    (status == SearchDisposition.Match ? Battle(ordinal) : Status(status)));
            else Add(row.BattleOrdinal, goal + " → " + Status(status));

            void Set(ModelKeySetFilter set, GameContentKind kind)
            {
                if (set.Any.Count > 0) conditions.Add(string.Join(" / ", set.Any.Select(k => Name(k, kind))));
                conditions.AddRange(set.All.Select(k => Name(k, kind)));
                conditions.AddRange(set.Ban.Select(k => _uiText!.Format("predictor.reward_search.exclude", Name(k, kind))));
            }
        }

        string? members = null;
        if (query.CombatCardExclusion is { } collection)
        {
            string? decisive = null;
            void Seen(ModelKey key, int ordinal) => decisive = Battle(ordinal) + " " + Name(key, GameContentKind.Card) + Position(key, ordinal);
            var identities = LastRequest!.Authority.AvailableCardIdentities;
            var result = custom ? CombatCardExclusionMatcher.EvaluateGenerated(collection, offers.Select(b => b.Cards!),
                identities, OpeningConfiguration!.Has("VINTAGE"), Seen) :
                CombatCardExclusionMatcher.Evaluate(collection, route!, identities, Seen);
            string rule = Text(collection.Mode switch
            {
                CombatCardCollectionMode.Whitelist => "query.combat.collection.whitelist",
                CombatCardCollectionMode.AnyOffered => "query.combat.collection.any_offered",
                _ => "query.combat.collection.blacklist"
            });
            var names = string.Join(" / ", collection.CardKeys.Select(k => Name(k, GameContentKind.Card)));
            if (collection.CardKeys.Count <= 3) rule += " · " + names;
            else members = names;
            Add(collection.BattleCount, _uiText!.Format("predictor.reward_search.range", collection.BattleCount) +
                " · " + rule + " → " + Status(result.Disposition) + (decisive is null ? "" : " · " + decisive));
        }

        foreach (var (ordinal, lines) in notes)
        {
            var parent = list[ordinal - 1].Notes;
            var note = WNote(Text("predictor.reward_search.goal") + " · " + string.Join("　", lines));
            note.Name = $"Battle{ordinal}Goals";
            parent.AddChild(note);
            if (members is null || ordinal != query.CombatCardExclusion?.BattleCount) continue;
            var toggle = WAction("predictor.reward_search.members");
            toggle.Name = "RewardCollectionToggle";
            toggle.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            var names = WNote(members);
            names.Name = "RewardCollectionNames";
            names.Hide();
            parent.AddChild(toggle);
            parent.AddChild(names);
            toggle.Pressed += () => names.Visible = !names.Visible;
        }
        return true;

        void Add(int ordinal, string line)
        {
            if (ordinal < 1 || ordinal > list.Count) return;
            if (!notes.TryGetValue(ordinal, out var rows)) notes.Add(ordinal, rows = []);
            rows.Add(line);
        }

        string Name(ModelKey key, GameContentKind kind) => _contentNames!.Resolve(key, kind);
        string Drop(bool drops) => Text(drops ? "predictor.reward_search.drop" : "predictor.reward_search.no_drop");
        string Battle(int ordinal) => _uiText!.Format(Ui1TextKey.AnalysisCombatRewardBattleShort, ordinal);
        string Status(SearchDisposition result) => Text(result switch
        {
            SearchDisposition.Match => "predictor.reward_search.met",
            SearchDisposition.NoMatch => "predictor.reward_search.miss",
            _ => "predictor.reward_search.pending"
        });

        void Sequence<T>(int count, CombatRewardSequenceOrderMode mode, IReadOnlyList<T> slots,
            Func<T, bool> active, Func<T, string> name, Func<T, CombatRewardOffer, SearchDisposition> test,
            CombatRewardAssignment result, Func<T, ModelKey?>? card = null)
        {
            bool ordered = mode == CombatRewardSequenceOrderMode.Ordered;
            var targets = new List<string>();
            for (int i = 0; i < Math.Min(count, slots.Count); i++)
            {
                var slot = slots[i];
                if (!active(slot)) continue;
                string title = name(slot);
                if (ordered)
                {
                    var status = test(slot, window[i + 1]);
                    string detail = status == SearchDisposition.Match && card?.Invoke(slot) is { } key ? Position(key, i + 1) : "";
                    Add(i + 1, title + " → " + (detail.Length > 0 ? detail.Trim() : Status(status)));
                }
                else if (result.Disposition == SearchDisposition.Match)
                {
                    int at = result.Battles[targets.Count];
                    targets.Add(title + " → " + Battle(at) + (card?.Invoke(slot) is { } target ? Position(target, at) : ""));
                }
                else targets.Add(title);
            }
            if (!ordered) Add(count, _uiText!.Format("predictor.reward_search.distinct", count) + " · " +
                string.Join(" + ", targets) + (result.Disposition == SearchDisposition.Match ? "" : " → " + Status(result.Disposition)));
        }

        string Position(ModelKey key, int ordinal)
        {
            // The rendering pass preserves group boundaries, tutorial fixed
            // offers and unknown neighbours in the actual order on screen.
            if (list[ordinal - 1].Groups is not { } all) return "";
            for (int i = 0; i < all.Count; i++)
            {
                int index = Array.IndexOf(all[i], key);
                if (index >= 0) return " " + (all.Count == 1 ? _uiText!.Format("predictor.reward_search.card", index + 1)
                    : _uiText!.Format("predictor.reward_search.group", i + 1, index + 1));
            }
            return "";
        }
    }
}
