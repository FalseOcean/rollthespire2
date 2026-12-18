using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Search.Editors;

namespace RolltheSpire2.Ui.Pages.Search;

internal sealed partial class QueryWorkbenchFrame
{
    // One probability can cover multiple editors. Never infer a destination from localized text.
    private sealed record ConditionLine(string Text, string Domain, int? Seat, bool Chest = false,
        ResearchPage? Research = null, string[]? Sources = null, int Act = 0);

    private string Destination(ConditionLine line)
    {
        if (line.Sources is null) return line.Domain;
        string[] owners = line.Sources.Select(id => CurrentTransformations.IsTakenOver(line.Seat ?? 0, id)
            ? "transform" : id.Split('.')[0] switch { "A" => "ancient", "N" => "neow", "E" => "events", _ => "" })
            .Distinct().ToArray();
        return owners.Length == 1 ? owners[0] : "";
    }

    private bool CanLocate(ConditionLine line) =>
        (line.Seat is null || _multiplayer && line.Seat < _playerCount) &&
        (line.Research.HasValue ? _persistence.Preferences.ShowDeadSeedResearch : _domainButtons.ContainsKey(Destination(line)));

    private void LocateCondition(ConditionLine line)
    {
        if (_showResults || !CanChangeConditions || !CanLocate(line)) return;
        string domain = Destination(line);
        if (line.Research is null && (!_domainButtons.TryGetValue(domain, out var button) ||
            button.Disabled || !button.IsVisibleInTree())) return;
        if (line.Seat is int seat && seat != _seat)
        {
            _seat = seat;
            Refresh(_language, _text);
        }
        if (line.Research is { } page) _researchPage = page;
        SelectDomain(domain);
        if (domain == "ancient") _ancientEditor.RevealAct(line.Act);
        if (domain == "relics") _relicEditor.ShowTreasurePage(line.Chest);
    }

    private ConditionLine[] ConditionLines(string family, SearchQuery query, SearchConditionSummary.ConditionText format,
        IGameContentNameResolver names, string detail)
    {
        var lines = new List<ConditionLine>();
        string Act(int act) => _text.Format("query.ancient.act", act) + " · ";
        void Add(string domain, string value, int? seat = null, bool chest = false, ResearchPage? research = null,
            string[]? sources = null, int act = 0)
        {
            if (!string.IsNullOrWhiteSpace(value))
                lines.Add(new(seat is null ? value : $"P{seat + 1} · {value}", domain, seat, chest, research, sources, act));
        }
        if (family == "W")
        {
            foreach (var value in format.BossLines(query with { EncounterQueues = [] })) Add("boss", value);
            foreach (var c in query.EncounterQueues)
                if (c.IsTrain) Add("boss", Act(c.Act) + format.FormatEncounterCondition(c));
                else Add(ResearchDomain, Act(c.Act) + format.FormatEncounterCondition(c), research: ResearchPage.Encounters);
            foreach (var c in query.EventSequenceConstraints) Add("events", format.FormatEventCondition(c));
            foreach (var c in query.AncientBranches) Add("ancient", Act(c.Act) + names.Resolve(c.AncientKey, GameContentKind.Ancient), act: c.Act);
            foreach (var c in query.LegacyWorld.AncientIdentityFilters)
                Add("ancient", Act(c.Act) + format.FormatKeyFilter(c.Keys, GameContentKind.Ancient), act: c.Act);
        }
        if (family == "Treasure") Add("relics", detail, chest: true);
        if (family == "U") Add("events", detail);
        if (family == "M" && query.ElitePrefixResearch is null) Add("map", detail);
        if (family == FishingRodDrawResearch.Id) Add(ResearchIdeasDomain, detail);

        string Stock(IEnumerable<ModelKey?> slots, int count, CombatRewardSequenceOrderMode mode, GameContentKind kind)
        {
            bool ordered = mode == CombatRewardSequenceOrderMode.Ordered;
            var targets = slots.Take(count).Select((key, index) => key is { } item
                ? (ordered ? $"#{index + 1} " : "") + names.Resolve(item, kind) : null).OfType<string>();
            if (count == 1 && slots.FirstOrDefault() is { } only) return _text.Format("query.shop.single_visit", 1) + " · " + names.Resolve(only, kind);
            return _text.Format("query.shop.ordinary.range", 1, count) + " · " + string.Join(ordered ? " / " : " + ", targets);
        }

        void Personal(SearchQuery q, int? seat, PlayerOfferQuery? player)
        {
            if (family is "N" or "N/R")
            {
                var keys = player is { Offers.IsEmpty: false } ? player.Offers : q.LegacyNeow.NeowRelics;
                if (!keys.IsEmpty) Add(ResearchDomain, format.FormatKeyFilter(keys, GameContentKind.Relic), seat, research: ResearchPage.Neow);
                if (q.NeowOfferWhitelist is { } allowed)
                    Add(ResearchDomain, format.FormatNeowWhitelist(allowed), seat, research: ResearchPage.Neow);
                if (seat is null && (q.OpeningRoute != null || q.StructuredOpeningEffects.Count > 0))
                    Add("neow", family == "N" ? detail : string.Join("\n", q.StructuredOpeningEffects.Select(effect => format.FormatStructuredEffect(effect, false))), seat);
                if (player != null)
                {
                    var effects = player.Results.Concat(q.StructuredOpeningEffects).Select(effect => format.FormatStructuredEffect(effect, false))
                        .Distinct().ToArray();
                    var option = player.SelectedOption?.Option ?? q.OpeningRoute?.RouteRelicKey;
                    if (effects.Length > 0) Add("neow", string.Join("\n", effects), seat);
                    else if (option is { } key) Add("neow", names.Resolve(key, GameContentKind.Relic), seat);
                }
            }
            if (family is "R" or "N/R")
            {
                foreach (var c in q.RelicSequenceConstraints)
                    Add(c.Lane == RelicSequenceKind.Shop ? "shop" : "relics", format.FormatRelicCondition(c), seat);
                foreach (var c in q.RelicShopSequenceConditions)
                    Add("shop", Stock(c.Slots, c.Count, c.OrderMode, GameContentKind.Relic), seat);
                if (family == "R")
                    foreach (var effect in q.StructuredOpeningEffects.Where(NeowReplayPlan.IsCapsule))
                        Add("neow", format.FormatStructuredEffect(effect, false), seat);
                if (seat.HasValue) foreach (var value in format.TreasureLines(q)) Add("relics", value, seat, true);
            }
            if (family == "A")
            {
                foreach (var c in q.AncientBranches)
                {
                    string value = Act(c.Act) + format.FormatAncientBranch(c);
                    foreach (var f in q.LegacyWorld.AncientOptionFilters.Where(f => f.Act == c.Act))
                        value += " · " + (f.Keys.All.Count > 0 ? _text.Get("query.ancient.mode.option_group") + " · " +
                            string.Join(" + ", f.Keys.All.Select(k => names.Resolve(k, GameContentKind.Relic))) :
                            format.FormatKeyFilter(f.Keys, GameContentKind.Relic));
                    Add("ancient", value, seat, act: c.Act);
                }
                foreach (var f in q.LegacyWorld.AncientOptionFilters.Where(f => !q.AncientBranches.Any(c => c.Act == f.Act)))
                    Add("ancient", Act(f.Act) + format.FormatKeyFilter(f.Keys, GameContentKind.Relic), seat, act: f.Act);
                foreach (var f in q.LegacyWorld.AncientSeaGlassTargetFilters)
                    Add("ancient", Act(f.Act) + format.FormatSeaGlassRefinement(f), seat, act: f.Act);
            }
            if (family == "T" && q.TransformationAggregate is { } t)
            {
                int i = 0;
                foreach (string value in SearchConditionSummary.DescribeTransformation(q, _text, names))
                    Add("", value, seat, act: t.AncientAct, sources: t.ResultRequirements.Count == 0 ? t.SourceCounts().Keys.ToArray()
                        : t.ResultRequirements[i++].Sources.ToArray());
            }
            if (family == "C" && q.HasCombatRewardConstraints)
                Add("combat", seat.HasValue ? string.Join("\n", format.CombatLines(q)) : detail, seat);
            if (family == "E")
                foreach (var c in q.EventResultConditions) Add("events", EventOpportunityPresentation.DescribeResult(_text, names, c), seat);
            if (family == MerchantRelicCondition.Domain)
                foreach (var c in q.MerchantRelicConditions) Add("shop", ShopSearchEditor.DescribeOrdinaryRelic(c, _text, names), seat);
            if (family == MerchantPotionCondition.Domain && q.MerchantPotionConditions is { } potions)
                foreach (var c in potions) Add("shop", ShopSearchEditor.DescribePotion(c, _text, names), seat);
            if (family == "S")
            {
                foreach (var c in q.MerchantColorlessSequenceConditions)
                    Add("shop", Stock(c.Slots, c.Count, c.OrderMode, GameContentKind.Card), seat);
                foreach (var c in q.MerchantColorlessConditions)
                    Add("shop", $"#{c.MerchantOrdinal} · " + names.Resolve(c.TargetCardKey, GameContentKind.Card), seat);
            }
        }
        if (query.Players.Count == 0) Personal(query, null, null);
        else foreach (var player in query.Players) Personal(player.Conditions, player.Slot, player);
        return lines.ToArray();
    }
}
