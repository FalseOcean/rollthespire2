using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed record PartyChestPreview(PartyFirstChest Chest, IReadOnlyDictionary<int, ModelKey> Openings,
    ModelKey[] Targets, SearchDisposition? Verdict);

internal sealed partial class AnalysisPage
{
    internal Func<PartyChestPreview>? PartyChest { get; set; }
    private bool HasPartyChest => LastRequest?.PlayersCount > 1 && _liveRunPremises is null && PartyChest is not null;

    internal void OpenPartyChestOverview()
    {
        _wbPage = 3;
        _shopSection = ShopSection.PartyChest;
        _reportScroll.ScrollVertical = _reportScroll.ScrollHorizontal = 0;
    }

    private void RenderPartyChest(Node parent)
    {
        var preview = ObservePreview("PartyFirstChest", () => PartyChest!());
        if (preview is null) { WEmpty(parent); return; }
        string Relic(ModelKey key) => _contentNames!.Resolve(key, GameContentKind.Relic);
        var box = WCard(parent, "");
        box.Name = "PartyFirstChest";
        bool incomplete = preview.Chest.Issue.Length > 0;
        bool hasOffers = preview.Chest.Offers.Length > 0;
        WTitle(box, incomplete && hasOffers ? "predictor.treasure.party.known" : "predictor.treasure.party.row");
        if (preview.Targets.Length > 0)
        {
            var source = WNote(_uiText!.Format(preview.Verdict switch
            {
                SearchDisposition.Match => "predictor.treasure.party.current",
                SearchDisposition.NoMatch => "predictor.treasure.party.rejected",
                _ => "predictor.treasure.party.unverified"
            }, string.Join(" + ", preview.Targets.Select(Relic))));
            source.Name = "PartyChestSearchScope";
            box.AddChild(source);
        }
        if (incomplete && !hasOffers)
        {
            var reason = WNote(Text(preview.Chest.Issue switch
            {
                "PartyTreasure.VintageNeedsPriorRewards" => "query.treasure.party.vintage",
                "PartyTreasure.OpeningUnresolved" => "predictor.treasure.party.opening_unknown",
                "PartyTreasure.FirstRunUnknown" => "predictor.treasure.party.candy_unknown",
                _ => "predictor.treasure.party.bag_unknown"
            }));
            reason.Name = "PartyChestUnavailable";
            box.AddChild(reason);
        }
        else
        {
            // A partial list contains independent witnesses, not empty slots.
            // A target absent from it might still be in the unresolved draws.
            if (!incomplete && preview.Targets.Length > 1)
            {
                var missing = preview.Targets.Except(preview.Chest.Offers).Select(Relic).ToArray();
                var comparison = WNote(missing.Length == 0 ? Text("predictor.treasure.party.all")
                    : _uiText!.Format("predictor.treasure.party.missing", string.Join(" / ", missing)));
                comparison.Name = "PartyChestComparison";
                box.AddChild(comparison);
            }
            var offers = WResponsiveGrid(box, "PartyChestOffers", 216, 4);
            foreach (var key in preview.Chest.Offers)
            {
                var tile = WRelicTile(key, Relic(key), null);
                tile.Name = "PartyChestOffer" + (offers.GetChildCount() + 1);
                offers.AddChild(tile);
            }
            if (!HasCustomCombatRewards)
            {
                var selected = WNote(preview.Openings.Count == 0 ? Text("predictor.treasure.party.no_pickups")
                    : _uiText!.Format("predictor.treasure.party.pickups",
                        string.Join(" / ", preview.Openings.Select(p => $"P{p.Key + 1} · {Relic(p.Value)}"))));
                selected.Name = "PartyChestOpenings";
                box.AddChild(selected);
                if (preview.Openings.Count == 0) box.AddChild(Teaching("hint.analysis.party"));
            }
        }
        box.AddChild(WNote(Text("query.treasure.party.premise")));
        box.AddChild(Teaching("query.treasure.party.usage"));
    }
}
