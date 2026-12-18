using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal enum ShopGoalKind { OrdinaryRelic, ExclusiveRelic, Uncommon, Rare, Potion }

internal sealed record ShopGoal(ShopGoalKind Kind, ModelKey Key, int First, int Last, int Copies = 1)
{
    // Compare just the displayed shelves. An unknown slot can still supply a
    // missing copy, but cannot erase an item that is already visible.
    internal (int[] Found, bool Pending) Compare(Func<ShopGoal, int, bool?> visible)
    {
        if (First < 1 || Last > 5 || First > Last) return ([], true);
        List<int> found = [];
        int unknown = 0;
        for (int i = First; i <= Last; i++)
            switch (visible(this, i))
            {
                case true: found.Add(i); break;
                case null: unknown++; break;
            }
        return (found.ToArray(), found.Count < Copies && found.Count + unknown >= Copies);
    }
}

internal sealed record ShopSearchGoals(SeedSearchEnvironment? Environment, SearchDisposition Verdict, ShopGoal[] Goals)
{

    internal static ShopSearchGoals? From(SearchQuery query, SeedSearchEnvironment? environment, SearchDisposition verdict)
    {
        var goals = new List<ShopGoal>();
        foreach (var r in query.MerchantRelicConditions)
            goals.Add(new(ShopGoalKind.OrdinaryRelic, r.TargetRelicKey, r.FirstMerchant, r.LastMerchant));
        foreach (var p in query.MerchantPotionConditions ?? [])
            goals.Add(new(ShopGoalKind.Potion, p.TargetPotionKey, p.FirstMerchant, p.LastMerchant));
        foreach (var item in query.MerchantColorlessConditions)
            goals.Add(new(Colorless(item.Slot), item.TargetCardKey, item.MerchantOrdinal, item.MerchantOrdinal));
        foreach (var row in query.MerchantColorlessSequenceConditions)
            Sequence(Colorless(row.Slot), row.Slots, row.Count, row.OrderMode);
        foreach (var row in query.RelicShopSequenceConditions)
            Sequence(ShopGoalKind.ExclusiveRelic, row.Slots, row.Count, row.OrderMode);
        return goals.Count == 0 ? null : new(environment, verdict, goals.Distinct().ToArray());

        static ShopGoalKind Colorless(MerchantColorlessSlot slot) =>
            slot == MerchantColorlessSlot.Uncommon ? ShopGoalKind.Uncommon : ShopGoalKind.Rare;
        void Sequence(ShopGoalKind kind, IReadOnlyList<ModelKey?> slots, int count, CombatRewardSequenceOrderMode order)
        {
            if (order == CombatRewardSequenceOrderMode.Ordered)
            {
                for (int i = 0; i < Math.Min(count, slots.Count); i++)
                    if (slots[i] is { } key) goals.Add(new(kind, key, i + 1, i + 1));
            }
            else
                foreach (var group in slots.Take(count).OfType<ModelKey>().GroupBy(k => k))
                    goals.Add(new(kind, group.Key, 1, count, group.Count()));
        }
    }
}

internal sealed partial class AnalysisPage
{
    internal void OpenShopOverview()
    {
        _wbPage = 3;
        _shopSection = ShopSection.Stock;
        _reportScroll.ScrollVertical = _reportScroll.ScrollHorizontal = 0;
    }

    private void ShowShopTargets(Node parent, Func<ShopGoal, int, bool?> visible)
    {
        if (_searchGoals.Shop is not { } source || _liveRunPremises is not null) return;
        var items = source.Goals;
        if (items.Length == 0) return;
        var title = Text(source.Verdict switch
        {
            SearchDisposition.Match => "predictor.shop_search.request",
            SearchDisposition.NoMatch => "predictor.shop_search.rejected",
            _ => "predictor.shop_search.unverified"
        });
        if (source.Environment is { } mode)
            title = Text(mode == SeedSearchEnvironment.Ordinary ? "settings.search_environment.ordinary" :
                "settings.search_environment.compatible") + " · " + title;
        var note = WNote(title + "\n" + string.Join("　", items.Select(Describe)));
        note.Name = "ShopSearchScope";
        parent.AddChild(note);

        string Describe(ShopGoal item)
        {
            string name = _contentNames!.Resolve(item.Key, item.Kind switch
            {
                ShopGoalKind.Potion => GameContentKind.Potion,
                ShopGoalKind.Rare or ShopGoalKind.Uncommon => GameContentKind.Card,
                _ => GameContentKind.Relic
            });
            if (item.Copies > 1) name += " ×" + item.Copies;
            string range = item.First == item.Last ? item.First.ToString() : $"{item.First}–{item.Last}";
            var (found, pending) = item.Compare(visible);
            string projected = found.Length >= item.Copies ? _uiText!.Format("predictor.shop_number", string.Join(", ", found)) :
                Text(pending ? "predictor.shop_search.unknown" : "predictor.shop_search.miss");
            return _uiText!.Format("predictor.shop_number", range) + " " + name + " → " + projected;
        }
    }
}
