using RolltheSpire2.Core.Effects.Snapshots;
using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Core.Rewards;
using RolltheSpire2.Presentation.Ui1;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private int RequestedBattleCount => _searchGoals.Rewards?.Count ?? 0;
    private int _standardRewardCount, _customRewardCount;
    private bool _revealRequestedRewards;
    private NormalCombatRewardSequencePredictionResult? _expandedRewards;
    private readonly List<CustomBattle> _customBattles = [];
    private CustomCombatInputs _customInputs;
    private PredictorState? _customBattleState;
    private string? _customBattleIssue;

    internal void OpenRewardOverview()
    {
        _wbPage = 0;
        _routeSubview = false;
        _reportScroll.ScrollVertical = _reportScroll.ScrollHorizontal = 0;
    }

    private void ResetRewardPreview(SeedPredictionRequest request)
    {
        _revealRequestedRewards = RequestedBattleCount > 3;
        _standardRewardCount = Math.Max(3, request.CombatRewardProjectionRequest.BattleCount);
        _customRewardCount = Math.Max(3, RequestedBattleCount);
        _expandedRewards = null;
        _customBattles.Clear();
        _customBattleState = null;
        _customInputs = default;
        _customBattleIssue = null;
    }

    private HBoxContainer RenderRewardHeader(VBoxContainer rewards, bool custom, string? opening = null)
    {
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        rewards.AddChild(header);
        var title = Text(custom ? "predictor.custom.combat_rewards" : "predictor.combat_rewards");
        if (RequestedBattleCount > 0 && !string.IsNullOrEmpty(opening)) title += " · " + opening;
        header.AddChild(WLabel(title, true));
        var teaching = Teaching(custom ? "hint.analysis.custom_rewards" : "hint.analysis.rewards");
        teaching.GetChild<Label>(0).AutowrapMode = TextServer.AutowrapMode.Off;
        header.AddChild(teaching);
        teaching.SetRelevant(!_rewardAssumptionsOpen);
        var assumptions = WAction("predictor.design.reward_assumptions");
        assumptions.Name = "RewardAssumptionsToggle";
        header.AddChild(assumptions);
        var scopeText = Text(custom ? "predictor.custom.reward_scope" : "predictor.design.reward_scope");
        if (LastRequest?.Authority.EffectAuthority?.PotionGap == PotionGenerationGap.Options)
        {
            var unknown = WNote(Text("hint.analysis.potion"));
            unknown.Name = "RewardPotionGap";
            rewards.AddChild(unknown);
            scopeText += "\n" + Text("predictor.design.unknown_potion_options");
        }
        var scope = WNote(scopeText);
        scope.Name = "RewardAssumptionsText";
        scope.Visible = _rewardAssumptionsOpen;
        rewards.AddChild(scope);
        assumptions.Pressed += () =>
        {
            _rewardAssumptionsOpen = !_rewardAssumptionsOpen;
            scope.Visible = _rewardAssumptionsOpen;
            teaching.SetRelevant(!_rewardAssumptionsOpen);
        };
        if (_searchGoals.Rewards is { } source && custom == HasCustomCombatRewards)
        {
            string reminder = RewardOpeningReminder(source);
            if (_searchGoals.Verdict == SearchDisposition.Match && reminder.Length == 0) return header;
            var notice = WNote(Text(_searchGoals.Verdict switch
            {
                SearchDisposition.Match => "predictor.design.rewards_recomputed",
                SearchDisposition.NoMatch => "predictor.design.rewards_rejected",
                _ => "predictor.design.rewards_unverified"
            }) + reminder);
            notice.Name = "RewardSearchScope";
            rewards.AddChild(notice);
        }
        return header;
    }

    private readonly record struct DisplayedRewardRow(Control Notes, List<ModelKey?[]>? Groups);

    private void RenderRewardWindow(HBoxContainer header, bool custom, Func<Node, int, DisplayedRewardRow> render)
    {
        int count = custom ? _customRewardCount : _standardRewardCount;
        var battles = new GridContainer { Name = custom ? "CustomBattleRewards" : "OpeningBattleRewards",
            Columns = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        battles.AddThemeConstantOverride("v_separation", 2);
        header.GetParent().AddChild(battles);
        var toggle = WAction("predictor.design.more_rewards");
        toggle.Name = custom ? "CustomBattleRange" : "OpeningBattleRange";
        header.AddChild(toggle);
        var rows = new List<DisplayedRewardRow>();

        void Display(int visible)
        {
            count = visible;
            if (custom) _customRewardCount = count; else _standardRewardCount = count;
            toggle.Text = Text(count == 6 ? "predictor.design.fewer_rewards" : "predictor.design.more_rewards");
            for (int ordinal = battles.GetChildCount() + 1; ordinal <= count; ordinal++) rows.Add(render(battles, ordinal));
            for (int i = 0; i < battles.GetChildCount(); i++) battles.GetChild<Control>(i).Visible = i < count;
        }
        Display(count);
        if (_searchGoals.Rewards is { } source && custom == HasCustomCombatRewards)
            ObservePreview("CompareBattleRewards", () => ShowRewardGoals(rows, source, custom));
        toggle.Pressed += () =>
        {
            Display(count == 6 ? 3 : 6);
            if (count == 6) RevealReportRow(battles.GetChild<Control>(count - 1));
        };
        if (_revealRequestedRewards && custom == HasCustomCombatRewards)
        {
            _revealRequestedRewards = false;
            RevealReportRow(battles.GetChild<Control>(RequestedBattleCount - 1));
        }
    }

    private async void RevealReportRow(Control row)
    {
        if (!IsInsideTree()) return;
        // The nested report and its scroll bar settle after the row is added.
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(row) && row.IsVisibleInTree() && IsInstanceValid(_reportScroll))
            _reportScroll.EnsureControlVisible(row);
    }

    private NormalCombatRewardBattleViewModel? RewardBattle(NormalCombatRewardRouteViewModel route, int ordinal)
    {
        if (ordinal <= LastRequest!.CombatRewardProjectionRequest.BattleCount)
            return route.Battles.FirstOrDefault(b => b.BattleOrdinal == ordinal);
        // Expanding a typed seed uses the same captured authority and party
        // choices. It neither captures the lobby again nor resets maps or the
        // selected opening. Reuse the detached extension across route switches.
        _expandedRewards ??= ObservePreview("ExpandCombatRewards", () =>
        {
            var request = LastRequest.ForModelReplay(LastRequest.Authority,
                SeedPredictionDomainSelection.Neow | SeedPredictionDomainSelection.NormalCombatRewards)
                .WithCombatRewardProjection(NormalCombatRewardProjectionRequest.RichAnalysis with { BattleCount = 6 });
            var facts = RuntimeProfileRegistry.Observe(_runtime.Detection, request);
            var failures = facts.Diagnostics.Where(d => d.Code == PredictionDiagnosticCodes.Exception).Select(d => d.Value).ToArray();
            if (failures.Length > 0)
                Infrastructure.Diagnostics.RuntimeIssueLedger.Current.RecordEvidence("PredictionModelFailure", nameof(AnalysisPage),
                    "ExpandCombatRewards", "issues.prediction_failed", string.Join("\n", failures),
                    correlationId: $"request={LastRequest.RequestId.Serialized};seed={LastFacts!.CanonicalSeed}");
            var domain = SeedPredictionDomainSelection.NormalCombatRewards;
            return facts.ModelAssumptions.GetValueOrDefault(domain) == LastFacts!.ModelAssumptions.GetValueOrDefault(domain)
                ? facts.CombatRewards : null;
        }) ?? NormalCombatRewardSequencePredictionResult.Unknown(LastRequest.Authority.ProfileId, "RewardExpansionUnavailable");
        var next = _expandedRewards.Routes.FirstOrDefault(r => r.RouteGroupId == route.RouteGroupId &&
            r.ContinuationFingerprint == route.ContinuationFingerprint)?.Battles.FirstOrDefault(b => b.BattleOrdinal == ordinal);
        return next is null ? null : SeedAnalysisPresentationBuilder.BuildNormalCombatRewardBattleViewModel(
            next, _uiText!, _contentNames!, false);
    }

    private void RenderCustomBattleRewards(CustomOpeningPreview preview)
    {
        var rewards = ReportSection("CustomRewardSection");
        var header = RenderRewardHeader(rewards, custom: true);
        if (preview.Rewards is not null && _customBattleState is null && _customBattleIssue is null)
        {
            _customBattleState = ObservePreview("CustomCombatPremises", () =>
            {
                _customBattleIssue = CustomOpeningSearch.PreparePreviewRewards(LastRequest!.Authority,
                    OpeningConfiguration!, preview, out var state, out _customInputs);
                return _customBattleIssue is null ? state : null;
            });
            if (_customBattleState is null) _customBattleIssue ??= "CustomRun.ObservationFailed";
        }
        if (preview.Rewards is null || _customBattleState is null)
        {
            rewards.AddChild(WNote(Text(_customBattleIssue switch
            {
                "CustomRun.PersonalRelicBagUnavailable" => "predictor.custom.rewards_need_bag",
                "CustomRun.TutorialRewardPremiseMissing" => "predictor.custom.rewards_need_tutorial",
                _ => "predictor.custom.rewards_unavailable"
            })));
            return;
        }
        if (PredictorRun.IsTutorialIronclad(preview.Rewards.Context))
            rewards.AddChild(WNote(Text("predictor.custom.tutorial_rewards")));
        RenderRewardWindow(header, true, (battles, ordinal) =>
        {
            if (ordinal > _customBattles.Count && _customBattleIssue is null)
            {
                var generated = ObservePreview<CustomBattle?>($"CustomCombat{ordinal}", () =>
                    CustomCombatSearch.NextBattle(preview.Rewards.Context, _customBattleState, ordinal, _customInputs));
                if (generated is null) _customBattleIssue = "CustomRun.ObservationFailed";
                else
                {
                    _customBattles.Add(generated.Value);
                    _customBattleIssue = generated.Value.Issue;
                    if (_customBattleIssue is null) _customBattleState = generated.Value.Generated.State;
                }
            }
            if (ordinal > _customBattles.Count) return RenderBattleOutcome(battles, null, ordinal);
            var result = _customBattles[ordinal - 1];
            return RenderBattleOutcome(battles, null, ordinal, result.Generated.Rewards, result.Issue, result.UnknownPotion);
        });
    }
}
