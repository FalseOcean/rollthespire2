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
    internal static string HistoryTitle(WorkbenchSearchDraft draft, string language, IGameContentNameResolver names)
    {
        var text = JsonUiTextProvider.CreatePredictorUi13(language);
        var content = new ConditionText(text, JsonUiTextProvider.CreateUi13(language), names, compact: true);
        int limit = text.LanguageCode == "zh" ? 38 : 72;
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

    private sealed class ConditionText(IUiTextProvider _text, IUiTextProvider _workbenchText, IGameContentNameResolver _names,
        bool compact = false)
    {
        private string Local(string zh, string en) => _text.LanguageCode == "zh" ? zh : en;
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
                string source = goal.Source is null ? Local("开局合计", "All starting cards") :
                    _names.Resolve(new("MODIFIER", goal.Source), GameContentKind.Modifier);
                var targets = goal.Cards.Select(c => _names.Resolve(c.Card, GameContentKind.Card) + " ×" + c.Minimum);
                if (goal.MinimumRare > 0) targets = targets.Append(Local("稀有牌", "Rare cards") + " ×" + goal.MinimumRare);
                yield return "N · " + source + " · " + (goal.CandidatesOnly ? Local("候选", "Offered") : Local("能带走", "Can take")) +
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
                yield return "A · " + _workbenchText.Get("query.ancient.neow.only") + " · " +
                    (allowed.AllowedKeys.Count == 0 ? _workbenchText.Get("query.ancient.neow.empty_only") :
                        Names(allowed.AllowedKeys, GameContentKind.Relic, " / "));
            if (query.LegacyNeow.RequiredFinalCurse is { } curse) yield return "N · " + _text.Get(Ui1TextKey.SearchFinalCurse) + " · " + _names.Resolve(curse, GameContentKind.Card);
            foreach (string line in query.RelicSequenceConstraints.Select(c => "R · " + FormatRelicCondition(c))) yield return line;
            if (query.TreasureRelics is { IsEmpty: false } treasure)
            {
                string mode = _workbenchText.Get(treasure.OrderMode == TreasureRelicOrderMode.Ordered ? "query.treasure.ordered" : "query.treasure.unordered");
                string targets = string.Join(" / ", treasure.Slots.Take(treasure.Count).Select((key, index) =>
                    _workbenchText.Format("query.treasure.target", index + 1) + ": " +
                    (key is { } relic ? _names.Resolve(relic, GameContentKind.Relic) : "—")));
                yield return "R · " + _workbenchText.Get("query.relic.tab.treasure") + " · " +
                    _workbenchText.Format("query.treasure.encounter", treasure.StartOrdinal) + " · " +
                    _workbenchText.Get("query.treasure.range") + " " + treasure.Count + " · " + mode + " · " + targets;
            }
            if (query.FirstActUnknownEventPrefixCount > 0)
                yield return "E · " + _workbenchText.Get("query.event.unknown.title") + " · " +
                    _workbenchText.Get("query.event.unknown.option_" + query.FirstActUnknownEventPrefixCount);
            if (query.FirstActUnknownMonsterPrefixCount > 0)
                yield return "E · " + _workbenchText.Get("query.event.unknown.title") + " · " +
                    _workbenchText.Get("query.unknown.monster.option_" + query.FirstActUnknownMonsterPrefixCount);
            foreach (string line in query.EventSequenceConstraints.Select(c => "E · " + FormatEventCondition(c))) yield return line;
            foreach (string line in query.EventResultConditions.Select(c => "E · " + FormatEventResult(c))) yield return line;
            foreach (string line in query.AncientBranches.Select(c => $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {_names.Resolve(c.AncientKey, GameContentKind.Ancient)}" +
                (c.OptionAny.Count > 0 ? " · " + string.Join(" / ", c.OptionAny.Select(k => _names.Resolve(k, GameContentKind.Relic))) : "") +
                (c.SeaGlassTargetAny.Count > 0 ? " · " + string.Join(" / ", c.SeaGlassTargetAny.Select(k => _names.Resolve(k, GameContentKind.Character))) : ""))) yield return line;
            foreach (string line in query.LegacyWorld.AncientIdentityFilters.Select(c => $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Ancient)}")) yield return line;
            foreach (string line in query.LegacyWorld.AncientOptionFilters.Select(c => $"A · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Relic)}")) yield return line;
            foreach (string line in query.VariantBossBranches.Select(c => $"W · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {_names.Resolve(c.VariantKey, GameContentKind.Act)}" +
                (!c.FirstBoss.IsEmpty ? " · " + FormatKeyFilter(c.FirstBoss, GameContentKind.Encounter) : "") +
                (!c.SecondBoss.IsEmpty ? " · #2 " + FormatKeyFilter(c.SecondBoss, GameContentKind.Encounter) : ""))) yield return line;
            foreach (string line in query.LegacyWorld.BossFilters.Select(c => $"W · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · {FormatKeyFilter(c.Keys, GameContentKind.Encounter)}")) yield return line;
            foreach (string line in query.LegacyWorld.BossOrdinalFilters.Select(c => $"W · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, c.Act)} · #{c.Ordinal} · {FormatKeyFilter(c.Keys, GameContentKind.Encounter)}")) yield return line;
            foreach (var queue in query.EncounterQueues)
            {
                string range = _workbenchText.Format(queue.RangeMode == SearchSequenceRangeMode.FirstN
                    ? "query.dead_seed.encounters.first" : "query.dead_seed.encounters.position", queue.RangeValue);
                string variant = queue.VariantKey is { } variantKey ? " · " + _names.Resolve(variantKey, GameContentKind.Act) : "";
                yield return $"W · {_text.Format(Ui1TextKey.SearchPresetSummaryAct, queue.Act)} · " +
                    _workbenchText.Get("query.encounter.kind." + queue.Kind) + " · " + range + variant + " · " +
                    Names(queue.AllowedKeys, GameContentKind.Encounter, " / ");
            }
            foreach (string line in query.StandardMaps.Select(FormatMapCondition)) yield return line;
            if (query.FishingRodDrawResearch)
                yield return _workbenchText.Get("query.ideas.fishing_rod.title") + " · " +
                    QueryWorkbenchFrame.FishingRodDrawSummary(_workbenchText, query);
            if (query.ElitePrefixResearch is { } research)
                yield return "M · " + (research.Mode == ElitePrefixResearchMode.FloorSeven
                    ? _workbenchText.Get("query.map.elite_research.floor_seven.summary")
                    : _workbenchText.Format("query.map.elite_research.summary", research.ExtraMonsters, research.Unknowns));
            foreach (var drawingRoute in query.StandardMapRoutes)
            {
                string Room(StandardMapRoomType room) => room switch
                {
                    StandardMapRoomType.Monster => Local("小怪", "Monster"),
                    StandardMapRoomType.Elite => Local("精英", "Elite"),
                    StandardMapRoomType.RestSite => Local("火堆", "Rest Site"),
                    StandardMapRoomType.Shop => Local("商店", "Shop"),
                    StandardMapRoomType.Unknown => Local("问号", "Unknown"),
                    _ => room.ToString()
                };
                string groups = string.Join(" → ", drawingRoute.Groups.Select(group => group.Nodes.Count == 1
                    ? Room(group.Nodes[0]) : "[" + string.Join(" / ", group.Nodes.Select(Room)) + "]"));
                yield return $"M · {_workbenchText.Get($"query.map.scope.act{drawingRoute.Act}")} · " +
                    Local("绘画路线", "Drawn route") + " · " + groups + " · " +
                    Local("组内无序，允许间隔；不含固定节点", "Unordered within groups, gaps allowed; fixed rooms excluded");
            }
            foreach (var condition in query.MerchantRelicConditions)
                yield return ShopSearchEditor.DescribeOrdinaryRelic(condition, _workbenchText, _names);
            foreach (string line in query.RelicShopSequenceConditions.Select(c => "S · " + _text.Get(Ui1TextKey.SearchRelicLaneShop) + " · " + FormatOrderMode(c.OrderMode) + " · " + FormatSlots(c.Slots.Take(c.Count), GameContentKind.Relic, order: c.OrderMode))) yield return line;
            foreach (string line in query.MerchantColorlessSequenceConditions.Select(c => "S · " + _text.Get(c.Slot == MerchantColorlessSlot.Uncommon ? Ui1TextKey.SearchShopUncommon : Ui1TextKey.SearchShopRare) + " · " + FormatOrderMode(c.OrderMode) + " · " + FormatSlots(c.Slots.Take(c.Count), GameContentKind.Card, order: c.OrderMode))) yield return line;
            foreach (string line in query.MerchantColorlessConditions.Select(c => $"S · #{c.MerchantOrdinal} · " + _text.Get(c.Slot == MerchantColorlessSlot.Uncommon ? Ui1TextKey.SearchShopUncommon : Ui1TextKey.SearchShopRare) + " · " + _names.Resolve(c.TargetCardKey, GameContentKind.Card))) yield return line;
            if (query.CombatCardRewards is { } cards && (!compact || !cards.IsEmpty))
                yield return "C · " + _text.Format(Ui1TextKey.SearchPresetSummaryRewardCards, cards.Count, FormatOrderMode(cards.OrderMode)) +
                    " · " + FormatSlots(cards.Slots.Take(cards.Count), GameContentKind.Card, order: cards.OrderMode);
            if (query.CombatRelicRewards is { } relics)
                yield return "C · " + Local($"前 {relics.Count} 战遗物", $"First {relics.Count} battle relics") +
                    " · " + FormatOrderMode(relics.OrderMode) + " · " + FormatSlots(relics.Slots, GameContentKind.Relic, order: relics.OrderMode);
            if (query.CombatCardExclusion is { } excluded && (!compact || !excluded.IsEmpty))
                yield return "C · " + _workbenchText.Get(excluded.Mode == CombatCardCollectionMode.Whitelist
                    ? "query.combat.collection.whitelist" : "query.combat.collection.blacklist") + " · " +
                    (compact ? Local($"前 {excluded.BattleCount} 战", $"First {excluded.BattleCount} battles") :
                        _workbenchText.Format("query.combat.exclusion.summary", excluded.BattleCount) + " · " +
                        (collection is null ? _workbenchText.Format("query.combat.exclusion.imported", excluded.CardKeys.Count)
                            : _workbenchText.Format("query.combat.exclusion.snapshot", collection.Name, collection.Revision, collection.Cards.Count))) +
                    " · " + Names(excluded.CardKeys, GameContentKind.Card, " / ");
            if (query.CombatPotionRewards is { } potions && (!compact || !potions.IsEmpty))
                yield return "C · " + _text.Format(Ui1TextKey.SearchPresetSummaryRewardPotions, potions.Count, FormatOrderMode(potions.OrderMode)) + " · " +
                    string.Join(" / ", potions.Slots.Take(potions.Count).Select(s => s.PotionKey is { } key ? _names.Resolve(key, GameContentKind.Potion) :
                        s.Requirement == CombatPotionSlotRequirement.NoDrop ? _text.Get(Ui1TextKey.SearchCombatRewardPotionNoDrop) :
                        s.Requirement == CombatPotionSlotRequirement.DropAny ? _text.Get(Ui1TextKey.SearchCombatRewardPotionDrop) : "—"));
            if (query.TransformationAggregate is { } transform)
                foreach (string group in DescribeTransformation(transform, _workbenchText, _names, compact)) yield return "T · " + group;
            if (query.CustomRun is { ChangesRules: true } config)
            {
                string Name(CustomRunModifier m) => m.Character is null ? _names.Resolve(new("MODIFIER", m.Id), GameContentKind.Modifier)
                    : Local("额外牌池", "Additional card pool") + " · " + _names.Resolve(new("CHARACTER", m.Character), GameContentKind.Character);
                yield return Local("自定义", "Custom") + (config.BaseMode == "Standard" ? "" : " · " + config.BaseMode) +
                    (config.Modifiers.Length == 0 ? "" : " · " + JoinTargets(config.Modifiers, " / ", Name, compact));
            }
        }

        private string FormatStructuredEffect(NeowStructuredEffectSearchCondition effect)
        {
            GameContentKind kind = effect.OutputKind == NeowStructuredOutputKind.Relic ? GameContentKind.Relic :
                effect.OutputKind == NeowStructuredOutputKind.Potion ? GameContentKind.Potion : GameContentKind.Card;
            string targets = effect.KaleidoscopePositionalSlots.Count > 0
                ? FormatSlots(effect.KaleidoscopePositionalSlots, kind, compact ? " → " : " / ")
                : Names(effect.OutputKeys, kind, " + ");
            if (effect.SpecialOffer == NeowSpecialOfferKind.ScrollBoxesTripleClaw)
                targets = _names.Resolve(BaseGameModelKeys.Cards.Claw, GameContentKind.Card) + " ×3";
            return $"N · {_names.Resolve(effect.SourceRelicKey, GameContentKind.Relic)} · {targets}";
        }

        private string FormatEventResult(EventResultSearchCondition condition)
        {
            if (EventOpportunityPresentation.TryDescribe(_workbenchText, _names, condition, out string description))
                return description;
            string eventId = condition.Kind switch
            {
                EventResultConditionKind.TrashHeapGrabCard or EventResultConditionKind.TrashHeapDiveRelic => "TRASH_HEAP",
                EventResultConditionKind.ColorfulPhilosophersOfferedColor => "COLORFUL_PHILOSOPHERS",
                EventResultConditionKind.FakeMerchantOfferedFakeRelic => "FAKE_MERCHANT",
                EventResultConditionKind.MorphicGroveGroupInitialBasicsContains => "MORPHIC_GROVE",
                EventResultConditionKind.SymbioteInitialBasicTransform => "SYMBIOTE",
                EventResultConditionKind.AromaOfChaosInitialBasicTransform => "AROMA_OF_CHAOS",
                EventResultConditionKind.WhisperingHollowInitialBasicTransform => "WHISPERING_HOLLOW",
                EventResultConditionKind.TrialCase or EventResultConditionKind.TrialNondescriptInitialBasicsContains => "TRIAL",
                _ => "TINKER_TIME"
            };
            string target;
            if (condition.TrialCase is { } trial)
                target = _workbenchText.Get($"query.event.results.case_{(int)trial + 1}");
            else if (condition.TinkerCardType is { } cardType)
                target = _workbenchText.Get($"query.event.results.card_type_{(int)cardType + 1}") +
                    (condition.TinkerRider is { } rider ? " · " + _workbenchText.Get("query.event.results.rider." + rider.ToString().ToLowerInvariant()) : "");
            else
            {
                GameContentKind kind = condition.Kind switch
                {
                    EventResultConditionKind.TrashHeapDiveRelic or EventResultConditionKind.FakeMerchantOfferedFakeRelic => GameContentKind.Relic,
                    EventResultConditionKind.ColorfulPhilosophersOfferedColor => GameContentKind.Character,
                    _ => GameContentKind.Card
                };
                target = _names.Resolve(condition.TargetKey, kind) + (condition.MorphicGroveSecondCard is { } second ? " + " + _names.Resolve(second, GameContentKind.Card) : "");
            }
            return _names.Resolve(new ModelKey("EVENT", eventId), GameContentKind.Event) + " · " + target;
        }

        private string FormatMapCondition(StandardMapSearchCondition condition)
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
            return $"M · {scope} · {kind}{_workbenchText.Get("query.map.property." + metric)} {(condition.Comparison == StandardMapComparison.AtLeast ? "≥" : "≤")} {condition.Value}";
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

        private string FormatRelicCondition(RelicSequenceSearchCondition condition)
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

        private string FormatEventCondition(EventSequenceSearchCondition condition)
        {
            string act = _text.Format(Ui1TextKey.SearchPresetSummaryAct, condition.Act);
            string targets = FormatKeyFilter(condition.Keys, GameContentKind.Event);
            return condition.RangeMode == SearchSequenceRangeMode.FirstN
                ? _text.Format(Ui1TextKey.SearchEventConditionFirstN, act, condition.RangeValue, targets)
                : _text.Format(Ui1TextKey.SearchEventConditionExactSlot, act, condition.RangeValue, targets);
        }

        private string FormatKeyFilter(ModelKeySetFilter filter, GameContentKind kind)
        {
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
