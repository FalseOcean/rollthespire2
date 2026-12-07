namespace RolltheSpire2.Presentation.DeveloperNotes;

public static class DeveloperNotesChapterIds
{
    public const string Release = "release";
    public const string Archive = "archive";
    public const string Next = "next";
    public const string Positioning = "positioning";
    public const string Devlog = "devlog";
    public const string Contributors = "contributors";

    public static IReadOnlyList<string> All { get; } = new[]
    {
        Release,
        Archive,
        Next,
        Positioning,
        Devlog,
        Contributors
    };
}

public static class DeveloperNotesBlockKinds
{
    public const string Heading = "Heading";
    public const string Paragraph = "Paragraph";
    public const string BulletList = "BulletList";
    public const string Callout = "Callout";
}

public sealed record DeveloperNotesDocument(
    int SchemaVersion,
    string ContentVersion,
    string TargetModVersion,
    string UpdatedAt,
    IReadOnlyList<DeveloperNotesChapter> Chapters);

// Shared by both languages. Only an explicit acknowledgement-version change
// asks readers to confirm again; copy edits and releases need not change it.
public sealed record DeveloperNotesIndex(
    int SchemaVersion,
    string ContentVersion,
    string TargetModVersion,
    string UpdatedAt,
    IReadOnlyList<DeveloperNotesChapterEntry> Chapters);

public sealed record DeveloperNotesChapterEntry(
    string Id,
    string AcknowledgementVersion,
    bool RequiresAcknowledgement);

public sealed record DeveloperNotesChapter(
    string Id,
    string Title,
    string? Summary,
    IReadOnlyList<DeveloperNotesBlock> Blocks,
    string AcknowledgementVersion = "",
    bool RequiresAcknowledgement = false)
{
    internal bool NeedsAcknowledgement(string? lastRead) =>
        RequiresAcknowledgement && !HasReadVersion(lastRead, AcknowledgementVersion);

    internal int AcknowledgementBlockIndex(string? lastRead)
    {
        if (Id == DeveloperNotesChapterIds.Release && lastRead is not null && NeedsAcknowledgement(lastRead))
        {
            // Releases are newest first. The first already-read heading follows the oldest unread entry.
            for (int index = 0; index < Blocks.Count; index++)
                if (Blocks[index].ReleaseVersion is { } version && HasReadVersion(lastRead, version))
                    return index;
        }
        return Blocks.Count;
    }

    private bool HasReadVersion(string? lastRead, string required) =>
        string.Equals(lastRead, required, StringComparison.Ordinal) ||
        (Id == DeveloperNotesChapterIds.Release &&
         Version.TryParse(lastRead, out var readRelease) && Version.TryParse(required, out var requiredRelease) &&
         readRelease >= requiredRelease);
}

public sealed record DeveloperNotesBlock(
    string Type,
    string? Text,
    IReadOnlyList<string>? Items)
{
    public string? ReleaseVersion { get; init; }
}
