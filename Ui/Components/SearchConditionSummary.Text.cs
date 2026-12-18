using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Collections;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Pages.Search.Editors;

namespace RolltheSpire2.Ui.Components;

internal sealed partial class SearchConditionSummary
{
    // An abbreviated history title can hide the only difference between
    // two matching filters, such as the fourth and sixth reward slots.
    internal static string LinkedConditions(WorkbenchSearchDraft draft, string language, IGameContentNameResolver names)
    {
        var content = new ConditionText(JsonUiTextProvider.CreatePredictorUi13(language),
            JsonUiTextProvider.CreateUi13(language), names);
        var shared = content.QueryLines(draft.Query, null, draft.CombatRewardEditor?.ExcludedCollection);
        var seats = draft.Query.Players.OrderBy(p => p.Slot).SelectMany(p => content.QueryLines(
            p.Conditions, content.OfferLines(p), draft.Players.FirstOrDefault(player => player.Slot == p.Slot)
                ?.CombatRewardEditor?.ExcludedCollection).Select(line => $"P{p.Slot + 1} · {line}"));
        return string.Join("\n", shared.Concat(seats));
    }

    internal static string HistoryTitle(WorkbenchSearchDraft draft, string language, IGameContentNameResolver names)
    {
        var text = JsonUiTextProvider.CreatePredictorUi13(language);
        var content = new ConditionText(text, JsonUiTextProvider.CreateUi13(language), names, compact: true);
        int limit = UiLanguages.Compact(text.LanguageCode) ? 38 : 72;
        const string separator = " / ";
        using var candidates = Fragments().Distinct(StringComparer.Ordinal).GetEnumerator();
        if (!candidates.MoveNext()) return "";

        string first = candidates.Current;
        if (first.Length >= limit)
        {
            int cut = limit - 1;
            if (char.IsHighSurrogate(first[cut - 1])) cut--;
            return first[..cut].TrimEnd() + "…";
        }
        while (candidates.MoveNext())
            if (first.Length + separator.Length + candidates.Current.Length <= limit)
                return first + separator + candidates.Current;
        return first;

        IEnumerable<string> Fragments()
        {
            using var shared = Lines(draft.Query).GetEnumerator();
            if (shared.MoveNext()) yield return shared.Current;
            foreach (var player in draft.Query.Players.OrderBy(player => player.Slot))
                if (Lines(player.Conditions, player).FirstOrDefault() is { } condition)
                    yield return $"P{player.Slot + 1} · {condition}";
            if (shared.MoveNext()) yield return shared.Current;
        }

        IEnumerable<string> Lines(SearchQuery query, PlayerOfferQuery? player = null) =>
            content.QueryLines(query, player is null ? null : content.OfferLines(player), null)
                .Select(RemoveFamilyPrefix).Where(line => !string.IsNullOrWhiteSpace(line));
    }

    private static string RemoveFamilyPrefix(string line) => line.Length >= 4 && line[1..4] == " · " &&
        line[0] is 'N' or 'R' or 'E' or 'A' or 'W' or 'M' or 'S' or 'C' or 'T' ? line[4..].Trim() : line.Trim();

    private static string JoinTargets<T>(IEnumerable<T> targets, string separator, Func<T, string> describe, bool compact)
    {
        if (!compact) return string.Join(separator, targets.Select(describe));
        var sample = targets.Take(3).ToArray();
        string joined = string.Join(separator, sample.Take(2).Select(describe));
        return sample.Length > 2 ? joined + separator + "…" : joined;
    }

    internal sealed class ConditionText(IUiTextProvider _text, IUiTextProvider _workbenchText, IGameContentNameResolver _names,
        bool compact = false, bool plainSingleTarget = false)
    {
        private string Names(IEnumerable<ModelKey> keys, GameContentKind kind, string separator) =>
            JoinTargets(keys, separator, key => _names.Resolve(key, kind), compact);

        public IEnumerable<string> OfferLines(PlayerOfferQuery personal)
        {
            if (!personal.Offers.IsEmpty) yield return "N · " + FormatKeyFilter(personal.Offers, GameContentKind.Relic);
            if (personal.SelectedOption is { } plan) yield return "N · " + _names.Resolve(plan.Option, GameContentKind.Relic);
            foreach (var result in personal.Results) yield return FormatStructuredEffect(result);
        }

        public IEnumerable<string> QueryLines(SearchQuery query, IEnumerable<string>? extra, CardCollectionSnapshot? collection)
        {
            foreach (string line in extra ?? []) yield return line;
            foreach (var goal in query.CustomOpeningCardGoals ?? [])
            {
                string source = goal.Source is null ? _workbenchText.Get("summary.all_starting_cards") :
                    _names.Resolve(new("MODIFIER", goal.Source), GameContentKind.Modifier);
                var targets = goal.Cards.Select(c => _names.Resolve(c.Card, GameContentKind.Card) + " ×" + c.Minimum);
                if (goal.MinimumRare > 0) targets = targets.Append(_workbenchText.Get("summary.rare_cards") + " ×" + goal.MinimumRare);
                yield return "N · " + source + " · " + (goal.CandidatesOnly ? _workbenchText.Get("summary.offered") : _workbenchText.Get("summary.can_take")) +
                    " · " + string.Join(" + ", targets);
            }
            if (query.OpeningRoute is { } route && (!compact || query.OpeningRouteRelicRequirement is null && query.StructuredOpeningEffects.Count == 0))
                yield return "N · " + _names.Resolve(route.RouteRelicKey, GameContentKind.Relic);
            if (query.OpeningRouteRelicRequirement is { } bones && (!compact || !bones.IsEmpty))
                yield return "N · " + Names(bones.RequiredRelicKeys, GameContentKind.Relic,
                    bones.OrderMode == BonesRouteOrderMode.ExactOrder ? " → " : " + ");
            foreach (var effect in query.StructuredOpeningEffects)
                if (!compact || !effect.IsEmpty) yield return FormatStructuredEffect(effect);
            if (!query.LegacyNeow.NeowRelics.IsEmpty) yield return "N · " + FormatKeyFilter(query.LegacyNeow.NeowRelics, GameContentKind.Relic);
            if (query.NeowOfferWhitelist is { } allowed)
                yield return "A · " + FormatNeowWhitelist(allowed);
            if (query.LegacyNeow.RequiredFinalCurse is { } curse) yield return "N · " + _text.Get(Ui1TextKey.SearchFinalCurse) + " · " + _names.Resolve(curse, GameContentKind.Card);
            foreach (var line in RelicLines(query)) yield return "R · " + line;
            if (query.FirstActUnknownEventPrefixCount > 0)
                yield return "E · " + _workbenchText.Get("query.event.unknown.title") + " · " +
                    _workbenchText.Get("query.event.unknown.option_" + query.FirstActUnknownEventPrefixCount);
            if (query.FirstActUnknownMonsterPrefixCount > 0)
                yield return "E · " + _workbenchText.Get("query.event.unknown.title") + " · " +
                    _workbenchText.Get("query.unknown.monster.option_" + query.FirstActUnknownMonsterPrefixCount);
            foreach (string line in query.EventSequenceConstraints.Select(c => "E · " + FormatEventCondition(c))) yield return line;
            foreach (var result in query.EventResultConditions)
                yield return "E · " + EventOpportunityPresentation.DescribeResult(_workbenchText, _names, result);
            foreach (var c in query.AncientBranches)
                yield return $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · " + FormatAncientBranch(c);
            foreach (string line in query.LegacyWorld.AncientIdentityFilters.Select(c => $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Ancient)}")) yield return line;
            foreach (string line in query.LegacyWorld.AncientOptionFilters.Select(c => $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Relic)}")) yield return line;
            foreach (var c in query.LegacyWorld.AncientSeaGlassTargetFilters.Where(c => c.Act > 1 && !c.IsEmpty))
                yield return $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · " + FormatSeaGlassRefinement(c);
            foreach (var line in BossLines(query)) yield return "W · " + line;
            foreach (var condition in query.StandardMaps) yield return "M · " + FormatMapCondition(condition);
            if (query.FishingRodDrawResearch)
                yield return _workbenchText.Get("query.ideas.fishing_rod.title") + " · " +
                    QueryWorkbenchFrame.FishingRodDrawSummary(_workbenchText, query);
            if (query.ElitePrefixResearch is { } research) yield return "M · " + FormatMapPrefix(research);
            foreach (var drawingRoute in query.StandardMapRoutes)
                yield return $"M · {_workbenchText.Get($"query.map.scope.act{drawingRoute.Act}")} · " +
                    FormatMapRoute(drawingRoute) + " · " +
                    _workbenchText.Get("summary.drawn_route_rules");
            foreach (var condition in query.MerchantRelicConditions)
                yield return ShopSearchEditor.DescribeOrdinaryRelic(condition, _workbenchText, _names);
            foreach (var condition in query.MerchantPotionConditions ?? [])
                yield return ShopSearchEditor.DescribePotion(condition, _workbenchText, _names);
            foreach (string line in query.RelicShopSequenceConditions.Select(c => "S · " + _text.Get(Ui1TextKey.SearchRelicLaneShop) + " · " + FormatOrderMode(c.OrderMode) + " · " + FormatSlots(c.Slots.Take(c.Count), GameContentKind.Relic, order: c.OrderMode))) yield return line;
            foreach (string line in query.MerchantColorlessSequenceConditions.Select(c => "S · " + _text.Get(c.Slot == MerchantColorlessSlot.Uncommon ? Ui1TextKey.SearchShopUncommon : Ui1TextKey.SearchShopRare) + " · " + FormatOrderMode(c.OrderMode) + " · " + FormatSlots(c.Slots.Take(c.Count), GameContentKind.Card, order: c.OrderMode))) yield return line;
            foreach (string line in query.MerchantColorlessConditions.Select(c => $"S · #{c.MerchantOrdinal} · " + _text.Get(c.Slot == MerchantColorlessSlot.Uncommon ? Ui1TextKey.SearchShopUncommon : Ui1TextKey.SearchShopRare) + " · " + _names.Resolve(c.TargetCardKey, GameContentKind.Card))) yield return line;
            foreach (var line in CombatLines(query, collection)) yield return "C · " + line;
            foreach (string group in DescribeTransformation(query, _workbenchText, _names, compact)) yield return "T · " + group;
            if (query.CustomRun is { ChangesRules: true } config)
            {
                string Name(CustomRunModifier m) => m.Character is null ? _names.Resolve(new("MODIFIER", m.Id), GameContentKind.Modifier)
                    : _workbenchText.Get("summary.additional_card_pool") + " · " + _names.Resolve(new("CHARACTER", m.Character), GameContentKind.Character);
                var mode = DreadSearchRules.IsDread(config) ? "Dread" : config.BaseMode;
                string modeLabel = _workbenchText.TryGet("query.context.base_mode." + mode, out var localized) ? localized : mode;
                yield return _workbenchText.Get("summary.custom") + (mode == "Standard" ? "" : " · " + modeLabel) +
                    (config.Modifiers.Length == 0 ? "" : " · " + JoinTargets(config.Modifiers, " / ", Name, compact));
            }
        }

        internal IEnumerable<string> RelicLines(SearchQuery query)
        {
            foreach (string line in query.RelicSequenceConstraints.Select(c => FormatRelicCondition(c))) yield return line;
            foreach (string line in TreasureLines(query)) yield return line;
        }

        internal IEnumerable<string> TreasureLines(SearchQuery query)
        {
            if (query.TreasureRelics is not { IsEmpty: false } chest) yield break;
            string Name(ModelKey key) => _names.Resolve(key, GameContentKind.Relic);
            bool party = query.Players.Count > 0 && chest.IsPartyFirstChest;
            if (party || chest.Count > 1 && chest.OrderMode == TreasureRelicOrderMode.Unordered)
            {
                string scope = party ? _workbenchText.Get("query.treasure.party.title") :
                    _workbenchText.Get("query.treasure.window.both") + " · " + _workbenchText.Get("query.treasure.unordered");
                yield return scope + " · " + string.Join(" + ", chest.Slots.Take(chest.Count).OfType<ModelKey>().Select(Name));
                yield break;
            }
            for (int i = 0; i < chest.Count; i++)
                if (chest.Slots[i] is { } key)
                    yield return _workbenchText.Format("query.treasure.encounter", chest.StartOrdinal + i) + " · " + Name(key);
        }

        internal IEnumerable<string> CombatLines(SearchQuery query, CardCollectionSnapshot? collection = null)
        {
            if (query.CombatCardRewards is { } cards && (!compact || !cards.IsEmpty))
                yield return _text.Format(Ui1TextKey.SearchPresetSummaryRewardCards, cards.Count, FormatOrderMode(cards.OrderMode)) +
                    " · " + FormatSlots(cards.Slots.Take(cards.Count), GameContentKind.Card, order: cards.OrderMode);
            if (query.CombatRelicRewards is { } relics)
                yield return _workbenchText.Format("summary.first_battle_relics", relics.Count) +
                    " · " + FormatOrderMode(relics.OrderMode) + " · " + FormatSlots(relics.Slots, GameContentKind.Relic, order: relics.OrderMode);
            if (query.CombatCardExclusion is { } excluded && (!compact || !excluded.IsEmpty))
                yield return _workbenchText.Get(excluded.Mode switch
                {
                    CombatCardCollectionMode.Whitelist => "query.combat.collection.whitelist",
                    CombatCardCollectionMode.AnyOffered => "query.combat.collection.any_offered",
                    _ => "query.combat.collection.blacklist"
                }) + " · " +
                    (compact ? _workbenchText.Format("summary.first_battles", excluded.BattleCount) :
                        _workbenchText.Format("query.combat.exclusion.summary", excluded.BattleCount) + " · " +
                        (collection is null ? _workbenchText.Format("query.combat.exclusion.imported", excluded.CardKeys.Count)
                            : _workbenchText.Format("query.combat.exclusion.snapshot", collection.Name, collection.Revision, collection.Cards.Count))) +
                    " · " + Names(excluded.CardKeys, GameContentKind.Card, " / ");
            if (query.CombatPotionRewards is { } potions && (!compact || !potions.IsEmpty))
                yield return _text.Format(Ui1TextKey.SearchPresetSummaryRewardPotions, potions.Count, FormatOrderMode(potions.OrderMode)) + " · " +
                    string.Join(" / ", potions.Slots.Take(potions.Count).Select(s => s.PotionKey is { } key ? _names.Resolve(key, GameContentKind.Potion) :
                        s.Requirement == CombatPotionSlotRequirement.NoDrop ? _text.Get(Ui1TextKey.SearchCombatRewardPotionNoDrop) :
                        s.Requirement == CombatPotionSlotRequirement.DropAny ? _text.Get(Ui1TextKey.SearchCombatRewardPotionDrop) : "—"));
        }

        internal IEnumerable<string> BossLines(SearchQuery query)
        {
            foreach (var branch in query.VariantBossBranches)
                yield return $"{_text.Format(Ui1TextKey.SearchPresetSummaryAct, branch.Act)} · " + FormatBossBranch(branch);
            foreach (string line in query.LegacyWorld.BossFilters.Select(c => $"{_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Encounter)}")) yield return line;
            foreach (string line in query.LegacyWorld.BossOrdinalFilters.Select(c => $"{_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · #{c.Ordinal} · {FormatKeyFilter(c.Keys, GameContentKind.Encounter)}")) yield return line;
            foreach (var queue in query.EncounterQueues)
                yield return $"{_text.Format(Ui1TextKey.SearchPresetSummaryAct, queue.Act)} · " + FormatEncounterCondition(queue);
        }

        internal string FormatStructuredEffect(NeowStructuredEffectSearchCondition effect, bool includeFamily = true)
        {
            GameContentKind kind = effect.OutputKind == NeowStructuredOutputKind.Relic ? GameContentKind.Relic :
                effect.OutputKind == NeowStructuredOutputKind.Potion ? GameContentKind.Potion : GameContentKind.Card;
            string targets = effect.KaleidoscopePositionalSlots.Count > 0
                ? FormatSlots(effect.KaleidoscopePositionalSlots, kind, compact ? " → " : " / ")
                : Names(effect.OutputKeys, kind, " + ");
            if (effect.SpecialOffer == NeowSpecialOfferKind.ScrollBoxesTripleClaw)
                targets = _names.Resolve(BaseGameModelKeys.Cards.Claw, GameContentKind.Card) + " ×3";
            return (includeFamily ? "N · " : "") + _names.Resolve(effect.SourceRelicKey, GameContentKind.Relic) + " · " + targets;
        }

        internal string FormatMapPrefix(ElitePrefixResearchCondition research) =>
            research.Mode == ElitePrefixResearchMode.FloorSeven
                ? _workbenchText.Get("query.map.elite_research.floor_seven.summary")
                : _workbenchText.Format("query.map.elite_research.summary", research.ExtraMonsters, research.Unknowns);

        internal string FormatMapRoute(StandardMapRouteCondition route)
        {
            string Room(StandardMapRoomType room) => room switch
            {
                StandardMapRoomType.Monster => _workbenchText.Get("summary.monster"),
                StandardMapRoomType.Elite => _workbenchText.Get("summary.elite"),
                StandardMapRoomType.RestSite => _workbenchText.Get("summary.rest_site"),
                StandardMapRoomType.Shop => _workbenchText.Get("summary.shop"),
                StandardMapRoomType.Unknown => _workbenchText.Get("summary.unknown"),
                _ => room.ToString()
            };
            string groups = string.Join(" → ", route.Groups.Where(group => group.Nodes.Count > 0)
                .Select(group => group.Nodes.Count == 1 ? Room(group.Nodes[0]) : "[" + string.Join(" / ", group.Nodes.Select(Room)) + "]"));
            return _workbenchText.Get("summary.drawn_route") + " · " + groups;
        }

        internal string FormatMapCondition(StandardMapSearchCondition condition)
        {
            string metric = condition.Metric switch
            {
                StandardMapMetric.GuaranteedMonster => "monster", StandardMapMetric.GuaranteedElite => "elite",
                StandardMapMetric.GuaranteedRest => "rest", StandardMapMetric.GuaranteedUnknown => "unknown",
                StandardMapMetric.ReachableMaxMonster => "max_monster", StandardMapMetric.ReachableMaxElite => "max_elite",
                StandardMapMetric.ReachableMaxRest => "max_rest", StandardMapMetric.ReachableMaxUnknown => "max_unknown", _ => "prefix"
            };
            string scope = _workbenchText.Get(condition.Scope == 0 ? "query.map.scope.total" : $"query.map.scope.act{condition.Scope}");
            string kind = compact && !condition.RouteObjective ? "" :
                _workbenchText.Get(condition.RouteObjective ? "query.map.route" : "query.map.property") + " · ";
            return $"{scope} · {kind}{_workbenchText.Get("query.map.property." + metric)} {(condition.Comparison == StandardMapComparison.AtLeast ? "≥" : "≤")} {condition.Value}";
        }

        private string FormatSlots(IEnumerable<ModelKey?> slots, GameContentKind kind, string separator = " / ",
            CombatRewardSequenceOrderMode? order = null)
        {
            if (!compact || !order.HasValue)
                return JoinTargets(slots, separator, key => key is { } target ? _names.Resolve(target, kind) : "—", compact);

            // Sparse ordered conditions keep their real ordinals when the title omits empty slots.
            var selected = slots.Select((key, index) => (Key: key, Index: index)).Where(slot => slot.Key.HasValue);
            return JoinTargets(selected, separator, slot => (order == CombatRewardSequenceOrderMode.Ordered ? $"#{slot.Index + 1} " : "") +
                _names.Resolve(slot.Key!.Value, kind), compact);
        }

        internal string FormatRelicCondition(RelicSequenceSearchCondition condition)
        {
            string lane = condition.Lane switch
            {
                RelicSequenceKind.Common => _text.Get(Ui1TextKey.SearchRelicLaneCommon),
                RelicSequenceKind.Uncommon => _text.Get(Ui1TextKey.SearchRelicLaneUncommon),
                RelicSequenceKind.Rare => _text.Get(Ui1TextKey.SearchRelicLaneRare),
                RelicSequenceKind.Shop => _text.Get(Ui1TextKey.SearchRelicLaneShop),
                _ => string.Empty
            };
            return condition.RangeMode == SearchSequenceRangeMode.FirstN
                ? _text.Format(Ui1TextKey.SearchRelicConditionFirstN, lane, condition.RangeValue, FormatKeyFilter(condition.Keys, GameContentKind.Relic))
                : _text.Format(Ui1TextKey.SearchRelicConditionExactSlot, lane, condition.RangeValue, FormatKeyFilter(condition.Keys, GameContentKind.Relic));
        }

        internal string FormatEventCondition(EventSequenceSearchCondition condition)
        {
            string act = _text.Format(Ui1TextKey.SearchPresetSummaryAct, condition.Act);
            if (condition.Source is { } source)
                act += " · " + _workbenchText.Get(source == Core.Events.EventPoolSourceKind.Shared
                    ? "query.event.pool.shared" : "predictor.events.search.local");
            string targets = FormatKeyFilter(condition.Keys, GameContentKind.Event);
            return condition.RangeMode == SearchSequenceRangeMode.FirstN
                ? _text.Format(Ui1TextKey.SearchEventConditionFirstN, act, condition.RangeValue, targets)
                : _text.Format(Ui1TextKey.SearchEventConditionExactSlot, act, condition.RangeValue, targets);
        }

        internal string FormatEncounterCondition(EncounterQueueSearchCondition queue)
        {
            string range = _workbenchText.Format(queue.RangeMode == SearchSequenceRangeMode.FirstN
                ? "query.dead_seed.encounters.first" : "query.dead_seed.encounters.position", queue.RangeValue);
            string variant = queue.VariantKey is { } variantKey ? " · " + _names.Resolve(variantKey, GameContentKind.Act) : "";
            return _workbenchText.Get("query.encounter.kind." + queue.Kind) + " · " + range + variant + " · " +
                Names(queue.AllowedKeys, queue.Kind == EncounterQueueKind.TrainEvent ? GameContentKind.Event : GameContentKind.Encounter, " / ");
        }

        internal string FormatBossBranch(VariantScopedBossBranch branch) =>
            _names.Resolve(branch.VariantKey, GameContentKind.Act) +
            (!branch.FirstBoss.IsEmpty ? " · #1 " + FormatKeyFilter(branch.FirstBoss, GameContentKind.Encounter) : "") +
            (!branch.SecondBoss.IsEmpty ? " · #2 " + FormatKeyFilter(branch.SecondBoss, GameContentKind.Encounter)
                : branch.IncludesSecondBoss ? " · " + _workbenchText.Get("predictor.world.search.second_boss") : "");

        internal string FormatNeowWhitelist(NeowOfferWhitelistSearchCondition allowed) =>
            _workbenchText.Get("query.ancient.neow.only") + " · " +
            (allowed.AllowedKeys.Count == 0 ? _workbenchText.Get("query.ancient.neow.empty_only") :
                Names(allowed.AllowedKeys, GameContentKind.Relic, " / "));

        internal string FormatAncientBranch(AncientSearchBranchCondition c) =>
            _names.Resolve(c.AncientKey, GameContentKind.Ancient) +
            (c.OptionAny.Count > 0 ? " · " + string.Join(" / ", c.OptionAny.Select(k => _names.Resolve(k, GameContentKind.Relic))) : "") +
            (c.SeaGlassTargetAny.Count > 0 ? " · " + string.Join(" / ", c.SeaGlassTargetAny.Select(k => _names.Resolve(k, GameContentKind.Character))) : "");

        internal string FormatSeaGlassRefinement(ActModelKeySetFilter c) =>
            _workbenchText.Get("predictor.ancient.offers.if_sea_glass") + " · " + FormatKeyFilter(c.Keys, GameContentKind.Character);

        internal string FormatKeyFilter(ModelKeySetFilter filter, GameContentKind kind)
        {
            if (plainSingleTarget && filter.Ban.Count == 0 && filter.Any.Count + filter.All.Count == 1)
                return _names.Resolve(filter.Any.Concat(filter.All).Single(), kind);
            var parts = new List<string>();
            AddMode(_text.Get(Ui1TextKey.SearchAny), filter.Any);
            AddMode(_text.Get(Ui1TextKey.SearchAll), filter.All);
            AddMode(_text.Get(Ui1TextKey.SearchBan), filter.Ban);
            return string.Join(" · ", parts);

            void AddMode(string label, IReadOnlyList<ModelKey> keys)
            {
                string targets = Names(keys.Where(key => key.IsValid).Distinct(), kind, ", ");
                if (targets.Length > 0) parts.Add(label + ": " + targets);
            }
        }

        private string FormatOrderMode(CombatRewardSequenceOrderMode mode)
        {
            return mode == CombatRewardSequenceOrderMode.Ordered
                ? _text.Get(Ui1TextKey.SearchCombatRewardOrdered)
                : _text.Get(Ui1TextKey.SearchCombatRewardUnordered);
        }
    }
}
