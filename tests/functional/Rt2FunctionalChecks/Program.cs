using RolltheSpire2.Tests.FastSearch;

return args switch
{
    ["--combination-regressions"] => CombinationRegressionChecks.Run(),
    ["--search-failure-continuation"] => SearchFailureContinuationChecks.Run(),
    ["--map-estimates"] => PairedMapEvidenceChecks.CheckEstimates(),
    ["--export-paired-maps", var destination] => PairedMapEvidenceChecks.Export(destination),
    ["--preferences"] => PreferenceChecks.Run(),
    ["--developer-notes-document"] => DeveloperNotesArchiveChecks.Run(),
    ["--feedback-export"] => FeedbackBundleChecks.Run(),
    ["--feedback-history"] => FeedbackHistoryChecks.Run(),
    ["--feedback-before-interruption"] => FeedbackHistoryChecks.BeforeInterruption(),
    ["--crystal-seed-goals"] => CrystalSeedGoalChecks.Run(),
    _ => throw new ArgumentException("Unknown or missing check. See BUILDING.md for active checks.")
};
