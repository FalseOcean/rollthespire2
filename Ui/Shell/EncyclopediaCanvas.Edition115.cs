namespace RolltheSpire2.Ui.Shell;

internal sealed partial class EncyclopediaCanvas
{
    // One reading order drives the rail, the home cards and both footer links.
    // Reuse the stable topic IDs opened by search editors and older links.
    private static class Book115
    {
        public static readonly ArticleDefinition[] Entries = Build();
        public static readonly string[] Roots = Entries.Where(a => a.ParentId is null).Select(a => a.Id).ToArray();

        private static ArticleDefinition[] Build()
        {
            (string Id, string? Parent)[] chapters =
            [
                ("reading-guide", null),
                ("start", null),
                ("default-environment", "start"),
                ("conditions", "start"),
                ("analysis", "start"),
                ("operations", "start"),
                ("world", null),
                ("neow", "world"),
                ("neow-offer", "neow"),
                ("neow-kaleidoscope", "neow"),
                ("neow-silken-tress", "neow"),
                ("neow-capsule", "neow"),
                ("neow-transform", "neow"),
                ("neow-bones-curse", "neow"),
                ("ancient", "world"),
                ("ancient-darv", "ancient"),
                ("ancient-pael", "ancient"),
                ("ancient-tezcatara", "ancient"),
                ("ancient-orobas", "ancient"),
                ("ancient-act3", "ancient"),
                ("map", "world"),
                ("map-routes", "map"),
                ("map-generation", "map"),
                ("boss", "world"),
                ("combat", "world"),
                ("combat-neow", "combat"),
                ("combat-rarity-relics", "combat"),
                ("shop", "world"),
                ("shop-stability", "shop"),
                ("relic-shop-consumption", "shop"),
                ("events", "world"),
                ("event-appearance", "events"),
                ("event-results", "events"),
                ("event-stable-results", "events"),
                ("event-transform-results", "events"),
                ("relics", "world"),
                ("relic-chests", "relics"),
                ("transform", "world"),
                ("crystal-sphere", "world"),
                ("tools", null),
                ("top-bar", "tools"),
                ("path-prediction", "tools"),
                ("collections", "tools"),
                ("crystal-assistant", "tools"),
                ("party", null),
                ("multiplayer", "party"),
                ("multiplayer-shared", "party"),
                ("custom", "party"),
                ("mods", "party"),
                ("library", null),
                ("sharing", "library"),
                ("searching", "library"),
                ("confirmation", "library"),
                ("principles", null),
                ("seed-history", "principles"),
                ("why-predictable", "principles"),
                ("odds", "principles"),
                ("families", "principles"),
                ("faq", null),
            ];
            var legacy = LegacyArticles.ToDictionary(a => a.Id);
            return chapters.Select((item, i) =>
            {
                var original = legacy.GetValueOrDefault(item.Id);
                bool renamed = item.Id is "default-environment" or "boss" or "shop-stability"
                    or "relic-shop-consumption" or "neow-bones-curse" or "seed-history" or "why-predictable"
                    or "neow-offer" or "neow-kaleidoscope" or "neow-transform";
                string key = original is null || renamed ? "encyclopedia.v115." + item.Id : original.NameKey;
                string stem = original?.ResourceStem ?? item.Id.Replace('-', '_');
                string? next = i + 1 < chapters.Length ? chapters[i + 1].Id : null;
                return new ArticleDefinition(item.Id, stem, key, item.Parent, next,
                    original?.RelatedIds ?? [], original?.ReturnToSearch ?? false);
            }).ToArray();
        }

        // Search both authored languages even if the UI is displaying a fallback.
        // Keep the text cache independent of Godot objects and of the installed mods.
        private static readonly Lazy<Dictionary<string, string>> Text = new(() =>
        {
            var result = new Dictionary<string, string>();
            var assembly = typeof(EncyclopediaCanvas).Assembly;
            foreach (var entry in Entries)
            {
                var lines = new List<string>();
                foreach (var language in new[] { "zh", "en" })
                {
                    using var stream = assembly.GetManifestResourceStream(
                        $"RolltheSpire2.Texts.{language}.Encyclopedia.v115.{entry.ResourceStem}.md");
                    if (stream is null) continue;
                    using var reader = new StreamReader(stream);
                    lines.Add(reader.ReadToEnd());
                }
                result[entry.Id] = string.Join('\n', lines);
            }
            return result;
        });

        public static string Markdown(string id) => Text.Value[id];
    }

    private bool Read115 => (_edition == Edition.Auto ? _detectedEdition : _edition) == Edition.Beta115;
    private ArticleDefinition[] Articles => Read115 ? Book115.Entries : LegacyArticles;
    private string[] TopLevelIds => Read115 ? Book115.Roots : LegacyRoots;
    private readonly Dictionary<string, string> _searchableText115 = new();

    private IEnumerable<ArticleDefinition> Matches115()
    {
        string query = _query.Trim();
        if (query.Length == 0) yield break;
        var titles = new HashSet<string>();
        foreach (var article in Articles)
        {
            if (ArticleName(article).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                MatchesKey(article.NameKey) ||
                (article.Id == IntroductionId && IntroductionMatches()) ||
                GuideTopics.Concat(AdditionalTopics).Any(t => t.Id == article.Id && AdditionalMatches(t)) ||
                FilterTopics.Any(t => t.Id == article.Id && Matches(t)) ||
                FilterTopics.SelectMany(t => ChildrenFor(t.Id)).Any(c => c.Id == article.Id && ChildMatches(c)))
            {
                titles.Add(article.Id);
                yield return article;
            }
        }
        foreach (var article in Articles)
        {
            if (titles.Contains(article.Id)) continue;
            // Use the same names as the reader, including the game's current language.
            if (!_searchableText115.TryGetValue(article.Id, out string? text))
                _searchableText115[article.Id] = text = InlinePlainText(Book115.Markdown(article.Id));
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase)) yield return article;
        }
    }
}
