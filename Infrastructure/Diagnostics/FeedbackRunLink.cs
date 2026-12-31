namespace RolltheSpire2.Infrastructure.Diagnostics;

// A game does not consume our result id. Record the weaker, testable fact:
// RT2 copied this row and the next new game matched the entire listed setup.
// Never inspect the clipboard, a save, player names or platform identities.
internal sealed record FeedbackRunSetup(string Seed, string Version, string Profile, int Ascension,
    string[] Characters, string Mode, string[] Modifiers, bool Custom)
{
    internal bool Matches(FeedbackRunSetup actual) =>
        Seed.Length > 0 && Seed == actual.Seed && Version.Length > 0 && Version == actual.Version &&
        Profile == actual.Profile && Ascension == actual.Ascension && Characters.Length > 0 &&
        Characters.SequenceEqual(actual.Characters) && Mode == actual.Mode && Modifiers.SequenceEqual(actual.Modifiers) &&
        (Custom == actual.Custom || IsUnmodifiedCustomStart(actual));

    // The vanilla seed field belongs to NCustomRunScreen. Pasting an ordinary
    // seed there produces IsCustomGame=true even with no modifiers. Keep this
    // premise change visible. A different base mode or modifier is still fatal
    // to the association, and the player's actual unlocks remain independent.
    private bool IsUnmodifiedCustomStart(FeedbackRunSetup actual) =>
        !Custom && actual.Custom && Modifiers.Length == 0 && Mode is "Standard" or "Dread";
}

internal sealed record FeedbackRunLink(string RowId, string BatchId, string Source, DateTimeOffset CopiedUtc,
    FeedbackRunSetup Setup, FeedbackJournal History)
{
    internal bool IsNextStart(FeedbackRunSetup actual, long startedUtc, DateTimeOffset observed) =>
        startedUtc > CopiedUtc.ToUnixTimeSeconds() && startedUtc <= observed.ToUnixTimeSeconds() &&
        observed >= CopiedUtc && observed - CopiedUtc <= TimeSpan.FromMinutes(30) && Setup.Matches(actual);

    internal void Start(Guid run, long started, FeedbackRunSetup actual, bool startedWithNeow) =>
        History.Write("Play", run.ToString("N"), "MatchingStartAfterCopy", new
        {
            RowId, BatchId, Source, CopiedUtc, StartedUnixUtc = started, SearchSetup = Setup, Actual = actual,
            LobbyComparison = Setup.Custom == actual.Custom ? "SameLobbyKind" : "CustomLobbyWithoutModifiers",
            StartedWithNeow = startedWithNeow
        }, outcome: "Observed", rowId: RowId);

    internal void Observe(FeedbackPlayRecord record) =>
        History.Write("Play", record.RunId.ToString("N"), "GameObservation", record, outcome: "Observed", rowId: RowId);

    internal void Detach(Guid run) =>
        History.Write("Play", run.ToString("N"), "ObserverDetached", new { RowId, BatchId }, rowId: RowId);
}
