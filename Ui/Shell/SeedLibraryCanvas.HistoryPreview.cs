using Godot;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Workspace;

namespace RolltheSpire2.Ui.Shell;

internal sealed partial class SeedLibraryCanvas
{
    internal static DateTimeOffset? HistoryStart(QueryHistoryEntry query)
    {
        // BindPreparedResultWorkspace stamps the start, including runs with no hits.
        // Pre-history imports ("legacy:") could substitute migration time here.
        if (query.RunCount > 0 && query.LastUsedAtUtc != default &&
            !query.Id.StartsWith("legacy:", StringComparison.Ordinal)) return query.LastUsedAtUtc;
        return query.Results.Select(r => r.SearchStartedAtUtc).Where(time => time > DateTimeOffset.MinValue).Max();
    }

    private string HistoryTime(QueryHistoryEntry query) => HistoryStart(query)?.ToLocalTime()
        .ToString("yyyy-MM-dd  HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
        ?? _labels.Get("library.history.start_unknown");

    private NativeCharacterPoolIconProvider? _libraryCharacters;

    private void AddPortraits(Control parent, IEnumerable<ModelKey> characters, int size)
    {
        _libraryCharacters ??= new NativeCharacterPoolIconProvider(_presetIcons);
        foreach (var character in characters)
        {
            var icon = _libraryCharacters.Resolve(character);
            if (icon.Texture is not null && !icon.IsMissing)
                AddImage(parent, icon.Texture, size, "LibraryPlayer");
            else
            {
                var name = _palette.Label(_names.Resolve(character, GameContentKind.Character), 14);
                name.ClipText = true;
                name.CustomMinimumSize = new(size, 0);
                name.MouseFilter = MouseFilterEnum.Ignore;
                parent.AddChild(name);
            }
        }
    }

    private static void AddImage(Control parent, Texture2D texture, int size, string prefix) =>
        parent.AddChild(new TextureRect { Name = prefix + parent.GetChildCount(), Texture = texture,
            CustomMinimumSize = new(size, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore });

    private void AddHistoryPreview(VBoxContainer column, WorkbenchSearchDraft draft)
    {
        var strip = new HBoxContainer { Name = "HistoryPreview", MouseFilter = MouseFilterEnum.Ignore };
        strip.AddThemeConstantOverride("separation", 5);
        column.AddChild(strip);
        int size = draft.Players.Count > 2 ? 26 : 30;
        AddPortraits(strip, draft.Players.Count == 0 ? [draft.Character] :
            draft.Players.OrderBy(p => p.Slot).Select(p => p.Character), size);
        int shown = 0;
        var seen = new HashSet<ModelKey>(ModelKeyComparer.Instance);
        foreach (var (key, kind) in HistoryCandidates(draft.Query))
        {
            if (!key.IsValid || !seen.Add(key)) continue;
            var variant = kind switch
            {
                GameContentKind.Ancient => IconVariant.WorldCompendiumAncientIcon,
                GameContentKind.Encounter => IconVariant.WorldCompendiumBossIcon,
                _ => IconVariant.Small
            };
            var icon = kind == GameContentKind.Character ? _libraryCharacters!.Resolve(key) : _presetIcons.Resolve(key, kind, variant);
            if (icon.IsMissing || icon.Texture is null) continue;
            if (shown == 0) strip.AddChild(new VSeparator { MouseFilter = MouseFilterEnum.Ignore });
            AddImage(strip, icon.Texture, size, "HistoryCondition");
            if (++shown == 3) break;
        }
    }

    // Visit categories before seats, as in the search rail. Only positive targets have a standalone icon.
    internal static IEnumerable<(ModelKey Key, GameContentKind Kind)> HistoryCandidates(SearchQuery root)
    {
        static IEnumerable<ModelKey> Targets(ModelKeySetFilter keys) => keys.Any.Concat(keys.All);
        var players = root.Players.OrderBy(p => p.Slot).ToArray();
        SearchQuery[] queries = [root, ..players.Select(p => p.Results.Count == 0 ? p.Conditions :
            p.Conditions with { StructuredOpeningEffects = [..p.Results, ..p.Conditions.StructuredOpeningEffects] })];
        foreach (var player in players)
        {
            if (player.SelectedOption is { } pick) yield return (pick.Option, GameContentKind.Relic);
            foreach (var key in Targets(player.Offers)) yield return (key, GameContentKind.Relic);
        }
        foreach (var q in queries)
        {
            if (q.OpeningRoute is { } route) yield return (route.RouteRelicKey, GameContentKind.Relic);
            foreach (var key in Targets(q.LegacyNeow.NeowRelics)) yield return (key, GameContentKind.Relic);
            var legacy = q.LegacyNeow;
            if (legacy.RequireNeowsBones) yield return (BaseGameModelKeys.Relics.NeowsBones, GameContentKind.Relic);
            foreach (var key in Targets(legacy.BonesRelics).Concat(legacy.RequiredBonesCombination))
                yield return (key, GameContentKind.Relic);
            if (legacy.RequireSmallCapsule) yield return (BaseGameModelKeys.Relics.SmallCapsule, GameContentKind.Relic);
            if (legacy.RequireLargeCapsule) yield return (BaseGameModelKeys.Relics.LargeCapsule, GameContentKind.Relic);
            if (legacy.RequireWhetstone) yield return (BaseGameModelKeys.OrdinaryRelics.Whetstone, GameContentKind.Relic);
            if (legacy.RequireWarPaint) yield return (BaseGameModelKeys.OrdinaryRelics.WarPaint, GameContentKind.Relic);
            foreach (var key in q.OpeningRouteRelicRequirement?.RequiredRelicKeys ?? []) yield return (key, GameContentKind.Relic);
            foreach (var effect in q.StructuredOpeningEffects)
            {
                yield return (effect.SourceRelicKey, GameContentKind.Relic);
                if (effect.OutputKind is NeowStructuredOutputKind.Relic or NeowStructuredOutputKind.Potion)
                    foreach (var key in effect.OutputKeys)
                        yield return (key, effect.OutputKind == NeowStructuredOutputKind.Relic ? GameContentKind.Relic : GameContentKind.Potion);
            }
            foreach (var key in Targets(q.LegacyNeow.CapsuleContainedRelics)) yield return (key, GameContentKind.Relic);
            foreach (var key in q.NeowOfferWhitelist?.AllowedKeys ?? []) yield return (key, GameContentKind.Relic);
        }
        foreach (var q in queries)
        {
            foreach (var branch in q.AncientBranches)
            {
                yield return (branch.AncientKey, GameContentKind.Ancient);
                foreach (var key in branch.OptionAny) yield return (key, GameContentKind.Relic);
                foreach (var key in branch.SeaGlassTargetAny) yield return (key, GameContentKind.Character);
            }
            foreach (var f in q.LegacyWorld.AncientIdentityFilters)
                foreach (var key in Targets(f.Keys)) yield return (key, GameContentKind.Ancient);
            foreach (var f in q.LegacyWorld.AncientOptionFilters)
                foreach (var key in Targets(f.Keys)) yield return (key, GameContentKind.Relic);
        }
        foreach (var q in queries)
        {
            foreach (var c in q.RelicSequenceConstraints.Where(c => c.Lane == RelicSequenceKind.Shop))
                foreach (var key in Targets(c.Keys)) yield return (key, GameContentKind.Relic);
            foreach (var c in q.RelicShopSequenceConditions)
                foreach (var key in c.Slots.Take(c.Count).OfType<ModelKey>()) yield return (key, GameContentKind.Relic);
            foreach (var c in q.MerchantRelicConditions) yield return (c.TargetRelicKey, GameContentKind.Relic);
            foreach (var c in q.MerchantPotionConditions ?? []) yield return (c.TargetPotionKey, GameContentKind.Potion);
        }
        foreach (var q in queries)
        {
            if (q.CombatPotionRewards is { } p)
                foreach (var slot in p.Slots.Take(p.Count))
                    if (slot.PotionKey is { } key) yield return (key, GameContentKind.Potion);
            if (q.CombatRelicRewards is { } r)
                foreach (var key in r.Slots.Take(r.Count).OfType<ModelKey>()) yield return (key, GameContentKind.Relic);
        }
        foreach (var q in queries)
        {
            foreach (var c in q.EventSequenceConstraints)
                foreach (var key in Targets(c.Keys)) yield return (key, GameContentKind.Event);
            foreach (var c in q.EventResultConditions)
            {
                if (!Enum.IsDefined(c.Kind) || (c.Kind is EventResultConditionKind.EventRelicRarityRoll or
                    EventResultConditionKind.CrystalSphereRewards && !c.TargetKey.IsValid)) continue;
                yield return (EventOpportunityPresentation.ResultKey(c), GameContentKind.Event);
                if (c.TargetKey.Category == BaseGameModelKeys.Categories.Relic)
                    yield return (c.TargetKey, GameContentKind.Relic);
            }
        }
        foreach (var q in queries)
        {
            foreach (var c in q.VariantBossBranches)
                foreach (var key in Targets(c.FirstBoss).Concat(Targets(c.SecondBoss))) yield return (key, GameContentKind.Encounter);
            foreach (var c in q.LegacyWorld.BossFilters)
                foreach (var key in Targets(c.Keys)) yield return (key, GameContentKind.Encounter);
            foreach (var c in q.LegacyWorld.BossOrdinalFilters)
                foreach (var key in Targets(c.Keys)) yield return (key, GameContentKind.Encounter);
        }
        foreach (var q in queries)
        {
            if (q.TreasureRelics is { } chest)
                foreach (var key in chest.Slots.Take(chest.Count).OfType<ModelKey>()) yield return (key, GameContentKind.Relic);
            foreach (var c in q.RelicSequenceConstraints.Where(c => c.Lane != RelicSequenceKind.Shop))
                foreach (var key in Targets(c.Keys)) yield return (key, GameContentKind.Relic);
        }
    }
}
