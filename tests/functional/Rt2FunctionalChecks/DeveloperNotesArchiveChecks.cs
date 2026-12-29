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
        foreach (string language in languages)
            foreach (string chapter in DeveloperNotesChapterIds.All)
                expected.Add($"RolltheSpire2.Texts.{language}.DeveloperNotes.{chapter}.json");
        var actual = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(".DeveloperNotes.", StringComparison.Ordinal)).ToArray();
        Check(expected.SetEquals(actual),
            "Every registered language has the indexed chapters and shares the same index");

        var provider = new DeveloperNotesDocumentProvider();
        string[]? releaseVersions = null;
        string[]? archiveVersions = null;
        foreach (string language in languages)
        {
            var result = provider.Resolve(language);
            Check(result.IsAvailable && !result.UsedEnglishFallback && result.Issue.Length == 0,
                $"The actual {language} bundled document loads without fallback: {result.Issue}");
            var release = result.Document!.Chapters.Single(chapter => chapter.Id == DeveloperNotesChapterIds.Release);
            var versions = release.Blocks.Where(block => block.ReleaseVersion is not null).ToArray();
            Check(versions.Length > 0 && versions.All(block => block.Type == DeveloperNotesBlockKinds.Heading) &&
                    versions[0].ReleaseVersion == release.AcknowledgementVersion,
                $"The {language} release headings start with the current acknowledgement version");
            var sequence = versions.Select(block => block.ReleaseVersion!).ToArray();
            Check(releaseVersions is null || releaseVersions.SequenceEqual(sequence),
                "Both languages identify the same release entries in reading order");
            releaseVersions = sequence;
            var archive = result.Document.Chapters.Single(chapter => chapter.Id == DeveloperNotesChapterIds.Archive);
            var archived = archive.Blocks.Where(block => block.ReleaseVersion is not null)
                .Select(block => block.ReleaseVersion!).ToArray();
            Check(!archive.RequiresAcknowledgement && archived.Length > 0 &&
                    !sequence.Intersect(archived).Any() && archived.Distinct().Count() == archived.Length,
                $"The {language} archive keeps distinct past releases outside the current notes and adds no reminder");
            Check(archiveVersions is null || archiveVersions.SequenceEqual(archived),
                "Both languages list the same archived releases in reading order");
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

        // Both published languages must present the same controls with the required values.
        // The language registry also allows partially translated future languages to fall back.
        foreach (var file in new[] { "legacy", "workbench" })
        {
            Dictionary<string, string> Read(string code)
            {
                string key = $"RolltheSpire2.Texts.{code}.UI.{file}.json";
                using var stream = assembly.GetManifestResourceStream(key) ?? throw new InvalidDataException(key);
                return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
            }
            static IEnumerable<string> Slots(string value) =>
                Regex.Matches(value, @"(?<!\{)\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order();
            var en = Read("en");
            var zh = Read("zh");
            Check(en.Count != 0 && en.Keys.ToHashSet().SetEquals(zh.Keys), $"Missing {file} keys");
            foreach (var key in en.Keys)
                if (!Slots(en[key]).SequenceEqual(Slots(zh[key]))) throw new InvalidDataException($"Template: {file}.{key}");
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
