using Godot;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.PredictorRuntime;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed partial class AnalysisPage
{
    private CustomOpeningPreview? _customOpening;
    private bool _showStandardOpening;
    internal CustomRunSearchConfig? OpeningConfiguration => _searchRunConfiguration;
    internal bool HasCustomOpeningCards => OpeningConfiguration?.Modifiers.Any(m => OpeningCardAction.For(m.Id) != null) == true;

    private CustomOpeningPreview? ProjectCustomOpening(SeedPredictionRequest request, string seed, OrderedPartyAuthority? party)
    {
        if (!HasCustomOpeningCards) return null;
        var input = request.TrustedRootHashInput ?? TrustedRootHashInput.FromCanonicalSeed(_runtime.Profile, seed);
        bool? hasNeow = _liveRunPremises?.StartedWithNeow ?? CustomOpeningSearch.HasNeow(party?.Players ?? [request.Authority]);
        return ObservePreview("CustomOpening", () => CustomOpeningSearch.Preview(request.Authority, OpeningConfiguration!, input, hasNeow))
            ?? new([], "CustomRun.ObservationFailed");
    }

    private void RenderCustomOpening(CustomOpeningPreview preview)
    {
        foreach (var source in preview.Groups.GroupBy(group => group.Source))
        {
            var title = _contentNames!.Resolve(new ModelKey("MODIFIER", source.Key), GameContentKind.Modifier);
            var section = WCard(_wbCenter, title);
            section.Name = "CustomOpening" + source.Key;
            var first = source.First();
            if (source.Key == "SEALED_DECK")
                section.AddChild(WNote(_uiText!.Format("predictor.custom.sealed", first.Cards.Length, first.Picks)));
            if (first.Copies > 1)
                section.AddChild(WNote(_uiText!.Format("predictor.custom.copies", first.Copies)));
            if (source.Key == "DRAFT")
            {
                int round = 0;
                foreach (var group in source)
                {
                    section.AddChild(WLabel(_uiText!.Format("predictor.custom.round", ++round), true, 16));
                    var row = WResponsiveGrid(section, $"Round{round}", 165, 3);
                    foreach (var card in group.Cards) row.AddChild(WTile(card.Key, GameContentKind.Card));
                }
            }
            else
            {
                var grid = WResponsiveGrid(section, "Cards", 165, 4);
                foreach (var group in source)
                    foreach (var card in group.Cards) grid.AddChild(WTile(card.Key, GameContentKind.Card));
            }
        }
        if (preview.Issue is { } issue)
            _wbCenter.AddChild(WNote(Text(issue switch
            {
                "CustomRun.NoOpeningAward" => "predictor.custom.no_award",
                "CustomRun.OpeningRulesUnknown" => "predictor.custom.unknown_rules",
                "CustomRun.NeowEpochNotCaptured" => "predictor.custom.unknown_unlocks",
                _ => "predictor.custom.unavailable"
            })));
        var reference = WAction("predictor.custom.standard_opening");
        reference.ToggleMode = true;
        reference.SetPressedNoSignal(_showStandardOpening);
        reference.Toggled += value => { _showStandardOpening = value; RenderWorkbench(); };
        _wbCenter.AddChild(reference);
        if (_showStandardOpening) RenderOpeningInspector();
    }
}
