using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction.Maps;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Ui.Theme;
using static RolltheSpire2.Ui.InRunMap.InRunMapCardComparison;

namespace RolltheSpire2.Ui.InRunMap;

internal sealed partial class InRunMapPredictionPanel
{
    private string PickText(string key, params object[] args) => _text.Format("predictor.map.pick." + key, args);

    private void AddCardLocations(MapPosition point, Floor floor, HashSet<ModelKey> tracked)
    {
        if (_cardLocations == null) return;
        foreach (var group in floor.Matching(tracked))
            foreach (var line in OfferLines(floor.Number, group, floor.NumberRewards))
            {
                _cardLocations.GetPopup().AddItem(line);
                // Several rows can navigate to one floor. The button counts
                // distinct locations, not the number of rows or offers.
                _cardPoints.Add(point);
            }
    }

    private IEnumerable<string> OfferLines(int floor, Offer group, bool numbered = false, ChoiceSide? side = null)
    {
        string owner = side switch
        {
            ChoiceSide.Pinned or ChoiceSide.NowSeparate => PickText("pinned"),
            ChoiceSide.Current or ChoiceSide.NowTogether => PickText("current"),
            ChoiceSide.Both => PickText("both"),
            _ => ""
        };
        string rule = side switch
        {
            ChoiceSide.NowTogether => PickText("together"),
            ChoiceSide.NowSeparate => PickText("separate"),
            _ when group.PickOne && group.Cards.Length > 1 => PickText("one"),
            _ when group.Kind == OfferKind.Stock => PickText("shop"),
            _ when side == ChoiceSide.Both && group.Kind == OfferKind.Reward && !numbered => PickText("individual"),
            _ when group.Kind == OfferKind.Bundle => PickText("bundle", group.Index),
            _ when group.Kind == OfferKind.Multiple && group.Cards.Length > 1 && group.Limit > 1 =>
                group.Limit < group.Cards.Length ? PickText("limit", group.Limit) : PickText("many"),
            _ => ""
        };
        string heading = owner.Length == 0 ? "" : owner + "  ";
        heading += _text.Format("predictor.map.card_location", floor, "");
        if (numbered && group.Kind == OfferKind.Reward) heading += PickText("reward", group.Index) + "  ";
        if (group.Rerolled) heading += PickText("rerolled") + "  ";
        if (group.Sacrificed) heading += PickText("sacrificed") + "  ";
        if (rule.Length != 0) heading += rule + "  ";

        // Repeat the same heading if a wide group needs a second selectable
        // line. This keeps the complete names legible in a narrow map.
        string line = heading;
        foreach (var copies in group.Cards.GroupBy(card => card))
        {
            string name = OverviewName(new(copies.Key.Key, GameContentKind.Card, copies.Key.Level));
            if (copies.Count() > 1) name += " ×" + copies.Count();
            string joined = line == heading ? line + name : line + (group.PickOne ? " / " : " · ") + name;
            if (line != heading && MainPanelTheme.Regular.GetStringSize(joined, fontSize: NavigationFontSize).X > 720)
            {
                yield return line;
                line = heading + PickText("continued") + " " + name;
            }
            else line = joined;
        }
        if (line != heading) yield return line;
    }
}
