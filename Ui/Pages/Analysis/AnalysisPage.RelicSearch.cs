using Godot;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Relics;
using RolltheSpire2.Core.World;
using RolltheSpire2.Presentation.ContentNames;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Ui.Components;

namespace RolltheSpire2.Ui.Pages.Analysis;

internal sealed record RelicSearchGoals(RelicSequenceSearchCondition[] Queue, bool UseBonesRoute,
    TreasureRelicSearchCondition? Chest, ModelKey? RequiredOpening, bool UsesOpening, SearchDisposition Verdict)
{
    internal static RelicSearchGoals? From(SearchQuery query, bool solo, SearchDisposition verdict)
    {
        var lanes = query.RelicSequenceConstraints.Where(c => !c.IsEmpty).ToArray();
        var chest = solo && query.TreasureRelics is { IsValid: true, IsEmpty: false } t ? t : null;
        if (lanes.Length == 0 && chest is null) return null;
        bool bones = query.TransformationAggregate?.AnyBonesCompanion == true;
        // Offer-only filters do not select a pickup. Ignore the page's default
        // selection for the same initial-bag query that Exact evaluates.
        ModelKey? opening = query.OpeningRoute?.RouteRelicKey ?? (bones ? BaseGameModelKeys.Relics.NeowsBones : null);
        bool selected = opening.HasValue || query.OpeningRouteRelicRequirement is { IsEmpty: false } ||
            query.StructuredOpeningEffects.Any(c => !c.IsEmpty) ||
            TransformationAggregateCondition.HasLegacyNeow(query.LegacyNeow with { NeowRelics = ModelKeySetFilter.Empty });
        return new(lanes, bones, chest, opening, selected, verdict);
    }
}

internal sealed partial class AnalysisPage
{
    internal void OpenRelicOverview(RelicSearchGoals goals)
    {
        OpenShopOverview();
        if (goals.Queue.Length > 0) _shopSection = ShopSection.RelicQueue;
    }

    // With an unspecified companion for Leafy Poultice the route supplies
    // actual Capsule pickups. Other queue queries retain their declared premise.
    private IReadOnlyList<ModelKey>? CurrentRelicPickups()
    {
        if (_liveRunPremises is not null || _searchGoals.Relics?.UseBonesRoute != true) return _declaredCapsulePickups;
        var choice = LastFacts?.Neow?.Choices.FirstOrDefault(c => c.SlotIndex == _preferredOpeningChoiceSlotIndex);
        return ObservePreview("BonesRelicQueue", () =>
            ProductionQueryValidator.BonesCapsulePickups(choice, _preferredOpeningRouteId));
    }

    private string? RelicLanePremise()
    {
        var pickups = CurrentRelicPickups();
        if (pickups is null) return Text("predictor.relic_search.route_unknown");
        if (pickups.Count == 0) return null;
        if (_searchGoals.Relics?.UseBonesRoute != true) return Text("query.relic.capsule_deductions");
        return _uiText!.Format("predictor.relic_search.pickups",
            string.Join(" · ", pickups.Select(k => _contentNames!.Resolve(k, GameContentKind.Relic))));
    }

    private void ShowRelicTargets(Node parent, string name)
    {
        if (_searchGoals.Relics is not { } source || _liveRunPremises is not null) return;
        if (source.Chest is { } chest && LastRequest?.PlayersCount == 1)
        {
            var line = WNote(ObservePreview("SearchTreasure", () => DescribeChestGoals(source, chest))
                ?? Text("predictor.reward_search.pending"));
            line.Name = name + "Chest";
            parent.AddChild(line);
        }
        if (source.Queue.Length == 0) return;
        var labels = new SearchConditionSummary.ConditionText(_uiText!, _uiText!, _contentNames!);
        var prefix = Text(source.Verdict switch
        {
            SearchDisposition.Match => "predictor.relic_search.request",
            SearchDisposition.NoMatch => "predictor.relic_search.rejected",
            _ => "predictor.relic_search.unverified"
        });
        var pickups = CurrentRelicPickups();
        var note = WNote(prefix + "\n" + string.Join("\n", source.Queue.Select(Describe)));
        note.Name = name;
        parent.AddChild(note);

        string Describe(RelicSequenceSearchCondition condition, int index)
        {
            var line = labels.FormatRelicCondition(condition) + " → ";
            if (LastFacts?.Relics is not { Status: SeedDomainEvaluationStatus.Evaluated } bags ||
                pickups is null && condition.Lane != RelicSequenceKind.Shop)
                return line + Text("predictor.reward_search.pending");
            var result = RelicSequenceWindow.Compare(bags, condition, pickups ?? [], index);
            string outcome = Text(result.Disposition switch
            {
                SearchDisposition.Match => "predictor.reward_search.met",
                SearchDisposition.NoMatch => "predictor.reward_search.miss",
                _ => "predictor.reward_search.pending"
            });
            var keys = condition.Keys;
            var found = result.Observed.Where(e => keys.Any.Contains(e.RelicKey) || keys.All.Contains(e.RelicKey) ||
                keys.Ban.Contains(e.RelicKey) || condition.RangeMode == SearchSequenceRangeMode.ExactSlot)
                .Select(e => $"#{e.Position} {_contentNames!.Resolve(e.RelicKey, GameContentKind.Relic)}");
            return line + string.Join(" · ", found.Append(outcome));
        }
    }

    private string DescribeChestGoals(RelicSearchGoals source, TreasureRelicSearchCondition chest)
    {
        string NameOf(ModelKey key) => _contentNames!.Resolve(key, GameContentKind.Relic);
        string Number(int ordinal) => _uiText!.Format("query.treasure.encounter", ordinal);
        var choice = LastFacts?.Neow?.Choices.FirstOrDefault(c => c.SlotIndex == _preferredOpeningChoiceSlotIndex);
        var pending = Text("predictor.reward_search.pending");
        var title = Text(source.Verdict switch
        {
            SearchDisposition.Match => "predictor.treasure.search.request",
            SearchDisposition.NoMatch => "predictor.treasure.search.rejected",
            _ => "predictor.treasure.search.unverified"
        });
        string premise = Text("predictor.treasure.search.initial");
        ModelKey[] obtained = [];
        bool complete = true;
        if (source.UsesOpening)
        {
            if (source.RequiredOpening is { } required && choice?.RelicKey != required)
            {
                premise = _uiText!.Format("predictor.treasure.search.requires", NameOf(required));
                complete = false;
            }
            else
            {
                premise = choice is null ? pending : NameOf(choice.RelicKey);
                (obtained, complete) = ProductionQueryValidator.DisplayedTreasureAcquisitions(choice, _preferredOpeningRouteId);
            }
        }
        if (TreasureRelicPredictor.SuppressesFirstEncounter(obtained))
            premise += " · " + Text("predictor.treasure.search.suppressed");
        var remaining = chest.RemainingAfterOpening(obtained);
        var lines = new List<string> { title + " · " + premise };
        TreasureRelicPredictionResult? result = null;
        if (complete && remaining.Any(k => k.HasValue) && LastFacts?.Relics is { } bags && TryGetProjectionRoot(out ulong root))
        {
            var profile = LastRequest!.Authority.ProfileId == RuntimeProfileId.Beta111 ? Beta111Profile.Instance : _runtime.Profile;
            result = ObservePreview("SearchChestDraws", () => TreasureRelicPredictor.Predict(profile, root, bags,
                obtained, chest.StartOrdinal + chest.Count - 1));
        }
        var used = new HashSet<int>();
        for (int slot = 0; slot < chest.Count; slot++)
        {
            if (chest.Slots[slot] is not { } target) continue;
            bool either = chest.OrderMode == TreasureRelicOrderMode.Unordered && chest.Count > 1;
            string window = either ? Text("query.treasure.window.both") : Number(chest.StartOrdinal + slot);
            string answer = pending;
            if (remaining[slot] is null) answer = Text("query.treasure.source.opening");
            else if (!either && chest.StartOrdinal + slot == 1 && TreasureRelicPredictor.SuppressesFirstEncounter(obtained))
                answer = Text("predictor.treasure.none");
            else if (result is { Status: SeedDomainEvaluationStatus.Evaluated, Precision: PredictionPrecision.Exact })
            {
                if (chest.Claim(result.Entries, slot, used) is { } found)
                    answer = either ? Number(found.EncounterOrdinal) : Text("predictor.reward_search.met");
                else if (!either && result.Entries[chest.StartOrdinal + slot - 1].RelicKey is { } actual)
                    answer = Text("predictor.reward_search.miss") + " · " + NameOf(actual);
                else answer = Text("predictor.reward_search.miss");
            }
            lines.Add(window + " · " + NameOf(target) + " → " + answer);
        }
        return string.Join("\n", lines);
    }
}
