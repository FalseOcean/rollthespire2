using RolltheSpire2.Presentation.Ui1;
using Godot;
using RolltheSpire2.Presentation.Localization;
using RolltheSpire2.Infrastructure.ContentNames;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Persistence;
using RolltheSpire2.Ui.Theme;

namespace RolltheSpire2.Ui.Components;

internal static class SearchResultValidationDisplay
{
    internal static string StatusKey(PersistedSearchResult result, bool historicalTrial = false) => historicalTrial
        ? "workflow.trial_history_match"
        : EstimateStatus(result.ReplayEstimate) ?? StatusKey(result.IsUnverified, result.IsUnfiltered, result.EffectiveValidationDisposition);

    internal static string StatusKey(SearchDisposition disposition) =>
        StatusKey(disposition != SearchDisposition.Match, false, disposition);

    internal static string StatusKey(SeedLibraryResultProvenance origin) => origin.IsHistoricalTrialMatch
        ? "workflow.trial_history_match"
        : origin.TrialEvidence switch
        {
            FavoriteTrialEvidence.ConflictingCase => "workflow.favorite_trial_conflict",
            FavoriteTrialEvidence.SourceMatchOnly => "workflow.favorite_original_match",
            _ => EstimateStatus(origin.ReplayEstimate) ?? StatusKey(origin.IsUnverified, origin.IsUnfiltered, origin.ValidationDisposition)
        };

    private static string? EstimateStatus(SearchReplayEstimate? estimate) => estimate?.Disposition switch
    {
        SearchDisposition.Match => "workflow.replay_hit",
        SearchDisposition.NoMatch => "workflow.replay_non_hit",
        _ => null
    };

    internal static string StatusKey(bool unverified, bool unfiltered, SearchDisposition disposition) => unfiltered ? "workflow.unfiltered" :
        disposition switch
        {
            SearchDisposition.Unknown => "workflow.validation_unknown",
            SearchDisposition.Unsupported => "workflow.validation_unsupported",
            SearchDisposition.NoMatch => "workflow.validation_mismatch",
            SearchDisposition.Cancelled => "workflow.validation_cancelled",
            _ => unverified ? "workflow.unverified" : "workflow.verified"
        };

    internal static void AddReason(VBoxContainer content, PersistedSearchResult result,
        WorkspacePalette palette, IUiTextProvider text)
    {
        MapSearchProvenanceDisplay.Add(content, result.MapSearch, palette, text);
        if (result.EffectiveValidationDisposition == SearchDisposition.Match)
        {
            AddRewardOpening(content, result.RewardOpenings, palette, text);
            AddOpening(content, result.CustomOpening, palette, text);
        }
        AddReason(content, result.IsUnverified, result.EffectiveValidationDisposition, result.ValidationIssue, result.ReplayEstimate, palette, text);
        // A completed Exact check already covers CPU/GPU filter fallback. Keep the
        // execution evidence on the saved row and in feedback for diagnosis.
        if (result.ExecutionWarnings.Any(warning => result.EffectiveValidationDisposition != SearchDisposition.Match ||
            !(warning.StartsWith("FilterIsolated:", StringComparison.Ordinal) ||
              warning.StartsWith("GpuInitializationUnavailable;", StringComparison.Ordinal))))
            AddDetails(content, palette, text.Get("workflow.execution_warning"),
                () => text.Get("workflow.execution_warning_detail"), string.Join("\n", result.ExecutionWarnings), text);
    }

    internal static void AddReason(VBoxContainer content, SeedLibraryResultProvenance origin,
        WorkspacePalette palette, IUiTextProvider text)
    {
        MapSearchProvenanceDisplay.Add(content, origin.MapSearch, palette, text);
        if (origin.AppliesToCurrentContext && origin.ValidationDisposition == SearchDisposition.Match)
        {
            AddRewardOpening(content, origin.RewardOpenings, palette, text);
            AddOpening(content, origin.CustomOpening, palette, text);
        }
        AddReason(content, origin.IsUnverified, origin.ValidationDisposition, origin.ValidationIssue, origin.ReplayEstimate, palette, text);
    }

    private static void AddReason(VBoxContainer content, bool unverified, SearchDisposition disposition, string issue, SearchReplayEstimate? estimate,
        WorkspacePalette palette, IUiTextProvider text)
    {
        issue ??= "";
        bool incomplete = disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported;
        if (!incomplete && (!unverified || string.IsNullOrWhiteSpace(issue))) return;
        string reason = issue.Split('\n', 2)[0];
        if (estimate is not null)
        {
            if (estimate.Assumptions.Length > 0)
                issue += "\n" + text.Format("workflow.replay_assumptions", ReplayAssumptionPresentation.Describe(text, estimate.Assumptions)) +
                    "\n" + estimate.Assumptions;
            issue += (estimate.Issue.Length > 0 ? "\n" + estimate.Issue : "") +
                (estimate.Routes.Count > 0 ? "\n" + string.Join(", ", estimate.Routes) : "");
            foreach (var fact in estimate.Evidence.Where(e => e.RelatedKey.HasValue || e.OrderedOptionKeys?.Count > 0))
                issue += "\n" + string.Join(" · ", new[] { fact.RouteId, fact.RelatedKey?.Serialized,
                    string.Join(", ", fact.OrderedOptionKeys?.Select(key => key.Serialized) ?? []) }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
        }
        string explanation = text.Get(reason switch
        {
            "NoEligibleUnpinnedRewardRoute" => "workflow.reward_opening_unverified",
            "NeutralRewardOpeningImpactUnknown" => "workflow.reward_opening_impact_unknown",
            "AllOpeningsChangeCombatRewards" => "workflow.reward_opening_all_changed",
            _ => disposition == SearchDisposition.Unsupported ? "workflow.validation_unsupported" : "workflow.incomplete_detail"
        });
        if (estimate?.Assumptions.Length > 0)
            explanation += "\n" + text.Format("workflow.replay_assumptions", ReplayAssumptionPresentation.Describe(text, estimate.Assumptions));
        AddDetails(content, palette, text.Get("workflow.validation_reason"), () => explanation, issue, text);
    }

    internal static string RewardOpeningText(CombatRewardOpeningChoice[]? choices, IUiTextProvider text)
    {
        if (choices is not { Length: > 0 }) return "";
        var names = RuntimeGameContentNameResolver.Create(text.LanguageCode);
        string Name(string key) => ModelKey.TryParseExact(key, out var relic)
            ? names.Resolve(relic, GameContentKind.Relic) : key;
        return string.Join("\n", choices.Select(choice =>
        {
            string pick = text.Format("workflow.reward_opening_pick", Name(choice.Relic));
            if (choice.Order is { Length: > 0 })
                pick += " · " + text.Format("workflow.reward_opening_order", string.Join(" → ", choice.Order.Select(Name)));
            return choice.Player is { } player ? $"P{player} · {pick}" : pick;
        }));
    }

    private static void AddRewardOpening(VBoxContainer content, CombatRewardOpeningChoice[]? choices,
        WorkspacePalette palette, IUiTextProvider text)
    {
        string pick = RewardOpeningText(choices, text);
        if (pick.Length == 0) return;
        var label = palette.Label(pick, 16);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(label);
    }

    private static void AddOpening(VBoxContainer content, CustomOpeningAward[]? groups, WorkspacePalette palette, IUiTextProvider text)
    {
        if (groups is not { Length: > 0 }) return;
        AddDetails(content, palette, text.Get("query.custom.opening_result"), () =>
        {
            var names = RuntimeGameContentNameResolver.Create(text.LanguageCode);
            string CardList(IEnumerable<string> cards) => string.Join(" · ", cards.GroupBy(card => card).Select(group =>
                names.Resolve(new("CARD", group.Key), GameContentKind.Card) + (group.Count() > 1 ? " ×" + group.Count() : "")));
            var lines = new List<string>();
            foreach (var seat in groups.GroupBy(group => group.Seat))
            foreach (var source in seat.GroupBy(group => group.Source))
            {
                string title = names.Resolve(new("MODIFIER", source.Key), GameContentKind.Modifier);
                lines.Add($"P{seat.Key} · {title}");
                int round = 0;
                foreach (var group in source)
                {
                    if (group.Offered is { Length: > 0 })
                    {
                        if (source.Key == "DRAFT") lines.Add(text.Format("query.custom.opening_round", ++round));
                        lines.Add(text.Format("query.custom.opening_offered", CardList(group.Offered)));
                    }
                    lines.Add(text.Format("query.custom.opening_take", CardList(group.Taken)));
                }
            }
            return string.Join("\n", lines);
        });
    }

    private static void AddDetails(VBoxContainer content, WorkspacePalette palette, string caption, Func<string> message,
        string evidence = "", IUiTextProvider? text = null)
    {
        var detail = palette.Label("", 15, true);
        detail.Visible = false; detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        detail.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var button = palette.CompactButton(caption, 32, 14);
        button.CustomMinimumSize = new Vector2(128, 32);
        button.ClipText = false;
        button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        button.Pressed += () =>
        {
            if (!detail.Visible && detail.Text.Length == 0) detail.Text = message();
            detail.Visible = !detail.Visible;
        };
        content.AddChild(button); content.AddChild(detail);
        if (!string.IsNullOrWhiteSpace(evidence) && text is not null)
        {
            var copy = palette.CompactButton(text.Get("issues.copy"), 32, 14);
            copy.Visible = false;
            button.Pressed += () => copy.Visible = detail.Visible;
            copy.Pressed += () => DisplayServer.ClipboardSet(evidence);
            content.AddChild(copy);
        }
    }
}
