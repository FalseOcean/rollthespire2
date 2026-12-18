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
        WorkspacePalette palette, IUiTextProvider text, bool includeOpening = true, bool includeFullScan = true)
    {
        if (includeFullScan || result.MapSearch is { RequestedOptions.Enabled: true })
            MapSearchProvenanceDisplay.Add(content, result.MapSearch, palette, text);
        if (includeOpening) AddResultDetails(content, result, palette, text);
        AddReason(content, result.IsUnverified, result.EffectiveValidationDisposition, result.ValidationIssue, result.ReplayEstimate, palette, text);
        AddWarnings(content, result, palette, text);
    }

    internal static void AddWarnings(VBoxContainer content, PersistedSearchResult result,
        WorkspacePalette palette, IUiTextProvider text)
    {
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
        if (origin.AppliesToCurrentContext && !origin.IsUnverified && origin.ValidationDisposition == SearchDisposition.Match)
        {
            AddRewardOpening(content, origin.RewardOpenings, origin.RewardHits, palette, text);
            AddOpening(content, origin.CustomOpening, palette, text);
        }
        AddReason(content, origin.IsUnverified, origin.ValidationDisposition, origin.ValidationIssue, origin.ReplayEstimate, palette, text);
    }

    private static void AddReason(VBoxContainer content, bool unverified, SearchDisposition disposition, string issue, SearchReplayEstimate? estimate,
        WorkspacePalette palette, IUiTextProvider text)
    {
        issue ??= "";
        bool incomplete = disposition is SearchDisposition.Unknown or SearchDisposition.Unsupported;
        if (disposition != SearchDisposition.NoMatch && !incomplete && (!unverified || string.IsNullOrWhiteSpace(issue))) return;
        string recordedIssue = issue;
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
        string Explain() => disposition == SearchDisposition.NoMatch ? SearchMismatchText.Describe(text, recordedIssue) : text.Get(reason switch
        {
            "NoEligibleUnpinnedRewardRoute" => "workflow.reward_opening_unverified",
            "NeutralRewardOpeningImpactUnknown" => "workflow.reward_opening_impact_unknown",
            "AllOpeningsChangeCombatRewards" => "workflow.reward_opening_all_changed",
            _ => disposition == SearchDisposition.Unsupported ? "workflow.validation_unsupported" : "workflow.incomplete_detail"
        }) + (estimate?.Assumptions.Length > 0
            ? "\n" + text.Format("workflow.replay_assumptions", ReplayAssumptionPresentation.Describe(text, estimate.Assumptions)) : "");
        AddDetails(content, palette, text.Get("workflow.validation_reason"), Explain, issue, text);
    }

    internal static string RewardText(PersistedSearchResult result, IUiTextProvider text, IGameContentNameResolver? resolver = null) =>
        !result.IsUnverified && result.EffectiveValidationDisposition == SearchDisposition.Match
            ? RewardOpeningText(result.RewardOpenings, text, result.RewardHits, resolver) : "";

    internal static string RewardOpeningText(CombatRewardOpeningChoice[]? choices, IUiTextProvider text,
        CombatRewardHit[]? hits = null, IGameContentNameResolver? resolver = null)
    {
        if (choices is not { Length: > 0 } && hits is not { Length: > 0 }) return "";
        var names = resolver ?? RuntimeGameContentNameResolver.Create(text.LanguageCode);
        string Name(string key) => ModelKey.TryParseExact(key, out var relic)
            ? names.Resolve(relic, GameContentKind.Relic) : key;
        var lines = new List<string>();
        foreach (var choice in choices ?? [])
        {
            string pick = text.Format("workflow.reward_opening_pick", Name(choice.Relic));
            if (choice.Order is { Length: > 0 })
                pick += " · " + text.Format("workflow.reward_opening_order", string.Join(" → ", choice.Order.Select(Name)));
            lines.Add(choice.Player is { } player ? $"P{player} · {pick}" : pick);
            AddHits(choice.Player ?? 0);
        }
        // Custom runs have their own opening evidence, without a Neow pick.
        if (choices is not { Length: > 0 } && hits is { Length: > 0 })
            foreach (int player in hits.Select(hit => hit.Player).Distinct().Order()) AddHits(player);
        return string.Join("\n", lines);

        void AddHits(int player)
        {
            if (hits is null) return;
            if (hits is [var only])
            {
                if (only.Player == player && only.Battle is >= 1 and <= 6) Line(only.Battle, Describe(only));
                return;
            }
            foreach (var battle in hits.Where(h => h.Player == player && h.Battle is >= 1 and <= 6)
                .GroupBy(h => h.Battle).OrderBy(g => g.Key))
            {
                var items = battle.OrderBy(h => h.Kind).ThenBy(h => h.Group).ThenBy(h => h.Position)
                    .Select(Describe).Where(s => s.Length > 0);
                Line(battle.Key, string.Join(" + ", items));
            }

            void Line(int ordinal, string details)
            {
                if (details.Length > 0) lines.Add((player == 0 ? "" : $"P{player} · ") +
                    text.Format("workflow.reward_hit_battle", ordinal) + " · " + details);
            }
        }

        string Describe(CombatRewardHit hit) => hit.Kind switch
        {
            CombatRewardHitKind.Card when hit.Entry is { Length: > 0 } && hit.Position > 0 =>
                (hit.Group > 0 ? text.Format("predictor.reward_search.group", hit.Group, hit.Position)
                    : text.Format("predictor.reward_search.card", hit.Position)) + " " +
                names.Resolve(new("CARD", hit.Entry), GameContentKind.Card),
            CombatRewardHitKind.Potion when hit.Entry is { Length: > 0 } =>
                names.Resolve(new("POTION", hit.Entry), GameContentKind.Potion),
            CombatRewardHitKind.Relic when hit.Entry is { Length: > 0 } =>
                names.Resolve(new("RELIC", hit.Entry), GameContentKind.Relic),
            CombatRewardHitKind.Drop => text.Get("predictor.reward_search.drop"),
            CombatRewardHitKind.NoDrop => text.Get("predictor.reward_search.no_drop"),
            _ => ""
        };
    }

    internal static void AddResultDetails(VBoxContainer content, PersistedSearchResult result,
        WorkspacePalette palette, IUiTextProvider text)
    {
        if (result.IsUnverified || result.EffectiveValidationDisposition != SearchDisposition.Match) return;
        AddRewardOpening(content, result.RewardOpenings, result.RewardHits, palette, text);
        AddOpening(content, result.CustomOpening, palette, text);
    }

    internal static string PickupOrder(PersistedSearchResult result, IUiTextProvider text)
    {
        if (result.IsUnverified || result.EffectiveValidationDisposition != SearchDisposition.Match ||
            result.RewardOpenings is not { Length: > 0 } choices || !choices.Any(c => c.Order is { Length: > 1 }))
            return "";
        var names = RuntimeGameContentNameResolver.Create(text.LanguageCode);
        string Name(string key) => ModelKey.TryParseExact(key, out var relic)
            ? names.Resolve(relic, GameContentKind.Relic) : key;
        return string.Join("\n", choices.Where(c => c.Order is { Length: > 1 }).Select(c =>
            (c.Player is { } player ? $"P{player} · " : "") +
            text.Format("workflow.reward_opening_order", string.Join(" → ", c.Order.Select(Name)))));
    }

    private static void AddRewardOpening(VBoxContainer content, CombatRewardOpeningChoice[]? choices,
        CombatRewardHit[]? hits, WorkspacePalette palette, IUiTextProvider text)
    {
        string pick = RewardOpeningText(choices, text, hits);
        if (pick.Length == 0) return;
        var label = palette.Label(pick, 16);
        label.Name = "CombatRewardMatch";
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
