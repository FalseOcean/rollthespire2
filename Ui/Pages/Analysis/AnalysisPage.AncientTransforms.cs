using Godot;
using RolltheSpire2.Bootstrap;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Ui.Icons;
using RolltheSpire2.Ui.Components;
using RolltheSpire2.Ui.Pages.Search.Editors;
using RolltheSpire2.Ui.Tooltips;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private int? _pandoraCountOverride;
    private readonly HashSet<(int Act, ModelKey Relic)> _expandedAncientTransforms = [];

    private Button AncientTransformToggle(int act, ModelKey relic, string name, VBoxContainer results)
    {
        var panel = WColumn();
        results.AddChild(panel);
        var button = AncientOfferTile.Create(_icons, relic, name, "", false, false);
        button.Name = "AncientTransformToggle_" + relic.Entry;
        button.ToggleMode = true;

        void ShowPanel(bool expanded)
        {
            button.SetDisclosure(expanded);
            panel.Visible = expanded;
            results.Visible = expanded || results.GetChildren().OfType<VBoxContainer>().Any(p => p.Visible);
            if (!expanded || panel.GetChildCount() > 0) return;
            // Use the displayed opening even when this act is the first page visited.
            if (_preferredOpeningChoiceSlotIndex is null && string.IsNullOrEmpty(_preferredOpeningRouteId))
                ReconcileOpeningSelection();
            RenderAncientTransformOption(panel, act, relic, name);
        }
        button.ButtonPressed = _expandedAncientTransforms.Contains((act, relic));
        ShowPanel(button.ButtonPressed);
        button.Toggled += expanded =>
        {
            if (expanded) _expandedAncientTransforms.Add((act, relic));
            else _expandedAncientTransforms.Remove((act, relic));
            ShowPanel(expanded);
        };
        return button;
    }

    private void RenderAncientTransformOption(VBoxContainer results, int act, ModelKey relic, string name)
    {
        string title = _uiText!.Format("predictor.ancient.transform.title", name);
        if (LastRequest is { PlayersCount: > 1 } seat)
            title = $"P{seat.PlayerSlotIndex + 1} · {_contentNames!.Resolve(seat.Character.CharacterKey, GameContentKind.Character)} · {title}";
        var block = WCard(results, title);
        if (!TryGetProjectionRoot(out ulong root)) { WEmpty(block); return; }
        var request = LastRequest!;
        var facts = LastFacts!;
        bool pandora = relic.Entry == "PANDORAS_BOX";
        var goal = _liveRunPremises is null && _searchGoals.Transform is { PriorDraws: not null,
            Count: >= 0 and <= TransformationRelicProjector.ProjectionDrawBudget, Verdict: SearchDisposition.Match } source &&
            source.Act == act && source.Relic == relic &&
            request.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113 ? source : null;
        bool useSearch = false;
        SeedAncientTransformResult? Project()
        {
            try
            {
                int? count = useSearch ? goal!.Count : _pandoraCountOverride;
                return SeedAncientTransformPredictor.Project(root, request, facts, relic,
                    _preferredOpeningChoiceSlotIndex, _preferredOpeningRouteId,
                    pandora ? count : null, useSearch ? goal!.PriorDraws : null);
            }
            catch (Exception ex)
            {
                RuntimeLog.WarnException($"seedAncientTransform={relic.Entry};seed={facts.CanonicalSeed};slot={request.PlayerSlotIndex}", ex);
                return null;
            }
        }
        var result = Project();
        if (result is null)
        {
            ShowAncientTransformFailure(block, () =>
            {
                WClear(results);
                RenderAncientTransformOption(results, act, relic, name);
            });
            return;
        }
        var body = WColumn();
        HFlowContainer? controls = null;
        Button? compare = null;
        void RecalculateCards() => Render(Project());
        void Render(SeedAncientTransformResult? preview)
        {
            if (compare is not null)
            {
                compare.Visible = useSearch || preview is not null &&
                    (preview.PreviewCount != goal!.Count || preview.PriorDraws != goal.PriorDraws && goal.Count != 0);
                compare.Text = Text(useSearch ? "predictor.ancient.search.back" : "predictor.ancient.search.show");
            }
            if (controls is not null) controls.Visible = !useSearch;
            ShowAncientTransformCards(body, preview, RecalculateCards, useSearch ? goal : null);
        }
        if (result.SupportsManualCount)
        {
            controls = new HFlowContainer();
            controls.AddThemeConstantOverride("h_separation", 10);
            block.AddChild(controls);
            controls.AddChild(WNote(Text("predictor.ancient.transform.preview_count")));
            var quantity = new MapQuantityInput(_palette, result.PreviewCount, true)
                { Name = "PandoraCount" };
            controls.AddChild(quantity);
            var restore = WAction("predictor.ancient.transform.reset_count");
            restore.Name = "PandoraAuto";
            restore.Disabled = !_pandoraCountOverride.HasValue;
            controls.AddChild(restore);
            quantity.ValueChanged += count =>
            {
                _pandoraCountOverride = count;
                restore.Disabled = false;
                RecalculateCards();
            };
            restore.Pressed += () =>
            {
                _pandoraCountOverride = null;
                RenderWorkbench();
            };
        }
        if (goal is not null)
        {
            compare = WAction("predictor.ancient.search.show");
            compare.Name = "AncientTransformSearchPreview";
            compare.Pressed += () => { useSearch = !useSearch; RecalculateCards(); };
            block.AddChild(compare);
        }
        block.AddChild(body);
        Render(result);
    }

    private void ShowAncientTransformFailure(VBoxContainer body, Action retry)
    {
        body.AddChild(WNote(Text("predictor.analysis.domain_failed")));
        var retryButton = WAction("predictor.map.retry_prediction");
        retryButton.Name = "AncientTransformRetry";
        retryButton.Pressed += retry;
        body.AddChild(retryButton);
    }

    private void ShowAncientTransformCards(VBoxContainer body, SeedAncientTransformResult? result, Action retry,
        AncientTransformGoal? search)
    {
        WClear(body);
        if (result is null) { ShowAncientTransformFailure(body, retry); return; }
        if (search is not null)
        {
            var premise = WNote(_uiText!.Format("predictor.ancient.search.window", search.PriorDraws!.Value + 1,
                search.Count!.Value));
            premise.Name = "AncientTransformSearchWindow";
            body.AddChild(premise);
        }
        else if (result.PreviewCount > 0 && result.Status is (SeedAncientTransformStatus.Ready or
            SeedAncientTransformStatus.StreamUnknown or SeedAncientTransformStatus.PoolUnknown or
            SeedAncientTransformStatus.DrawBudgetExceeded) &&
            LastRequest!.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern113)
        {
            var choice = _viewModel!.NeowChoices.FirstOrDefault(c => c.SlotIndex == _preferredOpeningChoiceSlotIndex);
            var route = choice?.OpeningRoutes.FirstOrDefault(r => r.RouteId == _preferredOpeningRouteId);
            string opening = route is { AcquisitionOrder.Count: > 0 } && choice?.BonesOutcome is not null
                ? string.Join(" → ", route.AcquisitionOrder.Select(key => _contentNames!.Resolve(key, GameContentKind.Relic)))
                : choice?.DisplayName ?? Text("predictor.ancient.transform.start");
            string premise = result.SupportsManualCount ? "pandora" : "astrolabe";
            body.AddChild(WNote(_uiText!.Format("predictor.ancient.transform.premise." + premise, opening)));
        }
        if (result.Status != SeedAncientTransformStatus.Ready)
        {
            string issue = result.Status == SeedAncientTransformStatus.UnsupportedVersion &&
                LastRequest!.Authority.VersionResolution.SemanticProfileId == RngSemanticProfileId.Modern110
                    ? "shared_stream" : result.Status.ToString();
            body.AddChild(WNote(Text("predictor.ancient.transform." + issue)));
            return;
        }
        if (result.Cards.Count == 0)
        {
            body.AddChild(WNote(Text("predictor.ancient.transform.empty")));
            return;
        }
        var grid = WResponsiveGrid(body, "AncientTransformCards", 205, 3);
        int shown = 0;
        void AddBatch()
        {
            int end = Math.Min(shown + 12, result.Cards.Count);
            while (shown < end)
            {
                var card = result.Cards[shown++];
                string label = _contentNames!.Resolve(card.CardKey, GameContentKind.Card) + (card.Upgraded ? "+" : "");
                grid.AddChild(WObject(card.CardKey, GameContentKind.Card, $"{shown}. {label}", 36, IconVariant.CardPickerLarge));
            }
        }
        AddBatch();
        if (shown >= result.Cards.Count) return;
        var more = WAction("predictor.map.more");
        body.AddChild(more);
        more.Pressed += () => { AddBatch(); more.Visible = shown < result.Cards.Count; };
    }
}
