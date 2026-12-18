using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Tests.FastSearch;
using RolltheSpire2.Ui.Shell;

internal static class EncyclopediaEditionChecks
{
    internal static int Run()
    {
        var detection = NativeWorkbenchCheckEnvironment.Initialize("EncyclopediaEditions").Detection;
        GameVersionDetection Version(string value) => detection with { RawVersion = value, NormalizedVersion = value };
        var modern = Version("0.113.1");
        var canvas = new EncyclopediaCanvas();
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(canvas);
        int checks = 0;
        void Check(bool condition, string name)
        {
            checks++;
            if (!condition) throw new InvalidDataException("EncyclopediaEditions." + name);
        }
        OptionButton Picker() => canvas.GetNode<OptionButton>("EncyclopediaEdition");
        RichTextLabel[] Labels() => canvas.FindChildren("*", "RichTextLabel", true, false).Cast<RichTextLabel>().ToArray();
        bool Shows(string version) => Labels().Any(l => l.GetParsedText().EndsWith(" /   BETA " + version, StringComparison.Ordinal));
        string Body() => string.Join('\n', Labels().Select(l => l.GetParsedText()));
        void Select(string label)
        {
            var picker = Picker();
            int index = Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemText(i) == label);
            picker.Select(index);
            picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
        }

        try
        {
            foreach (string language in new[] { "zh", "en" })
            {
                canvas.Refresh(language, modern);
                canvas.Open("neow-bones-curse");
                string auto = Picker().GetItemText(0);
                string current = Body();
                Check(Picker().Selected == 0 && auto.Contains("0.113.1") && Shows("0.113") &&
                    current.Contains("NonCombatGeneration"), "Automatic1131." + language);
                Select("0.111");
                Check(Shows("0.111.0") && Body().Contains("Niche") && !Body().Contains("NonCombatGeneration"),
                    "CompareOnSameTopic." + language);
                Labels()[0].EmitSignal(RichTextLabel.SignalName.MetaClicked, "article:multiplayer");
                Check(Picker().Text == "0.111" && Shows("0.111.0"), "ManualEditionAcrossLink." + language);
                Select(auto);
                Check(Shows("0.113"), "RestoreAuto." + language);
                canvas.Open("neow-bones-curse");
                Check(Body() == current, "RestoredDocument." + language);
                canvas.Refresh(language, Version("0.114.0"));
                Check(Picker().Selected == 0 && Picker().Text.Contains("0.114.0") &&
                    Shows("0.113") && Body().Contains("NonCombatGeneration"), "AdaptedBetaUsesReferenceEdition." + language);
                Select("0.111");
                Check(Shows("0.111.0") && Body().Contains("Niche"), "Manual111OnAdaptedBeta." + language);
                Select(Picker().GetItemText(0));
                canvas.Refresh(language, Version("0.115.0"));
                Check(Picker().Selected == 0 && Picker().Text.Contains("0.115.0") && Shows("0.115") &&
                    Body().Contains("NonCombatGeneration"), "LatestBetaUsesOwnEdition." + language);
                Select("0.113");
                Check(Body() == current, "CompareLatestWith113." + language);
                Select(Picker().GetItemText(0));
                var book = typeof(EncyclopediaCanvas).Assembly;
                string prefix = $"RolltheSpire2.Texts.{language}.Encyclopedia.v115.";
                var pages = book.GetManifestResourceNames().Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                    .ToDictionary(key => key[prefix.Length..^3] is "why_future_can_be_predicted"
                        ? "why-predictable" : key[prefix.Length..^3].Replace('_', '-'));
                Check(pages.Count == 59, "CompleteEdition." + language);
                foreach (var (id, key) in pages)
                {
                    using var reader = new StreamReader(book.GetManifestResourceStream(key)!);
                    string markdown = reader.ReadToEnd();
                    Check(markdown.StartsWith("# ") && markdown.Length > 100, "ArticleSource." + key);
                    foreach (System.Text.RegularExpressions.Match link in
                        System.Text.RegularExpressions.Regex.Matches(markdown, @"\[\[([a-z0-9-]+)(?:\||\]\])"))
                        Check(pages.ContainsKey(link.Groups[1].Value), "ArticleLink." + key + "." + link.Value);
                    canvas.Open(id);
                    string body = Body();
                    Check(Shows("0.115") && body.Length > 100 && !body.Contains("[[") && !body.Contains("{{"),
                        "OpenLatest." + key);
                }
                canvas.Open(null);
                var exampleSearch = canvas.GetChildren().OfType<LineEdit>().Single();
                const string seed = "001W48N6QUWB";
                exampleSearch.EmitSignal(LineEdit.SignalName.TextChanged, seed);
                exampleSearch.EmitSignal(LineEdit.SignalName.TextSubmitted, seed);
                Check(Shows("0.115") && Body().Contains(seed), "SearchByExample." + language);
                string? opened = null;
                void OnSeed(string value) => opened = value;
                canvas.OpenSeedRequested += OnSeed;
                Labels().First(l => l.GetParsedText().Contains(seed)).EmitSignal(RichTextLabel.SignalName.MetaClicked, "seed:" + seed);
                canvas.OpenSeedRequested -= OnSeed;
                Check(opened == seed, "OpenAnalysis." + language);
                // The test game uses English model names even in the Chinese workbench.
                var itemSearch = canvas.GetChildren().OfType<LineEdit>().Single();
                const string relic = "Dingy Rug";
                itemSearch.EmitSignal(LineEdit.SignalName.TextChanged, relic);
                itemSearch.EmitSignal(LineEdit.SignalName.TextSubmitted, relic);
                Check(Shows("0.115") && Body().Contains(relic), "SearchRenderedRelicName." + language);
                Labels()[0].EmitSignal(RichTextLabel.SignalName.MetaClicked, "article:crystal-assistant");
                Check(Shows("0.115") && Body().Contains("1.3.3"), "NewArticleLink." + language);
                Select("0.111");
                Check(!Shows("0.115") && !Shows("0.111.0"), "MissingLegacyTopicGoesHome." + language);
                Select(Picker().GetItemText(0));
                canvas.Open("neow-bones-curse");
                canvas.Refresh(language, Version("0.115.1"));
                Check(Shows("0.111.0") && !Picker().Text.Contains("0.115.1"), "NoAutomaticEditionForProvisionalSeries." + language);
                canvas.Refresh(language, modern);
                canvas.Open(null);
                var search = canvas.GetChildren().OfType<LineEdit>().Single();
                search.Text = "Hash";
                search.EmitSignal(LineEdit.SignalName.TextChanged, "Hash");
                Select("0.113");
                Check(search.Text == "Hash", "EditionChangeKeepsSearch." + language);
                search.EmitSignal(LineEdit.SignalName.TextSubmitted, "Hash");
                Check(Picker().Text == "0.113" && Body().Contains("0.109.0"), "SearchOpensSeedHistory." + language);
                bool hasModernHistory = typeof(EncyclopediaCanvas).Assembly.GetManifestResourceNames()
                    .Contains($"RolltheSpire2.Texts.{language}.Encyclopedia.v113.seed_history.md");
                Check(Shows(hasModernHistory ? "0.113" : "0.111.0"), "ArticleShowsActualSource." + language);
                Select(auto);
                canvas.Refresh(language, Version("0.111.1"));
                canvas.Open("neow-bones-curse");
                Check(Picker().Text.Contains("0.111.1") && Shows("0.111.0") && Body().Contains("Niche"),
                    "AdaptedStableUsesReferenceEdition." + language);
                canvas.Refresh(language, detection);
                canvas.Open("neow-bones-curse");
                Check(Shows("0.111.0") && Picker().Text.Contains("0.111.0"), "Automatic111." + language);
                canvas.Refresh(language, GameVersionDetection.NotDetected);
                Check(Shows("0.111.0") && !Picker().Text.Contains("0.111"), "UnmatchedAuto." + language);
                Select("0.113");
                Check(Body() == current, "ManualEditionWithoutDetection." + language);
                Select(Picker().GetItemText(0));
            }
        }
        finally { canvas.QueueFree(); }
        Console.WriteLine($"EncyclopediaEditionChecks PASS ({checks})");
        return 0;
    }
}
