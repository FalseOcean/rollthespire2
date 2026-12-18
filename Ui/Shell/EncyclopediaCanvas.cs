using Godot;
using RolltheSpire2.Ui.Tooltips;
using System.Reflection;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Pages.Search;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Shell;

/// <summary>
/// Read-only encyclopedia shell. The topic catalog is intentionally independent of
/// Search predicates so future rules and object references can share this surface.
/// </summary>
internal sealed partial class EncyclopediaCanvas : Control
{
    private const string IntroductionId = "why-predictable";
    private const string ReadingGuideId = "reading-guide";
    private const string DefaultEnvironmentId = "default-environment";
    private const string SeedHistoryId = "seed-history";
    private const string FamiliesId = "families";
    private const string FaqId = "faq";
    private const string CrystalSphereId = "crystal-sphere";
    private const string NeowOfferId = "neow-offer";
    private const string NeowKaleidoscopeId = "neow-kaleidoscope";
    private const string NeowSilkenTressId = "neow-silken-tress";
    private const string NeowCapsuleId = "neow-capsule";
    private const string NeowTransformId = "neow-transform";
    private const string NeowBonesCurseId = "neow-bones-curse";
    private const string AncientDarvId = "ancient-darv";
    private const string AncientPaelId = "ancient-pael";
    private const string AncientTezcataraId = "ancient-tezcatara";
    private const string AncientOrobasId = "ancient-orobas";
    private const string AncientAct3Id = "ancient-act3";
    private const string ShopStabilityId = "shop-stability";
    private const string CombatNeowId = "combat-neow";
    private const string CombatRarityRelicsId = "combat-rarity-relics";
    private const string EventAppearanceId = "event-appearance";
    private const string EventResultsId = "event-results";
    private const string StableEventResultsId = "event-stable-results";
    private const string TransformEventResultsId = "event-transform-results";
    private const string MultiplayerSharedId = "multiplayer-shared";
    private const string MapRoutesId = "map-routes";
    private const string MapGenerationId = "map-generation";
    private const string ChestRelicsId = "relic-chests";
    private const string ShopRelicConsumptionId = "relic-shop-consumption";
    private sealed record Topic(string Id, string TextKey, SearchCategoryKey Icon);
    private sealed record AdditionalTopic(string Id, string NameKey, string SearchTerms);
    private sealed record ArticleChild(
        string Id, string NameKey, string TitleKey, string SearchTerms, ModelKey[] IconKeys,
        GameContentKind IconKind = GameContentKind.Relic, IconVariant IconVariant = IconVariant.Small,
        bool UseMapUnknownIcon = false, int Indent = 1);
    private sealed record ArticleDefinition(
        string Id, string ResourceStem, string NameKey,
        string? ParentId, string? NextId, string[] RelatedIds,
        bool ReturnToSearch = true);

    private enum Edition { Auto, Beta111, Beta113, Beta115 }
    private Edition _edition = Edition.Auto;
    private Edition? _detectedEdition;
    private string _detectedVersion = string.Empty;
    private bool ReadBeta113 => (_edition == Edition.Auto ? _detectedEdition : _edition) == Edition.Beta113;
    private static readonly ArticleDefinition[] LegacyArticles =
    [
        new(ReadingGuideId, "reading_guide", "encyclopedia.article.reading_guide", null, DefaultEnvironmentId,
            [DefaultEnvironmentId, SeedHistoryId, IntroductionId, FamiliesId, FaqId], false),
        new(DefaultEnvironmentId, "default_environment", "encyclopedia.article.default_environment", null, "neow",
            [ReadingGuideId, "multiplayer", "mods"], false),
        new(SeedHistoryId, "seed_history", "encyclopedia.article.seed_history", ReadingGuideId, IntroductionId,
            [ReadingGuideId, IntroductionId, FaqId], false),
        new(FaqId, "faq", "encyclopedia.article.faq", null, null,
            [ReadingGuideId, IntroductionId, "events", "shop", "combat", "multiplayer"], false),
        new(IntroductionId, "why_future_can_be_predicted", "encyclopedia.article.why_future_can_be_predicted", ReadingGuideId, FamiliesId, [SeedHistoryId, FamiliesId, ReadingGuideId, FaqId, "neow", "ancient"], false),
        new(FamiliesId, "families", "encyclopedia.article.families", ReadingGuideId, null,
            [ReadingGuideId, SeedHistoryId, IntroductionId, CombatRarityRelicsId, NeowCapsuleId], false),
        new("neow", "neow", "encyclopedia.article.neow", DefaultEnvironmentId, null,
            [NeowOfferId, NeowKaleidoscopeId, "ancient"]),
        new(NeowOfferId, "neow_offer", "encyclopedia.article.neow_offer", "neow",
            null, [NeowBonesCurseId]),
        new(NeowKaleidoscopeId, "neow_kaleidoscope", "encyclopedia.article.neow_kaleidoscope", "neow",
            null, [NeowSilkenTressId, NeowCapsuleId]),
        new(NeowSilkenTressId, "neow_silken_tress", "encyclopedia.article.neow_silken_tress", "neow",
            null, [NeowKaleidoscopeId, NeowBonesCurseId]),
        new(NeowCapsuleId, "neow_capsule", "encyclopedia.article.neow_capsule", "neow",
            null, [NeowKaleidoscopeId, NeowBonesCurseId]),
        new(NeowTransformId, "neow_transform", "encyclopedia.article.neow_transform",
            "neow", null, [NeowOfferId, "transform"]),
        new(NeowBonesCurseId, "neow_bones_curse", "encyclopedia.article.neow_bones_curse",
            "neow", null, [NeowOfferId, NeowCapsuleId]),
        new("ancient", "ancient", "encyclopedia.article.ancient", DefaultEnvironmentId, null,
            [AncientDarvId, AncientPaelId, AncientTezcataraId, AncientOrobasId, AncientAct3Id,
                "neow", NeowOfferId]),
        new(AncientDarvId, "ancient_darv", "encyclopedia.article.ancient_darv", "ancient", null,
            ["ancient", AncientPaelId]),
        new(AncientPaelId, "ancient_pael", "encyclopedia.article.ancient_pael", "ancient", null,
            ["ancient", AncientDarvId, AncientTezcataraId]),
        new(AncientTezcataraId, "ancient_tezcatara", "encyclopedia.article.ancient_tezcatara", "ancient",
            null, ["ancient", AncientPaelId, AncientOrobasId]),
        new(AncientOrobasId, "ancient_orobas", "encyclopedia.article.ancient_orobas", "ancient",
            null, ["ancient", AncientTezcataraId, AncientAct3Id]),
        new(AncientAct3Id, "ancient_act3", "encyclopedia.article.ancient_act3", "ancient", null,
            ["ancient", AncientOrobasId]),
        new("shop", "shop", "encyclopedia.article.shop", DefaultEnvironmentId, null,
            [ShopStabilityId, ShopRelicConsumptionId, IntroductionId]),
        new(ShopStabilityId, "shop_stability", "encyclopedia.article.shop_stability",
            "shop", null, ["shop", "combat"]),
        new("combat", "combat", "encyclopedia.article.combat", DefaultEnvironmentId, null,
            [CombatNeowId, CombatRarityRelicsId, IntroductionId, ShopStabilityId]),
        new(CombatNeowId, "combat_neow", "encyclopedia.article.combat_neow",
            "combat", null, ["combat", CombatRarityRelicsId, "neow"]),
        new(CombatRarityRelicsId, "combat_rarity_relics", "encyclopedia.article.combat_rarity_relics", "combat", null, ["combat", CombatNeowId, "events"]),
        new("events", "events", "encyclopedia.article.events", DefaultEnvironmentId, null,
            [EventAppearanceId, EventResultsId, StableEventResultsId,
                TransformEventResultsId, CrystalSphereId, IntroductionId, "combat"]),
        new(EventAppearanceId, "event_appearance", "encyclopedia.article.event_appearance",
            "events", null, ["events", EventResultsId, "map"]),
        new(EventResultsId, "event_results", "encyclopedia.article.event_results",
            "events", null,
            [StableEventResultsId, TransformEventResultsId, "events", EventAppearanceId]),
        new(StableEventResultsId, "event_stable_results", "encyclopedia.article.event_stable_results",
            EventResultsId, null,
            [EventResultsId, TransformEventResultsId, EventAppearanceId]),
        new(TransformEventResultsId, "event_transform_results", "encyclopedia.article.event_transform_results",
            EventResultsId, null, [EventResultsId, StableEventResultsId, "transform", MultiplayerSharedId]),
        new(CrystalSphereId, "crystal_sphere", "encyclopedia.article.crystal_sphere", ReadingGuideId, null,
            ["events", FaqId, ReadingGuideId], false),
        new("boss", "boss", "encyclopedia.article.boss", DefaultEnvironmentId, null,
            ["map", IntroductionId, "ancient", "events"]),
        new("map", "map", "encyclopedia.article.map", DefaultEnvironmentId, null,
            [MapRoutesId, MapGenerationId, "boss", "events", EventAppearanceId]),
        new(MapRoutesId, "map_routes", "encyclopedia.article.map_routes", "map", null,
            ["map", MapGenerationId, EventAppearanceId]),
        new(MapGenerationId, "map_generation", "encyclopedia.article.map_generation", "map", null,
            ["map", MapRoutesId]),
        new("relics", "relics", "encyclopedia.article.relics", DefaultEnvironmentId, null,
            [ChestRelicsId, ShopRelicConsumptionId, "shop", "neow", IntroductionId]),
        new(ChestRelicsId, "relic_chests", "encyclopedia.article.relic_chests",
            "relics", null, ["relics", ShopRelicConsumptionId]),
        new(ShopRelicConsumptionId, "relic_shop_consumption", "encyclopedia.article.relic_shop_consumption", "relics", null, ["relics", "shop", ShopStabilityId]),
        new("transform", "transform", "encyclopedia.article.transform", DefaultEnvironmentId, null,
            [NeowTransformId, TransformEventResultsId, IntroductionId]),
        new("multiplayer", "multiplayer", "encyclopedia.article.multiplayer", null, "mods",
            [MultiplayerSharedId, "mods", "ancient", "map", "neow"], ReturnToSearch: false),
        new(MultiplayerSharedId, "multiplayer_shared", "encyclopedia.article.multiplayer_shared", "multiplayer", null,
            ["multiplayer", EventAppearanceId, TransformEventResultsId, StableEventResultsId], ReturnToSearch: false),
        new("mods", "mods", "encyclopedia.article.mods", null, null,
            ["multiplayer", IntroductionId], ReturnToSearch: false)
    ];

    private static readonly ArticleChild[] NeowChildren =
    [
        new(NeowOfferId, "encyclopedia.topic.NeowOffer", "encyclopedia.topic.NeowOffer.title", "encyclopedia.topic.NeowOffer.search", [BaseGameModelKeys.Relics.NeowsBones]),
        new(NeowKaleidoscopeId, "encyclopedia.topic.NeowKaleidoscope", "encyclopedia.topic.NeowKaleidoscope.title", "encyclopedia.topic.NeowKaleidoscope.search", [BaseGameModelKeys.Relics.Kaleidoscope]),
        new(NeowSilkenTressId, "encyclopedia.topic.NeowSilkenTress", "encyclopedia.topic.NeowSilkenTress.title", "encyclopedia.topic.NeowSilkenTress.search", [BaseGameModelKeys.Relics.SilkenTress]),
        new(NeowCapsuleId, "encyclopedia.topic.NeowCapsule", "encyclopedia.topic.NeowCapsule.title", "encyclopedia.topic.NeowCapsule.search",
            [BaseGameModelKeys.Relics.SmallCapsule, BaseGameModelKeys.Relics.LargeCapsule]),
        new(NeowTransformId, "encyclopedia.topic.NeowTransform", "encyclopedia.topic.NeowTransform.title", "encyclopedia.topic.NeowTransform.search",
            [BaseGameModelKeys.Relics.LeafyPoultice, BaseGameModelKeys.Relics.NewLeaf]),
        new(NeowBonesCurseId, "encyclopedia.topic.NeowBonesCurse", "encyclopedia.topic.NeowBonesCurse.title", "encyclopedia.topic.NeowBonesCurse.search",
            [BaseGameModelKeys.Relics.NeowsBones])
    ];

    private static readonly ArticleChild[] AncientChildren =
    [
        new(AncientDarvId, "encyclopedia.topic.AncientDarv", "encyclopedia.topic.AncientDarv.title", "encyclopedia.topic.AncientDarv.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "DARV")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon),
        new(AncientPaelId, "encyclopedia.topic.AncientPael", "encyclopedia.topic.AncientPael.title", "encyclopedia.topic.AncientPael.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "PAEL")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon),
        new(AncientTezcataraId, "encyclopedia.topic.AncientTezcatara", "encyclopedia.topic.AncientTezcatara.title", "encyclopedia.topic.AncientTezcatara.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "TEZCATARA")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon),
        new(AncientOrobasId, "encyclopedia.topic.AncientOrobas", "encyclopedia.topic.AncientOrobas.title", "encyclopedia.topic.AncientOrobas.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "OROBAS")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon),
        new(AncientAct3Id, "encyclopedia.topic.AncientAct3", "encyclopedia.topic.AncientAct3.title", "encyclopedia.topic.AncientAct3.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "NONUPEIPE"),
                new ModelKey(BaseGameModelKeys.Categories.Event, "TANX"),
                new ModelKey(BaseGameModelKeys.Categories.Event, "VAKUU")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon)
    ];

    private static readonly ArticleChild[] ShopChildren =
    [
        new(ShopStabilityId, "encyclopedia.topic.ShopStability", "encyclopedia.topic.ShopStability.title", "encyclopedia.topic.ShopStability.search",
            [new ModelKey(BaseGameModelKeys.Categories.Relic, "THE_COURIER")])
    ];

    private static readonly ArticleChild[] CombatChildren =
    [
        new(CombatNeowId, "encyclopedia.topic.CombatNeow", "encyclopedia.topic.CombatNeow.title", "encyclopedia.topic.CombatNeow.search",
            [new ModelKey(BaseGameModelKeys.Categories.Event, "NEOW")],
            GameContentKind.Ancient, IconVariant.WorldCompendiumAncientIcon),
        new(CombatRarityRelicsId, "encyclopedia.topic.CombatRarityRelics", "encyclopedia.topic.CombatRarityRelics.title", "encyclopedia.topic.CombatRarityRelics.search",
            [new ModelKey(BaseGameModelKeys.Categories.Relic, "PRAYER_WHEEL"),
                new ModelKey(BaseGameModelKeys.Categories.Relic, "LASTING_CANDY")])
    ];

    private static readonly ArticleChild[] EventChildren =
    [
        new(EventAppearanceId, "encyclopedia.topic.EventAppearance", "encyclopedia.topic.EventAppearance.title", "encyclopedia.topic.EventAppearance.search",
            [], UseMapUnknownIcon: true),
        new(EventResultsId, "encyclopedia.topic.EventResults", "encyclopedia.topic.EventResults.title", "encyclopedia.topic.EventResults.search", []),
        new(StableEventResultsId, "encyclopedia.topic.StableEventResults", "encyclopedia.topic.StableEventResults.title", "encyclopedia.topic.StableEventResults.search",
            [], Indent: 2),
        new(TransformEventResultsId, "encyclopedia.topic.TransformEventResults", "encyclopedia.topic.TransformEventResults.title", "encyclopedia.topic.TransformEventResults.search",
            [], Indent: 2),
        new(CrystalSphereId, "encyclopedia.topic.CrystalSphere", "encyclopedia.topic.CrystalSphere.title", "encyclopedia.topic.CrystalSphere.search", [])
    ];

    private static readonly ArticleChild[] MapChildren =
    [
        new(MapRoutesId, "encyclopedia.topic.MapRoutes", "encyclopedia.topic.MapRoutes.title", "encyclopedia.topic.MapRoutes.search", []),
        new(MapGenerationId, "encyclopedia.topic.MapGeneration", "encyclopedia.topic.MapGeneration.title", "encyclopedia.topic.MapGeneration.search", [])
    ];

    private static readonly ArticleChild[] RelicChildren =
    [
        new(ChestRelicsId, "encyclopedia.topic.ChestRelics", "encyclopedia.topic.ChestRelics.title", "encyclopedia.topic.ChestRelics.search", []),
        new(ShopRelicConsumptionId, "encyclopedia.topic.ShopRelicConsumption", "encyclopedia.topic.ShopRelicConsumption.title", "encyclopedia.topic.ShopRelicConsumption.search", [])
    ];

    private static readonly Topic[] FilterTopics =
    [
        new("neow", "query.domain.neow", SearchCategoryKey.Neow),
        new("ancient", "query.domain.ancients", SearchCategoryKey.Ancient),
        new("shop", "query.domain.shop", SearchCategoryKey.Shop),
        new("combat", "query.domain.combat_rewards", SearchCategoryKey.CombatReward),
        new("events", "query.domain.events", SearchCategoryKey.Event),
        new("boss", "query.domain.boss_variant", SearchCategoryKey.BossIdentity),
        new("map", "query.domain.map", SearchCategoryKey.BossAndMap),
        new("relics", "query.domain.relics", SearchCategoryKey.Relic),
        new("transform", "query.domain.transform", SearchCategoryKey.Transformation)
    ];

    private static readonly AdditionalTopic[] GuideTopics =
    [
        new(ReadingGuideId, "encyclopedia.topic.ReadingGuide", "encyclopedia.topic.ReadingGuide.search"),
        new(DefaultEnvironmentId, "encyclopedia.topic.DefaultEnvironment", "encyclopedia.topic.DefaultEnvironment.search"),
        new(SeedHistoryId, "encyclopedia.topic.SeedHistory", "encyclopedia.topic.SeedHistory.search"),
        new(FamiliesId, "encyclopedia.topic.Families", "encyclopedia.topic.Families.search"),
        new(FaqId, "encyclopedia.topic.Faq", "encyclopedia.topic.Faq.search")
    ];

    private static readonly AdditionalTopic[] AdditionalTopics =
    [
        new("multiplayer", "encyclopedia.topic.multiplayer", "encyclopedia.topic.multiplayer.search"),
        new(MultiplayerSharedId, "encyclopedia.topic.MultiplayerShared", "encyclopedia.topic.MultiplayerShared.search"),
        new("mods", "encyclopedia.topic.mods", "encyclopedia.topic.mods.search")
    ];

    private readonly WorkspacePalette _palette = WorkspacePalette.MainPanel;
    private readonly ISearchCategoryTabIconProvider _icons =
        new SearchCategoryTabIconProvider(new ReflectionGameIconResolver("encyclopedia-categories"));
    private readonly IGameIconResolver _entryIcons =
        new ReflectionGameIconResolver("encyclopedia-entries");
    private IGameContentNameResolver _contentNames = RuntimeGameContentNameResolver.Create("zh");
    private readonly Control _main = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly AnchoredTooltipHost _tooltip;
    private readonly Control _rail = new() { MouseFilter = MouseFilterEnum.Ignore };
    private LineEdit? _search;
    private IUiTextProvider _labels = JsonUiTextProvider.CreateUi13("zh");
    private string _language = "zh";
    private string _query = string.Empty;
    private string? _articleId;

    public event Action? ReturnToSearchRequested;
    public event Action<string>? OpenSeedRequested;

    public EncyclopediaCanvas() : this("zh", null) { Render(); }

    internal EncyclopediaCanvas(string language, GameVersionDetection? detection)
    {
        Name = "EncyclopediaCanvas";
        Theme = MainPanelTheme.Create();
        AddChild(_rail);
        AddChild(_main);
        _tooltip = AnchoredTooltipHost.CreateDefault();
        AddChild(_tooltip);
        UiTooltip.AttachScope(this, _tooltip);
        _rail.Position = new Vector2(0, 72);
        _rail.Size = new Vector2(268, 700);
        _main.Position = new Vector2(296, 72);
        _main.Size = new Vector2(1240, 700);
        if (detection is not null) SetEditionAndLanguage(language, detection);
        else SetLanguage(language);
    }

    public void Refresh(string language, GameVersionDetection detection)
    {
        SetEditionAndLanguage(language, detection);
        Render();
    }

    private void SetEditionAndLanguage(string language, GameVersionDetection detection)
    {
        _detectedVersion = detection.NormalizedVersion;
        // A supported release can use an earlier edition's rules. Unmapped
        // series still require the reader to choose an edition explicitly.
        var rules = RuntimeProfileRegistry.Resolve(detection);
        // The 0.115 guide covers newer tools even though the RNG profile is shared with 0.113.
        bool hasOwnEdition = rules.IsReleaseSupported && _detectedVersion == RuntimeVersionCompatibility.Beta115Version;
        string editionVersion = rules.IsReleaseSupported && !hasOwnEdition ? rules.ReferenceVersion : _detectedVersion;
        _detectedEdition = detection.IsExact && Version.TryParse(editionVersion, out var version)
            ? version switch
            {
                { Major: 0, Minor: 111 } => Edition.Beta111,
                { Major: 0, Minor: 115 } when hasOwnEdition => Edition.Beta115,
                { Major: 0, Minor: 113 } => Edition.Beta113,
                _ => null
            } : null;
        SetLanguage(language);
    }

    private void SetLanguage(string language)
    {
        _language = UiLanguages.Normalize(language);
        _labels = JsonUiTextProvider.CreateUi13(_language);
        _contentNames = RuntimeGameContentNameResolver.Create(_language);
        _searchableText115.Clear();
    }

    public void Open(string? topicId)
    {
        _articleId = Articles.Any(article => article.Id == topicId) ||
                     FilterTopics.Any(topic => topic.Id == topicId)
            ? topicId : null;
        _query = string.Empty;
        _revealArticle = _articleId is not null;
        Render();
    }

    private string NameOf(Topic topic) => _labels.Get(topic.TextKey);
    private string ChildName(ArticleChild child) => child.Id switch
    {
        NeowSilkenTressId => _contentNames.Resolve(BaseGameModelKeys.Relics.SilkenTress, GameContentKind.Relic),
        _ => _labels.Get(child.NameKey)
    };

    // Search across installed translations, including the original bilingual aliases.
    private bool MatchesKey(string key) => UiLanguages.All.Any(language =>
        JsonUiTextProvider.CreateUi13(language.Code).TryGet(key, out var text) &&
        text.Contains(_query.Trim(), StringComparison.OrdinalIgnoreCase));

    private bool Matches(Topic topic) => string.IsNullOrWhiteSpace(_query) || MatchesKey(topic.TextKey);

    private bool IntroductionMatches() => string.IsNullOrWhiteSpace(_query) ||
        MatchesKey("encyclopedia.article.why_future_can_be_predicted") || MatchesKey("encyclopedia.introduction.search");

    private bool ChildMatches(ArticleChild child) => !string.IsNullOrWhiteSpace(_query) &&
        (MatchesKey(child.TitleKey) || MatchesKey(child.NameKey) || MatchesKey(child.SearchTerms) ||
         child.IconKeys.Any(key => _contentNames.Resolve(key, child.IconKind)
             .Contains(_query.Trim(), StringComparison.OrdinalIgnoreCase)));

    private bool AdditionalMatches(AdditionalTopic topic) => !string.IsNullOrWhiteSpace(_query) &&
        (MatchesKey(topic.NameKey) || MatchesKey(topic.SearchTerms));

    private Label Label(Control parent, string text, int size, float x, float y, bool secondary = false)
    {
        Label label = _palette.Label(text, size, secondary);
        label.Position = new Vector2(x, y);
        parent.AddChild(label);
        return label;
    }

    private Button Button(Control parent, string text, float x, float y, float width, float height, Action action, bool selected = false)
    {
        Button button = _palette.Button(text, selected: selected);
        button.Position = new Vector2(x, y);
        button.CustomMinimumSize = Vector2.Zero;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        button.Size = new Vector2(width, height);
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private void Rule(Control parent, float x, float y, float width, float height = 1) =>
        parent.AddChild(new ColorRect
        {
            Position = new Vector2(x, y), Size = new Vector2(width, height),
            Color = _palette.Color(_palette.Line), MouseFilter = MouseFilterEnum.Ignore
        });

    private static void Clear(Node parent)
    {
        foreach (Node child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
