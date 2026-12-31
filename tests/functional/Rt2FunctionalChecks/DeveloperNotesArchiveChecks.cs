using System.Text.Json;
using System.Text.RegularExpressions;
using RolltheSpire2.Ui.Workspace;
using RolltheSpire2.Infrastructure.DeveloperNotes;
using RolltheSpire2.Presentation.DeveloperNotes;
using RolltheSpire2.Presentation.Localization;

// Content/resource checks against the actual product assembly; no player-data writes.
internal static class DeveloperNotesArchiveChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message)
        {
            checks++;
            if (!value) throw new InvalidOperationException("NOTES_ARCHIVE " + message);
        }

        var assembly = typeof(DeveloperNotesDocumentProvider).Assembly;
        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            "RolltheSpire2.Infrastructure.DeveloperNotes.index.json"
        };
        var languages = UiLanguages.All.Select(entry => entry.Code).ToArray();
        var allowed = new HashSet<string>(expected);
        foreach (string language in languages)
            foreach (string chapter in DeveloperNotesChapterIds.All)
            {
                string resource = UiLanguages.ResourcePrefix(language) + $"DeveloperNotes.{chapter}.json.gz";
                allowed.Add(resource);
                if (language is "en" or "zh" || chapter == DeveloperNotesChapterIds.Release)
                    expected.Add(resource);
            }
        var actual = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(".DeveloperNotes.", StringComparison.Ordinal)).ToArray();
        Check(expected.IsSubsetOf(actual) && allowed.IsSupersetOf(actual),
            "Every language ships current notes and shares the same index");

        var resources = assembly.GetManifestResourceNames().ToHashSet();
        string englishPrefix = UiLanguages.ResourcePrefix("en");
        var articles = resources.Where(name => name.StartsWith(englishPrefix + "Encyclopedia.v115.", StringComparison.Ordinal))
            .Select(name => name[englishPrefix.Length..]).ToArray();
        Check(articles.Length > 0, "Missing current Encyclopedia");

        var provider = new DeveloperNotesDocumentProvider();
        string[]? releaseVersions = null;
        string[]? archiveVersions = null;
        foreach (string language in languages)
        {
            string resourcePrefix = UiLanguages.ResourcePrefix(language);
            Check(articles.All(article => resources.Contains(resourcePrefix + article)), $"Missing {language} Encyclopedia");
            foreach (string group in new[] { "seed_presets", "seed_recommendations" })
            {
                var entries = JsonLocalizationCatalog.LoadEntries(group, language);
                Check(entries.Count > 0 && entries.All(entry =>
                    JsonLocalizationCatalog.Entry(group, language, entry.Key, "title") == entry.Value["title"]),
                    $"Missing {language} {group}");
            }
            var result = provider.Resolve(language);
            Check(result.IsAvailable && !result.UsedEnglishFallback && result.Issue.Length == 0,
                $"The actual {language} bundled document loads without fallback: {result.Issue}");
            var release = result.Document!.Chapters.Single(chapter => chapter.Id == DeveloperNotesChapterIds.Release);
            using var current = UiLanguages.OpenText(resourcePrefix + "DeveloperNotes.release.json")!;
            var authored = JsonSerializer.Deserialize<DeveloperNotesChapter>(current)!;
            Check(authored.Blocks[0].ReleaseVersion == release.AcknowledgementVersion &&
                authored.Blocks[0].Text == release.Blocks[0].Text && authored.Title == release.Title,
                $"Missing localized current update: {language}");
            var versions = release.Blocks.Where(block => block.ReleaseVersion is not null).ToArray();
            Check(versions.Length > 0 && versions.All(block => block.Type == DeveloperNotesBlockKinds.Heading) &&
                    versions[0].ReleaseVersion == release.AcknowledgementVersion,
                $"The {language} release headings start with the current acknowledgement version");
            var sequence = versions.Select(block => block.ReleaseVersion!).ToArray();
            Check(releaseVersions is null || releaseVersions.SequenceEqual(sequence),
                "All languages identify the same release entries in reading order");
            releaseVersions = sequence;
            var archive = result.Document.Chapters.Single(chapter => chapter.Id == DeveloperNotesChapterIds.Archive);
            var archived = archive.Blocks.Where(block => block.ReleaseVersion is not null)
                .Select(block => block.ReleaseVersion!).ToArray();
            Check(!archive.RequiresAcknowledgement && archived.Length > 0 &&
                    !sequence.Intersect(archived).Any() && archived.Distinct().Count() == archived.Length,
                $"The {language} archive keeps distinct past releases outside the current notes and adds no reminder");
            Check(archiveVersions is null || archiveVersions.SequenceEqual(archived),
                "All languages list the same archived releases in reading order");
            archiveVersions = archived;
            var timeline = sequence.Concat(archived).Select(Version.Parse).ToArray();
            Check(timeline.SequenceEqual(timeline.OrderDescending().Distinct()),
                $"The {language} release and archive entries run from newest to oldest without repeats");
            Check(archived.Contains("1.0.0"), $"The {language} archive retains the first release");
            foreach (var article in new[] { release, archive })
            {
                foreach (var block in article.Blocks.Where(b => b.ReleaseVersion is not null))
                {
                    string prefix = $"RT2 {block.ReleaseVersion}";
                    Check(block.Type == DeveloperNotesBlockKinds.Heading &&
                        block.Text is { } title && title.StartsWith(prefix, StringComparison.Ordinal) &&
                        title.Length > prefix.Length && char.IsWhiteSpace(title[prefix.Length]) &&
                        title[prefix.Length..].Any(char.IsLetterOrDigit),
                        $"{language}/{article.Id} needs a version and topic for {block.ReleaseVersion}");
                }
            }
        }

        // Verify the shipped resources themselves, before the English fallback can hide gaps.
        foreach (var file in new[] { "legacy", "workbench" })
        {
            Dictionary<string, string> Read(string code)
            {
                string key = UiLanguages.ResourcePrefix(code) + $"UI.{file}.json";
                using var stream = UiLanguages.OpenText(key) ?? throw new InvalidDataException(key);
                return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
            }
            static IEnumerable<string> Slots(string value) =>
                Regex.Matches(value, @"(?<!\{)\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order();
            var en = Read("en");
            foreach (string code in languages)
            {
                var local = Read(code);
                Check(en.Count != 0 && en.Keys.ToHashSet().SetEquals(local.Keys), $"Missing {code}/{file} keys");
                var ui = file == "legacy" ? JsonUiTextProvider.Create(code) : JsonUiTextProvider.CreateUi13(code);
                foreach (var key in en.Keys)
                {
                    if (!Slots(en[key]).SequenceEqual(Slots(local[key])))
                        throw new InvalidDataException($"Template: {code}/{file}.{key}");
                    if (en[key].Length > 0 && (string.IsNullOrWhiteSpace(local[key]) || ui.Get(key) != local[key]))
                        throw new InvalidDataException($"Unloaded: {code}/{file}.{key}");
                }
            }
        }

        var history = new DeveloperNotesChapter("release", "Updates", null,
        [
            new("Heading", "November update", null) { ReleaseVersion = "1.10.0" },
            new("Heading", "Highlights", null),
            new("Paragraph", "New features", null),
            new("Heading", "October update", null) { ReleaseVersion = "1.9.9" },
            new("Paragraph", "Fixes", null),
            new("Heading", "September update", null) { ReleaseVersion = "1.9.7" },
            new("Paragraph", "Earlier features", null)
        ], "1.10.0", true);
        Check(history.NeedsAcknowledgement("1.9.9") && history.AcknowledgementBlockIndex("1.9.9") == 3,
            "A one-release update places one acknowledgement after the complete new entry");
        Check(history.AcknowledgementBlockIndex("1.9.8") == 5,
            "A skipped release can be absent from the retained headings");
        Check(history.AcknowledgementBlockIndex(null) == history.Blocks.Count &&
                history.AcknowledgementBlockIndex("1.0.0") == history.Blocks.Count,
            "New readers and readers of archived releases confirm below all retained updates");
        Check(!history.NeedsAcknowledgement("1.10.0") && !history.NeedsAcknowledgement("1.11.0"),
            "A release that was confirmed or predates the saved confirmation stays read");
        var positioning = history with { Id = DeveloperNotesChapterIds.Positioning };
        Check(positioning.AcknowledgementBlockIndex("1.9.9") == positioning.Blocks.Count &&
                positioning.NeedsAcknowledgement("1.11.0"),
            "Other chapters keep their own explicit revision and article-end confirmation");
        using var profile = new TestProfile();
        var store = SearchWorkspace.Open(profile.Folder);
        Check(store.NeedsNotesAcknowledgement(history), "New update must be visible");
        store.AcknowledgeNotesChapter(history);
        Check(!SearchWorkspace.Open(profile.Folder).NeedsNotesAcknowledgement(history), "Read receipt survives reopening");

        Console.WriteLine($"NOTES_ARCHIVE_PASS checks={checks}");
        return 0;
    }
}
